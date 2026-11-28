[CmdletBinding()]
param([string]$Configuration = 'Release', [switch]$SkipArchive, [switch]$NativeAot = $true)
$flavor = if ($NativeAot) { 'NativeAot-Thin' } else { 'Thin' }
& (Join-Path $PSScriptRoot 'Publish-Windows.ps1') -Flavor $flavor -Configuration $Configuration -SkipArchive:$SkipArchive
