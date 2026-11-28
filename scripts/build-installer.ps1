[CmdletBinding()]
param(
    [string]$Configuration = 'Release',
    [Alias('SkipFullPublish')][switch]$SkipPublish,
    [switch]$NativeAot = $true,
    [string]$PublishDir,
    [string]$MakeNsisPath
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot
$flavor = if ($NativeAot) { 'NativeAot' } else { 'Full' }
$defaultPublishDir = Join-Path $repoRoot ('artifacts\publish\win-x64-' + $flavor.ToLowerInvariant())
$generatedDir = if ($NativeAot) { 'installer\generated\nativeaot' } else { 'installer\generated' }
if (-not $PublishDir) { $PublishDir = $defaultPublishDir }
$PublishDir = [IO.Path]::GetFullPath($PublishDir)
if (-not $MakeNsisPath) {
    $command = Get-Command makensis -ErrorAction SilentlyContinue
    $MakeNsisPath = if ($command) { $command.Source } else { Join-Path ${env:ProgramFiles(x86)} 'NSIS\makensis.exe' }
}
if (-not (Test-Path -LiteralPath $MakeNsisPath)) { throw 'NSIS 3 Unicode is required. Install NSIS or pass -MakeNsisPath.' }
if (-not $SkipPublish) {
    if ($PublishDir -ne $defaultPublishDir) { throw 'Use -SkipPublish with a custom prebuilt PublishDir.' }
    & (Join-Path $PSScriptRoot 'publish-win-x64-full.ps1') -Configuration $Configuration -SkipArchive -NativeAot:$NativeAot
}
& $MakeNsisPath /V3 "/DPUBLISH_DIR=$PublishDir" "/DPUBLISH_FLAVOR=$flavor" "/DCONFIGURATION=$Configuration" (Join-Path $repoRoot 'installer\X.SuperResolution.nsi')
if ($LASTEXITCODE -ne 0) { throw "NSIS compilation failed ($LASTEXITCODE)." }
$build = Get-Content -LiteralPath (Join-Path (Join-Path $repoRoot $generatedDir) 'build-info.json') -Raw -Encoding UTF8 | ConvertFrom-Json
if (-not (Test-Path -LiteralPath $build.InstallerPath)) { throw 'The expected installer was not created.' }
$hash = Get-FileHash -LiteralPath $build.InstallerPath -Algorithm SHA256
[IO.File]::WriteAllText(($build.InstallerPath + '.sha256'), "$($hash.Hash.ToLowerInvariant())  $([IO.Path]::GetFileName($build.InstallerPath))`n", [Text.UTF8Encoding]::new($false))
Write-Host "Installer: $($build.InstallerPath)"
Write-Host "SHA256:    $($hash.Hash)"
