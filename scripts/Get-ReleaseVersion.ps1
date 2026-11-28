[CmdletBinding()]
param(
    [string]$Tag,
    [string]$Configuration = 'Release'
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot
Push-Location -LiteralPath $repoRoot
try {
    $evaluated = & dotnet msbuild X.SuperResolution/X.SuperResolution.csproj -nologo -getProperty:Version "-property:Configuration=$Configuration"
    if ($LASTEXITCODE -ne 0) { throw 'Cannot evaluate the application version.' }
} finally {
    Pop-Location
}

$version = ($evaluated -join "`n").Trim()
if ($version -cnotmatch '\A(0|[1-9][0-9]{0,4})\.(0|[1-9][0-9]{0,4})\.(0|[1-9][0-9]{0,4})\z') {
    throw "Invalid project version '$version'. Expected MAJOR.MINOR.PATCH without leading zeroes."
}
foreach ($part in $version.Split('.')) {
    if ([int]$part -gt 65534) { throw "Project version component '$part' exceeds the assembly version limit of 65534." }
}
if ($Tag -and $Tag -cne "v$version") {
    throw "Tag '$Tag' must match the project version in Directory.Build.props. Expected 'v$version'."
}
$version
