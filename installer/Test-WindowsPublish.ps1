. (Join-Path $PSScriptRoot 'Read-SingleFileBundle.ps1')

function Assert-X64Binary([string]$Path, [switch]$Dll) {
    $stream = [IO.File]::OpenRead($Path)
    try {
        $reader = [IO.BinaryReader]::new($stream)
        if ($reader.ReadUInt16() -ne 0x5a4d) { throw "Invalid Windows binary: $Path" }
        $stream.Position = 0x3c
        $pe = $reader.ReadInt32()
        if ($pe -lt 64 -or $pe -gt $stream.Length - 24) { throw "Invalid PE offset: $Path" }
        $stream.Position = $pe
        if ($reader.ReadUInt32() -ne 0x4550 -or $reader.ReadUInt16() -ne 0x8664) { throw "Expected a Windows x64 binary: $Path" }
        $stream.Position = $pe + 22
        $flags = $reader.ReadUInt16()
        if (($flags -band 2) -eq 0 -or (($flags -band 0x2000) -ne 0) -ne $Dll.IsPresent) {
            throw "Unexpected executable or DLL type: $Path"
        }
    } finally { $stream.Dispose() }
}

function Get-ModelFileHash([string]$Path) {
    # makensis may run this in a 32-bit Windows PowerShell host with a reduced module path.
    $algorithm = [Security.Cryptography.SHA256]::Create()
    try {
        $stream = [IO.File]::OpenRead($Path)
        try { return [BitConverter]::ToString($algorithm.ComputeHash($stream)) }
        finally { $stream.Dispose() }
    } finally { $algorithm.Dispose() }
}

function Assert-FullModelPayload([string]$PublishDir) {
    $engineDir = Join-Path (Split-Path -Parent $PSScriptRoot) 'X.SuperResolution.Engine'
    foreach ($directory in @('models','models-cunet','models-srmd','models-upconv_7_anime_style_art_rgb','models-upconv_7_photo')) {
        $files = @(Get-ChildItem -LiteralPath (Join-Path $engineDir $directory) -File -Recurse)
        if (-not ($files | Where-Object Extension -eq '.param')) { throw "No bundled models are defined for $directory." }
        foreach ($file in $files) {
            $relative = $file.FullName.Substring($engineDir.Length + 1)
            if ($file.Extension -in '.bin', '.param') {
                $otherExtension = if ($file.Extension -eq '.bin') { '.param' } else { '.bin' }
                if (-not (Test-Path -LiteralPath ([IO.Path]::ChangeExtension($file.FullName, $otherExtension)) -PathType Leaf)) {
                    throw "The source model has an incomplete parameter/weight pair: $relative."
                }
            }
            $path = Join-Path $PublishDir $relative
            if (-not (Test-Path -LiteralPath $path -PathType Leaf) -or $file.Length -eq 0 -or
                $file.Length -ne (Get-Item -LiteralPath $path).Length -or
                (Get-ModelFileHash $file.FullName) -ne (Get-ModelFileHash $path)) {
                throw "The publish is missing or has modified model file $relative."
            }
        }
    }
}

function Test-WindowsPublish {
    param(
        [string]$PublishDir,
        [string]$AssemblyName = 'X.SuperResolution',
        [ValidateSet('Full','Thin','NativeAot','NativeAot-Thin')][string]$Flavor
    )
    $exe = Join-Path $PublishDir "$AssemblyName.exe"
    Assert-X64Binary $exe
    Assert-X64Binary (Join-Path $PublishDir 'vcomp140.dll') -Dll
    if (Test-Path -LiteralPath (Join-Path $PublishDir "$AssemblyName.dll")) {
        throw 'The publish directory contains a loose entry assembly. Rebuild into a clean directory.'
    }
    $nativeLibraries = @('lucifer_ncnn_vulkan.dll','libSkiaSharp.dll','libHarfBuzzSharp.dll','av_libglesv2.dll')
    if ($Flavor -in 'NativeAot', 'NativeAot-Thin') {
        # Inspect PE exports rather than identifying AOT by the presence of side-by-side DLLs.
        $vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
        $vsRoot = & $vswhere -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
        if (-not $vsRoot) { throw 'NativeAOT verification requires the MSVC x64 build tools.' }
        $toolset = Get-ChildItem -LiteralPath (Join-Path $vsRoot 'VC\Tools\MSVC') -Directory |
            Sort-Object { [version]$_.Name } -Descending | Select-Object -First 1
        $dumpbin = Join-Path $toolset.FullName 'bin\Hostx64\x64\dumpbin.exe'
        $exports = & $dumpbin /nologo /exports $exe
        if ($LASTEXITCODE -ne 0 -or -not ($exports -match '^\s+\d+\s+[0-9A-F]+\s+[0-9A-F]+\s+DotNetRuntimeDebugHeader\b')) {
            throw 'Expected a Windows x64 NativeAOT executable with its runtime debug header.'
        }
        foreach ($name in $nativeLibraries) { Assert-X64Binary (Join-Path $PublishDir $name) -Dll }
        foreach ($name in @("$AssemblyName.runtimeconfig.json","$AssemblyName.deps.json",'hostfxr.dll','hostpolicy.dll','coreclr.dll','System.Private.CoreLib.dll')) {
            if (Test-Path -LiteralPath (Join-Path $PublishDir $name)) { throw "Unexpected managed runtime file: $name" }
        }
    } else {
        $bundle = Read-SingleFileBundle -Executable $exe
        if (-not $bundle.SelfContained -or -not $bundle.Files.ContainsKey('System.Private.CoreLib.dll')) {
            throw "$Flavor must include the .NET runtime in its single-file bundle."
        }
        if ($bundle.Files.Keys -match '^models(?:[-\\/]|$)') {
            throw 'Model files must stay outside the managed executable so it can also be used in the Thin archive.'
        }
        foreach ($name in @("$AssemblyName.dll") + $nativeLibraries) {
            if (-not $bundle.Files.ContainsKey($name)) { throw "The single-file bundle is missing $name." }
        }
    }
    if ($Flavor -in 'Thin', 'NativeAot-Thin') {
        if (Get-ChildItem -LiteralPath $PublishDir -Directory -Filter 'models*') {
            throw 'Thin publish must exclude model directories.'
        }
    } else {
        Assert-FullModelPayload $PublishDir
    }
}
