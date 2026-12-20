# Create a single-root portable ZIP. Never package a previously launched installation.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Publish,
    [Parameter(Mandatory)][string]$Output
)
. "$PSScriptRoot/Environment.ps1"
$release=Get-Content -LiteralPath (Join-Path $root 'packaging/release.json') -Raw | ConvertFrom-Json
$source=(Resolve-Path -LiteralPath $Publish).Path
$target=[IO.Path]::GetFullPath($Output)
if ([IO.Path]::GetExtension($target) -ne '.zip' -or (Test-Path -LiteralPath $target)) { throw 'Use a fresh ZIP output.' }
if (!(Test-Path -LiteralPath (Join-Path $source 'Atlas.Desktop.exe')) -or (Test-Path -LiteralPath (Join-Path $source 'portable.flag')) -or
    (Test-Path -LiteralPath (Join-Path $source 'Data')) -or !(Test-Path -LiteralPath (Join-Path $source 'licenses\runtime-packages.json'))) {
    throw 'Use an inspected, unmodified publish directory.'
}
$files=Get-ChildItem -LiteralPath $source -Force -Recurse | Sort-Object FullName
$null=[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($target))
$zip=[IO.Compression.ZipFile]::Open($target,[IO.Compression.ZipArchiveMode]::Create)
try {
    foreach ($file in $files) {
        if($file.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Links cannot be shipped.' }
        if($file.PSIsContainer) { continue }
        $path=$release.name+'/'+[IO.Path]::GetRelativePath($source,$file.FullName).Replace('\','/')
        $null=[IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip,$file.FullName,$path,[IO.Compression.CompressionLevel]::Optimal)
    }
    $null=$zip.CreateEntry($release.name+'/portable.flag')
} finally { $zip.Dispose() }
Write-Output "Created $target"
