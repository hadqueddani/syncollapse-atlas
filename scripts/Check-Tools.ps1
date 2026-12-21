#requires -Version 7.0
param([string]$Application=(Join-Path $PSScriptRoot '..\vendor'))
$ErrorActionPreference='Stop'
$totals=[ordered]@{}
foreach ($kit in 'MediaKit','GitKit','MeshKit') {
    $folder=(Resolve-Path -LiteralPath (Join-Path $Application $kit)).Path
    if ((Get-Item -LiteralPath $folder).Attributes -band [IO.FileAttributes]::ReparsePoint) {throw 'Linked tool folder.'}
    $list=Get-Content -LiteralPath (Join-Path $PSScriptRoot "..\tools\$kit\runtime.sha256")
    $expected=@{}
    foreach ($line in $list) {
        if ($line -cnotmatch '^(?<hash>[0-9a-f]{64})  (?<leaf>[a-zA-Z0-9_./-]+)$') {throw "Invalid $kit manifest line."}
        $key=$Matches.leaf
        if (($key.Split('/') | Where-Object {$_ -in @('','.','..')}).Count -or $expected.ContainsKey($key)) {throw "Unexpected $kit key."}
        $expected[$key]=$Matches.hash
    }
    $all=Get-ChildItem -LiteralPath $folder -Recurse -Force
    if (@($all | Where-Object { $_.Attributes -band [IO.FileAttributes]::ReparsePoint }).Count) {throw "Linked $kit component."}
    $files=@($all | Where-Object { !$_.PSIsContainer })
    $minimum=if($kit -eq 'MeshKit'){1}else{2}
    if ($files.Count -ne $expected.Count -or $files.Count -lt $minimum) {throw "Incomplete or unexpected contents of $kit."}
    foreach ($f in $files) {
        $key=[IO.Path]::GetRelativePath($folder,$f.FullName).Replace('\','/')
        if ((Get-FileHash -LiteralPath $f.FullName -Algorithm SHA256).Hash -ne $expected[$key]) {throw "Unexpected digest for $kit/$key"}
    }
    $totals[$kit]=$files.Count
}
return $totals
