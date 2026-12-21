[CmdletBinding()]
param(
    [ValidatePattern('^$|^\d+\.\d+\.\d+(-(alpha|beta)\.\d+)?$')][string]$Version = '',
    [string]$OutputDirectory = 'artifacts',
    # Bundle the .NET runtime (larger, runs without .NET installed). Default: needs the .NET 10 Desktop Runtime (x64).
    [switch]$SelfContained,
    # Also ship edgebar-notify.exe (legacy command line and WSL relay). edgebar-cli.exe is always included.
    [switch]$IncludeHelpers
)

$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path $PSScriptRoot -Parent
. (Join-Path $PSScriptRoot 'PortablePackage.ps1')

function Resolve-LatestVersion([string]$Root) {
    $releasesDir = Join-Path $Root 'releases'
    $pattern = '^(\d+)\.(\d+)\.(\d+)(?:-(alpha|beta)\.(\d+))?$'
    $best = $null
    foreach ($file in Get-ChildItem -LiteralPath $releasesDir -Filter '*.md' -File) {
        if ($file.BaseName -notmatch $pattern) { continue }
        $stage = if (-not $Matches[4]) { 2L } elseif ($Matches[4] -eq 'beta') { 1L } else { 0L }
        $pre = if ($Matches[5]) { [long]$Matches[5] } else { 0L }
        $key = @([long]$Matches[1], [long]$Matches[2], [long]$Matches[3], $stage, $pre)
        $isNewer = $null -eq $best
        if (-not $isNewer) {
            for ($i = 0; $i -lt $key.Length; $i++) {
                if ($key[$i] -ne $best.Key[$i]) {
                    $isNewer = $key[$i] -gt $best.Key[$i]
                    break
                }
            }
        }
        if ($isNewer) { $best = @{ Name = $file.BaseName; Key = $key } }
    }
    if (-not $best) { throw "No release notes matching <major>.<minor>.<patch>[-alpha.N|-beta.N].md were found in $releasesDir." }
    return $best.Name
}

Push-Location $projectRoot
$stagePath = $null
$sensorsPath = $null
$cliPath = $null
try {
    if (-not $Version) { $Version = Resolve-LatestVersion $projectRoot }

    $outputPath = [IO.Path]::GetFullPath($(if ([IO.Path]::IsPathRooted($OutputDirectory)) { $OutputDirectory } else { Join-Path $projectRoot $OutputDirectory }))
    $buildId = "$Version-$([Guid]::NewGuid().ToString('N'))"
    $stagePath = Join-Path $projectRoot ".artifacts/portable-build/$buildId"
    $sensorsPath = "$stagePath-sensors"
    $cliPath = "$stagePath-cli"
    New-Item -ItemType Directory -Force -Path $stagePath, $sensorsPath, $cliPath, $outputPath | Out-Null

    $sc = if ($SelfContained) { 'true' } else { 'false' }
    $common = @('-c', 'Release', '-r', 'win-x64', '--self-contained', $sc, "-p:Version=$Version", '-p:DebugType=none', '-p:PublishSingleFile=true')
    # Single-file compression is only supported for self-contained apps.
    if ($SelfContained) { $common += '-p:EnableCompressionInSingleFile=true' }
    Write-Host "Building EdgeBar $Version (win-x64, single file, self-contained=$sc, helpers=$($IncludeHelpers.IsPresent))..."

    $sensorsExtra = if ($SelfContained) { @('-p:PublishTrimmed=true') } else { @() }
    dotnet publish src/EdgeBar.Sensors/EdgeBar.Sensors.csproj @common @sensorsExtra -o $sensorsPath
    if ($LASTEXITCODE -ne 0) { throw 'Sensor service publish failed.' }

    dotnet publish src/EdgeBar.Cli/EdgeBar.Cli.csproj @common -o $cliPath
    if ($LASTEXITCODE -ne 0) { throw 'edgebar-cli publish failed.' }

    if ($IncludeHelpers) {
        dotnet publish src/EdgeBar.Notify/EdgeBar.Notify.csproj @common -o $stagePath
        if ($LASTEXITCODE -ne 0) { throw 'edgebar-notify publish failed.' }
    }

    # Omit SensorsSha256 so the app uses the bundled sensor exe instead of downloading.
    dotnet publish src/EdgeBar/EdgeBar.csproj @common -p:IncludeNativeLibrariesForSelfExtract=true -p:PublishReadyToRun=false -p:EnableClipboard=false -p:EnableMail=false -o $stagePath
    if ($LASTEXITCODE -ne 0) { throw 'Application publish failed.' }

    Copy-Item -LiteralPath (Join-Path $sensorsPath 'EdgeBar.Sensors.exe') -Destination $stagePath -Force
    Copy-Item -LiteralPath (Join-Path $cliPath 'edgebar-cli.exe') -Destination $stagePath -Force

    $suffix = if ($SelfContained) { 'Portable-SelfContained-x64' } else { 'Portable-x64' }
    $zipPath = Join-Path $outputPath "EdgeBar-$Version-$suffix.zip"
    $portable = New-PortablePackage -SourceDir $stagePath -Destination $zipPath
    $sha256 = (Get-FileHash -LiteralPath $portable.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
    $count = @(Get-ChildItem -LiteralPath $stagePath -Recurse -File).Count + 1

    Write-Output "Portable package: $($portable.FullName)"
    Write-Output "Files: $count   Size: $([Math]::Round($portable.Length / 1MB, 2)) MB"
    Write-Output "SHA-256: $sha256"
    if ($SelfContained) { Write-Output 'Runs without .NET installed.' }
    else { Write-Output 'Requires the .NET 10 Desktop Runtime (x64) on the target PC.' }
}
finally {
    if ($stagePath -and (Test-Path -LiteralPath $stagePath)) { Remove-Item -LiteralPath $stagePath -Recurse -Force -ErrorAction SilentlyContinue }
    if ($sensorsPath -and (Test-Path -LiteralPath $sensorsPath)) { Remove-Item -LiteralPath $sensorsPath -Recurse -Force -ErrorAction SilentlyContinue }
    if ($cliPath -and (Test-Path -LiteralPath $cliPath)) { Remove-Item -LiteralPath $cliPath -Recurse -Force -ErrorAction SilentlyContinue }
    Pop-Location
}
