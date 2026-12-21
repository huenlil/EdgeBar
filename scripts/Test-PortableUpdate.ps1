[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path $PSScriptRoot -Parent
. (Join-Path $PSScriptRoot 'PortablePackage.ps1')
$testId = [Guid]::NewGuid().ToString('N')
$testRoot = [IO.Path]::GetFullPath((Join-Path $projectRoot ".artifacts/app-update/portable-$testId"))
$folderName = '免安装 EdgeBar'
$appPath = Join-Path $testRoot $folderName
$exe = Join-Path $appPath 'EdgeBar.UpdateHarness.exe'
$staleFile = Join-Path $appPath 'only-in-0.1.0.txt'
$userFile = Join-Path $appPath 'user-note.txt'
$result = Join-Path $testRoot 'result.txt'

function Assert($condition, $message) { if (!$condition) { throw "FAIL $message" }; Write-Output "PASS $message" }
function ListedFiles { @(Get-Content -LiteralPath (Join-Path $appPath 'EdgeBar.portable') -Encoding utf8) }
# Starts the test copy, waits for it to exit and for the copy it leaves running (the helper's restart) to write its result.
function RunUpdate {
    if (Test-Path -LiteralPath $result) { Remove-Item -LiteralPath $result }
    $start = [Diagnostics.ProcessStartInfo]::new($exe)
    $start.UseShellExecute = $false
    $start.Environment['EDGEBAR_UPDATE_TEST_ROOT'] = $testRoot
    $start.Environment['EDGEBAR_UPDATE_TEST_MUTEX'] = "EdgeBar.PortableTest.$testId."
    $process = [Diagnostics.Process]::Start($start)
    if (!$process.WaitForExit(60000)) { $process.Kill(); throw 'Test app did not exit after starting the update.' }
    $deadline = [DateTime]::UtcNow.AddSeconds(90)
    while (!(Test-Path -LiteralPath $result) -and [DateTime]::UtcNow -lt $deadline) { Start-Sleep -Milliseconds 300 }
    if (!(Test-Path -LiteralPath $result)) { throw "No result from the restarted app. Inspect $testRoot" }
    Get-Content -Raw -Encoding utf8 -LiteralPath $result
}

Push-Location $projectRoot
try {
    New-Item -ItemType Directory -Force -Path $testRoot, (Join-Path $testRoot 'feed') | Out-Null
    Set-Content -LiteralPath (Join-Path $testRoot '.update-test-root') -Value $testId
    foreach ($version in @('0.1.0', '0.1.1')) {
        $publish = Join-Path $testRoot "publish-$version"
        dotnet publish tests/EdgeBar.UpdateHarness -c Release -r win-x64 --self-contained false -p:Version=$version -o $publish
        if ($LASTEXITCODE -ne 0) { throw 'Test publish failed.' }
        # A file that only the old version ships shows whether the update removes files the new version no longer lists.
        if ($version -eq '0.1.0') { Set-Content -LiteralPath (Join-Path $publish 'only-in-0.1.0.txt') -Value 'old' }
        $zip = Join-Path $testRoot $(if ($version -eq '0.1.0') { 'initial.zip' } else { "feed/EdgeBar-$version-Portable-x64.zip" })
        New-PortablePackage -SourceDir $publish -Destination $zip -Folder $folderName | Out-Null
    }
    $zip = Get-Item -LiteralPath (Join-Path $testRoot 'feed/EdgeBar-0.1.1-Portable-x64.zip')
    $zipHash = (Get-FileHash -LiteralPath $zip.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
    $manifest = [ordered]@{ version = '0.1.1'; notes = 'Update test'; file = $zip.Name; size = $zip.Length; sha256 = $zipHash
        portable = [ordered]@{ file = $zip.Name; size = $zip.Length; sha256 = $zipHash } }
    [IO.File]::WriteAllText((Join-Path $testRoot 'feed/update.json'), ($manifest | ConvertTo-Json), [Text.UTF8Encoding]::new($false))

    Expand-Archive -LiteralPath (Join-Path $testRoot 'initial.zip') -DestinationPath $testRoot
    Set-Content -LiteralPath $userFile -Value 'mine'
    Assert ((Test-Path -LiteralPath $exe) -and (ListedFiles) -contains 'only-in-0.1.0.txt') 'the portable zip holds one folder with the files and their list'

    # Held open without sharing, the old file cannot be moved aside, so the replacement fails part of the way through.
    $lock = [IO.File]::Open($staleFile, 'Open', 'Read', 'None')
    try { $text = RunUpdate }
    finally { $lock.Dispose() }
    if (!$text.StartsWith('KEPT 0.1.0 Ready')) { throw "Expected the old version to start again with the update still ready: $text" }
    Write-Output "PASS $($text.Trim())"
    Assert ((Get-Item -LiteralPath $exe).VersionInfo.ProductVersion -like '0.1.0*' -and (Test-Path -LiteralPath $staleFile) -and (ListedFiles) -contains 'only-in-0.1.0.txt') `
        'a failed replacement restores the old version and its file list'
    Assert (!(Get-ChildItem -LiteralPath $appPath -Directory -Filter '.edgebar-update-*')) 'a failed replacement leaves no backup folder'

    $text = RunUpdate
    if (!$text.StartsWith('PASS')) { throw $text }
    Write-Output $text.Trim()
    Assert ((Get-Item -LiteralPath $exe).VersionInfo.ProductVersion -like '0.1.1*') 'the folder now holds the new version'
    Assert (!(Test-Path -LiteralPath $staleFile) -and !((ListedFiles) -contains 'only-in-0.1.0.txt')) 'files the new version no longer lists are removed'
    Assert ((Get-Content -Raw -LiteralPath $userFile).Trim() -eq 'mine') 'files the package never listed stay'
    Assert (!(Get-ChildItem -LiteralPath $appPath -Directory -Filter '.edgebar-update-*')) 'no backup folder is left'
    Write-Output "Evidence: $testRoot"
}
finally { Pop-Location }
