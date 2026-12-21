param([Parameter(Mandatory)][string]$Publish)
. "$PSScriptRoot/Environment.ps1"
$allowed = [ordered]@{
  'runtimepack.Microsoft.NETCore.App.Runtime.win-x64/10.0.16' = 'MIT'
  'Microsoft.Data.Sqlite/10.0.16' = 'MIT'
  'Microsoft.CodeAnalysis.CSharp/5.13.0' = 'MIT'
  'Microsoft.CodeAnalysis.Common/5.13.0' = 'MIT'
  'Microsoft.Data.Sqlite.Core/10.0.16' = 'MIT'
  'Microsoft.Extensions.DependencyInjection/10.0.16' = 'MIT'
  'Microsoft.Extensions.DependencyInjection.Abstractions/10.0.16' = 'MIT'
  'Avalonia/12.2.2'='MIT'
  'Avalonia.Remote.Protocol/12.2.2'='MIT'
  'Avalonia.Win32/12.2.2'='MIT'
  'Avalonia.Themes.Fluent/12.2.2'='MIT'
  'Avalonia.Skia/12.2.2'='MIT'
  'Avalonia.HarfBuzz/12.2.2'='MIT'
  'HarfBuzzSharp/8.3.1.3'='MIT'
  'HarfBuzzSharp.NativeAssets.Win32/8.3.1.3'='MIT'
  'Avalonia.Angle.Windows.Natives/2.1.27548.20260419'='BSD-3-Clause'
  'CommunityToolkit.Mvvm/8.4.2'='MIT'
  'MicroCom.Runtime/0.11.7'='MIT'
  'NAudio.Core/2.4.0'='MIT'
  'NAudio.WinMM/2.4.0'='MIT'
  'SkiaSharp/3.119.4'='MIT'
  'SkiaSharp.NativeAssets.Win32/3.119.4'='MIT'
  'SQLitePCLRaw.bundle_e_sqlite3/2.1.14'='Apache-2.0'
  'SQLitePCLRaw.core/2.1.14'='Apache-2.0'
  'SQLitePCLRaw.lib.e_sqlite3/2.1.14'='Apache-2.0'
  'SQLitePCLRaw.provider.e_sqlite3/2.1.14'='Apache-2.0'
}
$folder = (Resolve-Path -LiteralPath $Publish).Path
$graph = Get-Content -LiteralPath (Join-Path $folder 'Atlas.Desktop.deps.json') -Raw | ConvertFrom-Json -AsHashtable
$cache = (dotnet nuget locals global-packages --list).Split(' ',2)[1]
$inventory = foreach ($key in $graph.libraries.Keys) {
    if ($graph.libraries[$key].type -eq 'project' -and $key.StartsWith('Atlas.')) { continue }
    if (!$allowed.Contains($key)) { throw "Dependency requires a new review: $key" }
    $id, $version = ($key -replace '^runtimepack\.','').Split('/')
    $directory = Join-Path $cache ($id.ToLowerInvariant() + '/' + $version)
    $spec = ([xml](Get-Content -LiteralPath (Get-ChildItem -LiteralPath $directory -Filter '*.nuspec').FullName -Raw)).package.metadata
    if ($spec.license.type -eq 'expression' -and $spec.license.InnerText -ne $allowed[$key]) { throw "License change on $key" }
    $sha = (Get-Content -LiteralPath (Get-ChildItem -LiteralPath $directory -Filter '*.nupkg.sha512').FullName -Raw).Trim()
    $contentHash = (Get-Content -LiteralPath (Join-Path $directory '.nupkg.metadata') -Raw | ConvertFrom-Json).contentHash
    if ($graph.libraries[$key].sha512 -and $graph.libraries[$key].sha512 -cne ('sha512-'+$contentHash)) { throw "NuGet content hash mismatch $key" }
    $inputStream = [IO.File]::OpenRead((Get-ChildItem -LiteralPath $directory -Filter '*.nupkg').FullName)
    try { $observed = [Convert]::ToBase64String([Security.Cryptography.SHA512]::HashData($inputStream)) } finally { $inputStream.Dispose() }
    if ($observed -cne $sha) { throw "Package archive SHA-512 mismatch $key" }
    [ordered]@{ name=$id; version=$version; license=$allowed[$key]; publisher=$spec.authors; copyright=$spec.copyright; archiveSha512=$sha; nugetContentSha512=$contentHash; source="https://www.nuget.org/packages/$id/$version" }
}
if ($inventory.Count -ne $allowed.Count) { throw 'Review inventory after dependency changes' }
$licenseDir = Join-Path $folder 'licenses'
[void][IO.Directory]::CreateDirectory($licenseDir)
$inventory | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $licenseDir 'runtime-packages.json') -Encoding utf8NoBOM
if (Get-ChildItem -LiteralPath $folder -Recurse -File -Include '*.pdb','*.db','*.sqlite','*.sqlite3','*.sqlite3-*','*.log','*.user','*.pfx') { throw 'Development or state files found in the release' }
Write-Output "Checked $($inventory.Count) runtime packages."
