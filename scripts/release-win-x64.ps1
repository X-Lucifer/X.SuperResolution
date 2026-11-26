[CmdletBinding()]
param([string]$Configuration = 'Release')

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot
$artifacts = Join-Path $repoRoot 'artifacts'
$release = Join-Path $artifacts 'release'
$runId = [Guid]::NewGuid().ToString('N')
$staging = Join-Path $artifacts "release.staging-$runId"
$previous = Join-Path $artifacts "release.previous-$runId"
$publish = Join-Path $PSScriptRoot 'Publish-Windows.ps1'
$archive = Join-Path $PSScriptRoot 'New-WindowsArchive.ps1'
$installer = Join-Path $PSScriptRoot 'build-installer.ps1'
$managedDir = Join-Path $artifacts 'publish\win-x64-full'
$generated = Join-Path $repoRoot 'installer\generated'

[IO.Directory]::CreateDirectory($artifacts) | Out-Null
$lock = [IO.FileStream]::new((Join-Path $artifacts 'release-win-x64.lock'), [IO.FileMode]::OpenOrCreate,
    [IO.FileAccess]::ReadWrite, [IO.FileShare]::None, 4096, [IO.FileOptions]::DeleteOnClose)
try {
    [IO.Directory]::CreateDirectory($staging) | Out-Null
    & $publish -Flavor Full -Configuration $Configuration -SkipArchive
    foreach ($flavor in 'full', 'thin') {
        $name = "X.SuperResolution-win-x64-$flavor.7z"
        & $archive -PublishDir $managedDir -Archive (Join-Path $staging $name) -ExcludeModels:($flavor -eq 'thin')
    }
    & $installer -Configuration $Configuration -SkipPublish
    $managed = Get-Content -LiteralPath (Join-Path $generated 'build-info.json') -Raw -Encoding UTF8 | ConvertFrom-Json
    Copy-Item -LiteralPath $managed.InstallerPath -Destination (Join-Path $staging 'X.SuperResolution-win-x64.exe')

    # Both deployment modes belong to the same release, including projects using a wildcard assembly version.
    & $publish -Flavor NativeAot -Configuration $Configuration -SkipArchive -AssemblyVersion $managed.Version
    & $installer -Configuration $Configuration -SkipPublish -NativeAot
    $native = Get-Content -LiteralPath (Join-Path $generated 'nativeaot\build-info.json') -Raw -Encoding UTF8 | ConvertFrom-Json
    if ($native.Version -ne $managed.Version) { throw "Installer versions differ: $($managed.Version) / $($native.Version)." }
    Copy-Item -LiteralPath $native.InstallerPath -Destination (Join-Path $staging 'X.SuperResolution-win-x64-NativeAOT.exe')

    # Publish the set together; keep the previous release available for rollback.
    if ([IO.Directory]::Exists($release)) { [IO.Directory]::Move($release, $previous) }
    try { [IO.Directory]::Move($staging, $release) } catch {
        if ([IO.Directory]::Exists($previous)) { [IO.Directory]::Move($previous, $release) }
        throw
    }
    Write-Host "Release $($managed.Version): $release"
    Get-ChildItem -LiteralPath $release -File | ForEach-Object { Write-Host "  $($_.Name)" }
} finally {
    try {
        if ([IO.Directory]::Exists($staging)) {
            Get-ChildItem -LiteralPath $staging -File | ForEach-Object { [IO.File]::Delete($_.FullName) }
            [IO.Directory]::Delete($staging)
        }
    } finally { $lock.Dispose() }
}
