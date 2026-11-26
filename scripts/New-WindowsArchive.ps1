[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$PublishDir,
    [Parameter(Mandatory)][string]$Archive,
    [switch]$ExcludeModels
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$command = Get-Command 7z -CommandType Application -ErrorAction SilentlyContinue
$sevenZip = if ($command) { $command.Source } else { Join-Path $env:ProgramFiles '7-Zip\7z.exe' }
if (-not (Test-Path -LiteralPath $sevenZip -PathType Leaf)) { throw '7-Zip is required to create release archives.' }

$archivePath = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Archive)
$temporary = $archivePath + '.staging-' + [Guid]::NewGuid().ToString('N')
[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($archivePath)) | Out-Null
Push-Location -LiteralPath $PublishDir
try {
    $entries = @(Get-ChildItem -LiteralPath . -Force | Where-Object {
        -not ($ExcludeModels -and $_.PSIsContainer -and ($_.Name -eq 'models' -or $_.Name -like 'models-*'))
    } | ForEach-Object { '.\' + $_.Name })
    if ($entries -notcontains '.\X.SuperResolution.exe') { throw "Application executable missing from $PublishDir." }
    & $sevenZip a -t7z -mx=9 $temporary @entries
    if ($LASTEXITCODE -ne 0) { throw "7-Zip compression failed ($LASTEXITCODE)." }
    & $sevenZip t -bso0 $temporary
    if ($LASTEXITCODE -ne 0) { throw "7-Zip verification failed ($LASTEXITCODE)." }
    Move-Item -LiteralPath $temporary -Destination $archivePath -Force
} finally {
    Pop-Location
    if ([IO.File]::Exists($temporary)) { [IO.File]::Delete($temporary) }
}
Write-Host "Archive: $archivePath"
