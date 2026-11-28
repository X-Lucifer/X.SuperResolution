[CmdletBinding()]
param(
    [string]$PublishDir,
    [ValidateSet('Full','NativeAot')][string]$PublishFlavor = 'NativeAot',
    [string]$OutputDir,
    [string]$Configuration = 'Release',
    [Parameter(Mandatory = $true)][string]$NsisDir
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
if (-not $OutputDir) { $OutputDir = Join-Path $PSScriptRoot $(if ($PublishFlavor -eq 'NativeAot') { 'generated\nativeaot' } else { 'generated' }) }
& (Join-Path $PSScriptRoot 'Generate-NsisMetadata.ps1') -PublishDir $PublishDir -Configuration $Configuration -PublishFlavor $PublishFlavor -OutputDir $OutputDir
& (Join-Path $PSScriptRoot 'Build-NsisSkin.ps1') -NsisDir $NsisDir -OutputDir $OutputDir
