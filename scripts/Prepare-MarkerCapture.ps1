#requires -Version 7.0
param([Parameter(Mandatory)][ValidatePattern('^Atlas130[A-Za-z0-9_-]{1,36}$')][string]$Label)
. "$PSScriptRoot/Environment.ps1"
$lab=Join-Path $root "artifacts/UnityLab/$Label"
if (!(Test-Path -LiteralPath "$lab/.atlas-lab-only") -or (Get-Item -LiteralPath $lab).Attributes -band [IO.FileAttributes]::ReparsePoint) {
    throw 'Isolated recording required'
}
$source=Join-Path $lab 'player-performance.json'
if(!(Test-Path -LiteralPath $source)){
    $files=@(Get-ChildItem -LiteralPath "$lab/Library/SyncollapseAtlas" -Filter 'performance-*.json' -File)
    if ($files.Count -ne 1){throw 'One recording required'}
    $source=$files[0].FullName
}
$f=Get-Item -LiteralPath $source
if($f.Attributes -band [IO.FileAttributes]::ReparsePoint -or $f.Length -gt 4MB){throw 'Unexpected recording'}
$lines=[IO.File]::ReadAllLines($source)
$header=$lines[1]|ConvertFrom-Json -AsHashtable
if($lines[0] -ne '[' -or $header.schema -ne 'atlas.performance' -or $header.version -ne 1 -or
    $header.device.scene -ne 'Marker Run' -or $header.origin -notin 'Editor','DevelopmentPlayer'){throw 'Unexpected header'}
$header.buildId=''
$header.label='Signal Harbor · Marker Run'
$header.options='Batch lab. Camera.Render 960 x 540. Hardware redacted.'
foreach($key in @('cpu','gpu','system')){ $header.device[$key]='' }
foreach($key in @('ramMiB','gpuMiB')){ $header.device.Remove($key) }
$lines[1]=$header|ConvertTo-Json -Depth 12 -Compress
# Frame rows and load evidence keep their original encoding. Write only a new artifact.
$lines[1]=$lines[1].Replace([string][char]13,'')
$data=[string]::Join([char]10,$lines)+[char]10
if($data -match '(?i)Atlas130|UnityLab|[A-Z]:[\\/]|/Users/|/(?:home|mnt)/' -or
    $data.IndexOf($env:USERNAME,[StringComparison]::OrdinalIgnoreCase) -ge 0){throw 'Inspect this recording for identifying data'}
$rows=$data|ConvertFrom-Json -AsHashtable
if($rows[-1].kind -ne 'complete' -or $rows[-1].issues -ne 0 -or @($rows|Where-Object type -eq 'Asset').Count -ne 2){
    throw 'Recording must have full marker evidence'
}
$target=Join-Path $lab ("MarkerRun."+$header.origin+".performance.json")
$stream=[IO.File]::Open($target,[IO.FileMode]::CreateNew)
try{$bytes=[Text.UTF8Encoding]::new($false).GetBytes($data); $stream.Write($bytes,0,$bytes.Length)}finally{$stream.Dispose()}
Write-Output $target
