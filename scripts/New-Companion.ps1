# PowerShell 7.4+ on Windows. Build only from the reviewed package, without npm or an external archiver.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Package,
    [Parameter(Mandatory)][string]$Output,
    [switch]$VerifyOnly
)
. "$PSScriptRoot/Environment.ps1"
$source=(Resolve-Path -LiteralPath $Package).Path
$target=[IO.Path]::GetFullPath($Output)
if ([IO.Path]::GetExtension($target) -cne '.tgz' -or
    $target.StartsWith($source.TrimEnd('\')+'\',[StringComparison]::OrdinalIgnoreCase)) {throw 'Choose a .tgz outside the package.'}
if ((Get-Item -LiteralPath $source -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) {throw 'Package cannot be a link.'}
$release=Get-Content -LiteralPath (Join-Path $root 'packaging/release.json') -Raw | ConvertFrom-Json
$entries=[Collections.Generic.SortedDictionary[string,IO.FileInfo]]::new([StringComparer]::Ordinal)
foreach($item in Get-ChildItem -LiteralPath $source -Force -Recurse) {
    $path=[IO.Path]::GetRelativePath($source,$item.FullName).Replace('\','/')
    if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint -or $path -cnotmatch '^(?:Editor|Runtime|[a-zA-Z0-9_-]+\.)[a-zA-Z0-9_./-]*$') {
        throw "Unexpected package entry $path"
    }
    if ($item.PSIsContainer) {continue}
    if ($item.Extension -cnotin '.md','.meta','.cs','.asmdef','.json' -or $item.Length -le 0 -or $item.Length -gt 2MB) {
        throw "Review package file $path"
    }
    $entries.Add('package/'+$path,$item)
}
foreach($key in 'package.json','LICENSE.md','README.md','Editor/AtlasExport.cs','Runtime/AtlasUsage.cs') {
    if (!$entries.ContainsKey("package/$key")) {throw "Missing package file $key"}
}
$description=Get-Content -LiteralPath (Join-Path $source 'package.json') -Raw | ConvertFrom-Json
if ($description.name -cne 'com.syncollapse.atlas' -or $description.version -cne $release.label) {throw 'Wrong companion identity.'}
$memory=[IO.MemoryStream]::new()
try {
    $zip=[IO.Compression.GZipStream]::new($memory,[IO.Compression.CompressionLevel]::Optimal,$true)
    try {
        $writer=[System.Formats.Tar.TarWriter]::new($zip,[System.Formats.Tar.TarEntryFormat]::Ustar,$true)
        try {
            foreach($pair in $entries.GetEnumerator()) {
                $content=$pair.Value.OpenRead()
                try {
                    $entry=[System.Formats.Tar.UstarTarEntry]::new([System.Formats.Tar.TarEntryType]::RegularFile,$pair.Key)
                    $entry.Mode=[IO.UnixFileMode]420
                    $entry.ModificationTime=[DateTimeOffset]::UnixEpoch
                    $entry.DataStream=$content
                    $writer.WriteEntry($entry)
                } finally {$content.Dispose()}
            }
        } finally {$writer.Dispose()}
    } finally {$zip.Dispose()}
    $memory.Position=0
    $expected=(Get-FileHash -InputStream $memory).Hash
    if (!$VerifyOnly) {
        $null=[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($target))
        $file=[IO.File]::Open($target,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::None)
        try { $memory.Position=0; $memory.CopyTo($file) } finally { $file.Dispose() }
    }
} finally {$memory.Dispose()}
$file=[IO.File]::OpenRead($target)
try {
    if ((Get-FileHash -InputStream $file).Hash -cne $expected) {throw 'Package differs from the reviewed source on this toolchain.'}
    $file.Position=0
    $zip=[IO.Compression.GZipStream]::new($file,[IO.Compression.CompressionMode]::Decompress,$true)
    try {
        $reader=[System.Formats.Tar.TarReader]::new($zip,$true)
        try {
            foreach($pair in $entries.GetEnumerator()) {
                $entry=$reader.GetNextEntry()
                if (!$entry -or $entry.EntryType -ne 'RegularFile' -or $entry.Name -cne $pair.Key -or
                    $entry.Length -ne $pair.Value.Length -or
                    (Get-FileHash -InputStream $entry.DataStream).Hash -cne (Get-FileHash -LiteralPath $pair.Value.FullName).Hash) {
                    throw "Invalid entry $($pair.Key)"
                }
            }
            if ($reader.GetNextEntry()) {throw 'Unexpected extra package entry.'}
        } finally {$reader.Dispose()}
    } finally {$zip.Dispose()}
} finally {$file.Dispose()}
[ordered]@{ package=$description.name; version=$description.version; files=$entries.Count; format='ustar+gzip'; sha256=$expected }
