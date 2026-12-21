[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidatePattern('^\d+\.\d+\.\d+(-(alpha|beta)\.\d+)?$')][string]$Version,
    [string]$ReleaseNotes,
    [string]$OutputDirectory = 'artifacts/releases'
)
$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path $PSScriptRoot -Parent
. (Join-Path $PSScriptRoot 'ReleaseNotes.ps1')
. (Join-Path $PSScriptRoot 'PortablePackage.ps1')
Push-Location $projectRoot
try {
    if (!$ReleaseNotes) { $ReleaseNotes = "releases/$Version.md" }
    $notesPath = (Resolve-Path -LiteralPath $ReleaseNotes).Path
    $outputPath = [IO.Path]::GetFullPath($(if ([IO.Path]::IsPathRooted($OutputDirectory)) { $OutputDirectory } else { Join-Path $projectRoot $OutputDirectory }))
    $stagePath = Join-Path $projectRoot ".artifacts/release-build/$Version-$([Guid]::NewGuid().ToString('N'))"
    $sensorsPath = "$stagePath-sensors"
    $cliPath = "$stagePath-cli"
    New-Item -ItemType Directory -Force -Path $stagePath, $sensorsPath, $cliPath, $outputPath | Out-Null
    Get-ChildItem -LiteralPath $outputPath -File | Remove-Item

    $common = @('-c', 'Release', '-r', 'win-x64', '--self-contained', 'false', "-p:Version=$Version", '-p:DebugType=none', '-p:PublishSingleFile=true')

    dotnet publish src/EdgeBar.Sensors/EdgeBar.Sensors.csproj @common -o $sensorsPath
    if ($LASTEXITCODE -ne 0) { throw 'Sensor service publish failed.' }

    dotnet publish src/EdgeBar.Cli/EdgeBar.Cli.csproj @common -o $cliPath
    if ($LASTEXITCODE -ne 0) { throw 'edgebar-cli publish failed.' }

    dotnet publish src/EdgeBar/EdgeBar.csproj @common -p:IncludeNativeLibrariesForSelfExtract=true -p:PublishReadyToRun=false -p:EnableClipboard=false -p:EnableMail=false -o $stagePath
    if ($LASTEXITCODE -ne 0) { throw 'Application publish failed.' }

    Copy-Item -LiteralPath (Join-Path $sensorsPath 'EdgeBar.Sensors.exe') -Destination $stagePath -Force
    Copy-Item -LiteralPath (Join-Path $cliPath 'edgebar-cli.exe') -Destination $stagePath -Force

    $portable = New-PortablePackage -SourceDir $stagePath -Destination (Join-Path $outputPath "EdgeBar-$Version-Portable-x64.zip")
    $portableSha256 = (Get-FileHash -LiteralPath $portable.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
    $manifest = [ordered]@{
        version = $Version
        notes = Read-ReleaseNotes $notesPath
        file = $portable.Name
        size = $portable.Length
        sha256 = $portableSha256
        portable = [ordered]@{
            file = $portable.Name
            size = $portable.Length
            sha256 = $portableSha256
        }
    }
    [IO.File]::WriteAllText((Join-Path $outputPath 'update.json'), ($manifest | ConvertTo-Json -Depth 5), [Text.UTF8Encoding]::new($false))
    Get-ChildItem -LiteralPath $outputPath -File | Where-Object Name -ne 'SHA256SUMS.txt' | ForEach-Object {
        '{0}  {1}' -f (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant(), $_.Name
    } | Set-Content -LiteralPath (Join-Path $outputPath 'SHA256SUMS.txt') -Encoding utf8
    Write-Output "Release artifacts: $outputPath"
}
finally {
    foreach ($dir in @($stagePath, $sensorsPath, $cliPath)) {
        if ($dir -and (Test-Path -LiteralPath $dir)) { Remove-Item -LiteralPath $dir -Recurse -Force -ErrorAction SilentlyContinue }
    }
    Pop-Location
}
