[CmdletBinding()]
param([string]$Configuration = 'Release', [switch]$SkipArchive, [switch]$NativeAot)
$flavor = if ($NativeAot) { 'NativeAot' } else { 'Full' }
& (Join-Path $PSScriptRoot 'Publish-Windows.ps1') -Flavor $flavor -Configuration $Configuration -SkipArchive:$SkipArchive
