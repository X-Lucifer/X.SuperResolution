[CmdletBinding()]
param(
    [string]$ProjectPath,
    [string]$PublishDir,
    [string]$Configuration = 'Release',
    [ValidateSet('Full','NativeAot')][string]$PublishFlavor = 'NativeAot',
    [string]$OutputDir
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
if (-not $ProjectPath) { $ProjectPath = Join-Path $PSScriptRoot '..\X.SuperResolution\X.SuperResolution.csproj' }
if (-not $PublishDir) { $PublishDir = Join-Path $PSScriptRoot ('..\artifacts\publish\win-x64-' + $PublishFlavor.ToLowerInvariant()) }
if (-not $OutputDir) { $OutputDir = Join-Path $PSScriptRoot $(if ($PublishFlavor -eq 'NativeAot') { 'generated\nativeaot' } else { 'generated' }) }

function ConvertTo-NsisString([string]$Value) {
    if ($Value -match '[\r\n]') { throw 'NSIS metadata cannot contain line breaks.' }
    return $Value.Replace('$', '$$').Replace('"', '$\"')
}

function Write-GeneratedFile([string]$Path, [string[]]$Lines) {
    $content = ($Lines -join "`r`n") + "`r`n"
    if ((Test-Path -LiteralPath $Path) -and [IO.File]::ReadAllText($Path) -ceq $content) { return }
    [IO.File]::WriteAllText($Path, $content, [Text.UTF8Encoding]::new($true))
}

$project = (Resolve-Path -LiteralPath $ProjectPath).Path
$publish = (Resolve-Path -LiteralPath $PublishDir).Path.TrimEnd('\')
$repoRoot = Split-Path -Parent $PSScriptRoot
$output = [IO.Path]::GetFullPath($OutputDir)
New-Item -ItemType Directory -Path $output -Force | Out-Null
$propertyNames = 'AssemblyName,Product,Company,Authors,Copyright,RepositoryUrl,ApplicationIcon,Version'
$evaluated = & dotnet msbuild $project -nologo "-getProperty:$propertyNames" "-property:Configuration=$Configuration"
if ($LASTEXITCODE -ne 0) { throw 'MSBuild property evaluation failed.' }
$properties = (($evaluated -join "`n") | ConvertFrom-Json).Properties
$exeName = "$($properties.AssemblyName).exe"
$exe = Join-Path $publish $exeName
if (-not (Test-Path -LiteralPath $exe)) { throw "Published executable not found: $exe. Run scripts\build-installer.ps1 first." }
. (Join-Path $PSScriptRoot 'Test-WindowsPublish.ps1')
Test-WindowsPublish -PublishDir $publish -AssemblyName $properties.AssemblyName -Flavor $PublishFlavor
$versionInfo = [Diagnostics.FileVersionInfo]::GetVersionInfo($exe)
$version = $properties.Version
$fileVersion = '{0}.{1}.{2}.{3}' -f $versionInfo.FileMajorPart, $versionInfo.FileMinorPart, $versionInfo.FileBuildPart, $versionInfo.FilePrivatePart
if ($versionInfo.ProductVersion -cne $version -or $fileVersion -cne "$version.0") {
    throw "Published executable version does not match the project. Expected ProductVersion=$version and FileVersion=$version.0."
}
$installerDir = Join-Path $repoRoot 'artifacts\installer'
New-Item -ItemType Directory -Path $installerDir -Force | Out-Null
$suffix = if ($PublishFlavor -eq 'NativeAot') { '-nativeaot' } else { '' }
$installerPath = Join-Path $installerDir "X.SuperResolution-Setup-$version-win-x64$suffix.exe"
$files = @(Get-ChildItem -LiteralPath $publish -File -Recurse | Where-Object {
    $relative = $_.FullName.Substring($publish.Length + 1)
    $_.Extension -notin @('.pdb', '.xml') -and $_.FullName -notmatch '\\refs\\' -and
        $relative -ne 'settings.json' -and $relative -notlike 'settings.json.*.tmp' -and $relative -notlike 'output\*'
} | Sort-Object FullName)
if (Get-ChildItem -LiteralPath $publish -Recurse -Attributes ReparsePoint) { throw 'Publish output cannot contain symbolic links or junctions.' }
if ($files.Name -contains 'Uninstall.exe' -or $files.Name -contains 'install-manifest.txt') { throw 'Publish output contains an installer-reserved filename.' }
$totalBytes = [long](($files | Measure-Object Length -Sum).Sum)
$requiredMb = [int][Math]::Ceiling($totalBytes / 1MB) + 32
$metadata = [ordered]@{
    APP_NAME = $properties.AssemblyName
    APP_PRODUCT = $properties.Product
    APP_EXE = $exeName
    APP_VERSION = $version
    APP_VERSION4 = $fileVersion
    APP_COMPANY = $properties.Company
    APP_AUTHORS = $properties.Authors
    APP_COPYRIGHT = $properties.Copyright
    APP_REPOSITORY_URL = $properties.RepositoryUrl
    APP_ICON = if ([IO.Path]::IsPathRooted($properties.ApplicationIcon)) { $properties.ApplicationIcon } else { [IO.Path]::GetFullPath((Join-Path (Split-Path -Parent $project) $properties.ApplicationIcon)) }
    APP_PUBLISH_DIR = $publish
    APP_INSTALLER_PATH = $installerPath
    APP_REQUIRED_MB = [string]$requiredMb
    APP_SIZE_KB = [string][int][Math]::Ceiling($totalBytes / 1KB)
}
$lines = @('; Generated from evaluated MSBuild properties and the published executable. Do not edit.')
foreach ($entry in $metadata.GetEnumerator()) { $lines += '!define {0} "{1}"' -f $entry.Key, (ConvertTo-NsisString $entry.Value) }
Write-GeneratedFile (Join-Path $output 'Generated.AppInfo.nsh') $lines

$install = [Collections.Generic.List[string]]::new()
$remove = [Collections.Generic.List[string]]::new()
$manifest = [Collections.Generic.List[string]]::new()
$directories = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
$install.Add('!macro InstallPayload')
$remove.Add('!macro UninstallPayload')
$previousDir = $null
$processed = [long]0
foreach ($file in $files) {
    $relative = $file.FullName.Substring($publish.Length + 1)
    if ($relative.Length -gt 180) { throw "Payload path is too long for the installer: $relative" }
    $manifest.Add($relative)
    $directory = [IO.Path]::GetDirectoryName($relative)
    if ($directory -cne $previousDir) {
        $install.Add('    SetOutPath "$INSTDIR\{0}"' -f (ConvertTo-NsisString $directory))
        $previousDir = $directory
    }
    $install.Add('    File "{0}"' -f (ConvertTo-NsisString $file.FullName))
    $install.Add('    IfErrors install_failed')
    $processed += $file.Length
    $percent = 5 + [int][Math]::Floor(88 * $processed / [Math]::Max(1, $totalBytes))
    $install.Add(('    !insertmacro SkinProgress {0} "{1}"' -f $percent, (ConvertTo-NsisString $relative)))
    $remove.Add('    IfFileExists "$INSTDIR\{0}" 0 +2' -f (ConvertTo-NsisString $relative))
    $remove.Add('        Delete "$INSTDIR\{0}"' -f (ConvertTo-NsisString $relative))
    while ($directory) {
        [void]$directories.Add($directory)
        $directory = [IO.Path]::GetDirectoryName($directory)
    }
}
$install.Add('!macroend')
$remove.Add('!macroend')
$remove.Add('!macro RemoveEmptyPayloadDirectories')
foreach ($directory in ($directories | Sort-Object { $_.Length } -Descending)) {
    $remove.Add('    RMDir "$INSTDIR\{0}"' -f (ConvertTo-NsisString $directory))
}
$remove.Add('!macroend')
Write-GeneratedFile (Join-Path $output 'Generated.Payload.nsh') ($install.ToArray() + $remove.ToArray())
Write-GeneratedFile (Join-Path $output 'payload-manifest.txt') $manifest.ToArray()

# Use the application's semantic brushes with the same sidebar and accent-border tones as XXray.
[xml]$palette = Get-Content -LiteralPath (Join-Path $repoRoot 'X.SuperResolution\Assets\Themes\WorkbenchColors.axaml') -Raw
$themeLines = @('// Generated from WorkbenchColors.axaml. Do not edit.', '#pragma once')
$keys = @('AppBackgroundBrush','SidebarBrush','SurfaceBrush','ElevatedSurfaceBrush','HoverSurfaceBrush','BorderBrush','BorderStrongBrush','PrimaryBrush','PrimaryHoverBrush','SelectionSurfaceBrush','AccentBorderBrush','AccentTextBrush','PrimaryContentBrush','WarningBrush','PrimaryBrush','PrimaryBrush','WarningBrush','WarningBrush','DangerBrush','DangerSurfaceBrush','DangerBorderBrush','TextPrimaryBrush','TextSecondaryBrush')
foreach ($themeName in @('Dark','Light')) {
    $dictionary = @($palette.SelectNodes('//*[local-name()="ResourceDictionary"]') | Where-Object { $_.GetAttribute('Key', 'http://schemas.microsoft.com/winfx/2006/xaml') -eq $themeName })
    if ($dictionary.Count -ne 1) { throw "Missing $themeName application palette." }
    $brushes = @{}
    foreach ($brush in $dictionary[0].SelectNodes('./*[local-name()="SolidColorBrush"]')) { $brushes[$brush.GetAttribute('Key', 'http://schemas.microsoft.com/winfx/2006/xaml')] = $brush.GetAttribute('Color') }
    $colors = foreach ($key in $keys) {
        $color = $brushes[$key]
        if ($color -notmatch '^#[0-9A-Fa-f]{6}$') { throw "Invalid $themeName brush: $key" }
        '0xFF' + $color.Substring(1) + 'u'
    }
    $themeLines += 'inline constexpr unsigned int {0}Colors[] = {{ {1} }};' -f $themeName, ($colors -join ', ')
}
Write-GeneratedFile (Join-Path $output 'Generated.Theme.h') $themeLines
@{ InstallerPath = $installerPath; Version = $version; PublishDir = $publish; FileCount = $files.Count; PayloadBytes = $totalBytes; PublishFlavor = $PublishFlavor; SingleFile = ($PublishFlavor -eq 'Full'); SelfContained = $true } |
    ConvertTo-Json | Set-Content -LiteralPath (Join-Path $output 'build-info.json') -Encoding UTF8
Write-Host "Generated metadata: $version, $($files.Count) files, $requiredMb MB required."
