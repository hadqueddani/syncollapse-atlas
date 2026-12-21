[CmdletBinding()]
param(
    [string]$Tools = 'C:\Program Files\Microsoft Visual Studio\2022\Community\VC\Tools\MSVC\14.43.34808',
    [string]$Kit = 'C:\Program Files (x86)\Windows Kits\10',
    [string]$Sdk = '10.0.22621.0',
    [switch]$UpdateVendor,
    [switch]$Offline
)
$ErrorActionPreference='Stop'
$ProgressPreference='SilentlyContinue'
$root=Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$dir=[IO.Directory]::CreateDirectory((Join-Path $root 'artifacts/Advanced/MeshKit')).FullName
$bin=Join-Path $Tools 'bin/Hostx64/x64'
$compiler=Join-Path $bin 'cl.exe'
if(!(Test-Path -LiteralPath $compiler)) { throw 'Use -Tools to select the installed Visual Studio x64 C++ toolchain.' }
$info=Get-Content -LiteralPath (Join-Path $PSScriptRoot 'sources.json') -Raw | ConvertFrom-Json
foreach($source in $info.files) {
    $path=Join-Path $dir $source.file
    if(!(Test-Path -LiteralPath $path) -and !$Offline) { Invoke-WebRequest -Uri $source.url -OutFile $path -MaximumRetryCount 2 }
    if((Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -ne $source.sha256){throw "Source checksum mismatch for $path"}
}
$include=Join-Path $Kit "Include/$Sdk"
$lib=Join-Path $Kit "Lib/$Sdk"
$flags=@('/nologo','/c','/MT','/O2','/GS','/guard:cf','/DNDEBUG','/D_CRT_SECURE_NO_WARNINGS','/utf-8','/Brepro',
    "/I$Tools/include","/I$include/ucrt","/I$include/um","/I$include/shared","/I$dir","/I$dir/src")
$objects=@('allocator','indexgenerator','simplifier','vcacheoptimizer','vfetchoptimizer','overdrawoptimizer','vertexcodec','indexcodec','vertexfilter','quantization')
$atlas=@('Worker','Process','Import')
Push-Location -LiteralPath $dir
try {
    $prefix="meshoptimizer-$($info.meshoptimizer)"
    & tar.exe -xf meshoptimizer.tar.gz --strip-components 1 "$prefix/src" "$prefix/LICENSE.md"
    if($LASTEXITCODE){throw 'Could not unpack pinned meshoptimizer sources'}
    & $compiler @flags /TC /std:c11 /DUFBX_NO_STDIO /DUFBX_NO_SUBDIVISION /DUFBX_NO_TESSELLATION ufbx.c
    if($LASTEXITCODE){throw 'ufbx compile failed'}
    $sources=@($objects | ForEach-Object { "src/$_.cpp" }) + @($atlas | ForEach-Object {Join-Path $PSScriptRoot "$_.cpp"})
    & $compiler @flags /MP4 /std:c++17 /EHsc /W3 @sources
    if($LASTEXITCODE){throw 'Mesh worker compile failed'}
    $inputs=@($objects + $atlas | ForEach-Object { "$_.obj" })
    & (Join-Path $bin 'link.exe') /NOLOGO /MACHINE:X64 /SUBSYSTEM:CONSOLE /OUT:Atlas.Mesh.exe /NXCOMPAT /DYNAMICBASE /HIGHENTROPYVA /guard:cf /BREPRO /OPT:REF /OPT:ICF "/LIBPATH:$Tools/lib/x64" "/LIBPATH:$lib/ucrt/x64" "/LIBPATH:$lib/um/x64" ufbx.obj @inputs kernel32.lib
    if($LASTEXITCODE){throw 'Mesh worker link failed'}
    & (Join-Path $bin 'dumpbin.exe') /dependents Atlas.Mesh.exe
    if($LASTEXITCODE){throw 'Could not inspect dependencies'}
    & .\Atlas.Mesh.exe --identify
    if($LASTEXITCODE){throw 'Mesh worker failed its identification check'}
    $hash=(Get-FileHash -LiteralPath './Atlas.Mesh.exe' -Algorithm SHA256).Hash.ToLowerInvariant()
    if($UpdateVendor) {
        $out=[IO.Directory]::CreateDirectory((Join-Path $root 'vendor/MeshKit')).FullName
        $licenses=[IO.Directory]::CreateDirectory((Join-Path $root 'licenses/MeshKit')).FullName
        Copy-Item -LiteralPath ./Atlas.Mesh.exe -Destination $out
        Copy-Item -LiteralPath ./LICENSE.md -Destination (Join-Path $licenses 'meshoptimizer-1.3-MIT.md')
        Copy-Item -LiteralPath ./ufbx.LICENSE -Destination (Join-Path $licenses 'ufbx-0.25.0.txt')
        [IO.File]::WriteAllText((Join-Path $PSScriptRoot 'runtime.sha256'),"$hash  Atlas.Mesh.exe`n",[Text.UTF8Encoding]::new($false))
    }
    Write-Output "Atlas.Mesh.exe   $hash"
} finally { Pop-Location }
