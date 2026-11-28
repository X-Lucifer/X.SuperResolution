[CmdletBinding()]
param([string]$Configuration = 'Release', [string]$Tag)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$version = & (Join-Path $PSScriptRoot 'Get-ReleaseVersion.ps1') -Tag $Tag -Configuration $Configuration
$repoRoot = Split-Path -Parent $PSScriptRoot
$artifacts = Join-Path $repoRoot 'artifacts'
$release = Join-Path $artifacts 'release'
$runId = [Guid]::NewGuid().ToString('N')
$staging = Join-Path $artifacts "release.staging-$runId"
$previous = Join-Path $artifacts "release.previous-$runId"
$publish = Join-Path $PSScriptRoot 'Publish-Windows.ps1'
$archive = Join-Path $PSScriptRoot 'New-WindowsArchive.ps1'
$installer = Join-Path $PSScriptRoot 'build-installer.ps1'
$publishDir = Join-Path $artifacts 'publish\win-x64-nativeaot'
$buildInfo = Join-Path $repoRoot 'installer\generated\nativeaot\build-info.json'

function Assert-ReleaseVersion([string]$Path) {
    $info = [Diagnostics.FileVersionInfo]::GetVersionInfo($Path)
    $fileVersion = '{0}.{1}.{2}.{3}' -f $info.FileMajorPart, $info.FileMinorPart, $info.FileBuildPart, $info.FilePrivatePart
    if ($fileVersion -cne "$version.0" -or $info.ProductVersion -cne $version) {
        throw "Expected file version $version.0 and product version $version in $Path. Got $fileVersion and $($info.ProductVersion)."
    }
}

[IO.Directory]::CreateDirectory($artifacts) | Out-Null
$lock = [IO.FileStream]::new((Join-Path $artifacts 'release-win-x64.lock'), [IO.FileMode]::OpenOrCreate,
    [IO.FileAccess]::ReadWrite, [IO.FileShare]::None, 4096, [IO.FileOptions]::DeleteOnClose)
try {
    [IO.Directory]::CreateDirectory($staging) | Out-Null
    & $publish -Flavor NativeAot -Configuration $Configuration -SkipArchive
    Assert-ReleaseVersion (Join-Path $publishDir 'X.SuperResolution.exe')
    foreach ($flavor in 'Full', 'Thin') {
        $name = "X.SuperResolution-Portable-$flavor-$version-win-x64.7z"
        & $archive -PublishDir $publishDir -Archive (Join-Path $staging $name) -ExcludeModels:($flavor -eq 'Thin')
    }
    & $installer -Configuration $Configuration -SkipPublish -NativeAot
    $build = Get-Content -LiteralPath $buildInfo -Raw -Encoding UTF8 | ConvertFrom-Json
    Assert-ReleaseVersion $build.InstallerPath
    Copy-Item -LiteralPath $build.InstallerPath -Destination (Join-Path $staging "X.SuperResolution-Setup-$version-win-x64.exe")
    foreach ($file in @(Get-ChildItem -LiteralPath $staging -File)) {
        $hash = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
        [IO.File]::WriteAllText(($file.FullName + '.sha256'), "$hash  $($file.Name)`n", [Text.UTF8Encoding]::new($false))
    }

    # Publish the set together; keep the previous release available for rollback.
    if ([IO.Directory]::Exists($release)) { [IO.Directory]::Move($release, $previous) }
    try { [IO.Directory]::Move($staging, $release) } catch {
        if ([IO.Directory]::Exists($previous)) { [IO.Directory]::Move($previous, $release) }
        throw
    }
    Write-Host "Release ${version}: $release"
    Get-ChildItem -LiteralPath $release -File | ForEach-Object { Write-Host "  $($_.Name)" }
} finally {
    try {
        if ([IO.Directory]::Exists($staging)) {
            Get-ChildItem -LiteralPath $staging -File | ForEach-Object { [IO.File]::Delete($_.FullName) }
            [IO.Directory]::Delete($staging)
        }
    } finally { $lock.Dispose() }
}
