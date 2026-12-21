#requires -Version 7.0
# Generates only synthetic data inside newly allocated artifacts/Advanced/scale-* directories.
param(
    [ValidateRange(512,200000)][int]$Assets=128000,
    [ValidateRange(10000,1200000)][int]$Frames=1080000,
    [ValidateRange(1024,3000000)][int]$Paths=128000,
    [ValidateRange(32,1200)][int]$Grid=1024,
    [ValidateRange(1,256)][int]$Models=64,
    [ValidateSet('All','Catalog','Streams','Geometry')][string]$Suite='All'
)
. "$PSScriptRoot/Environment.ps1"
Push-Location $root
try {
    $base=[IO.Directory]::CreateDirectory((Join-Path $root 'artifacts/Advanced')).FullName
    $exe='tools/EngineeringLab/bin/Release/net10.0/EngineeringLab.dll'
    Invoke-AtlasDotnet build tools/EngineeringLab -c Release --no-restore -v quiet
    $runs=[ordered]@{}
    function Invoke-AtlasScaleCase([string]$Work,[string[]]$Values) {
        $capture=@(& dotnet $exe advanced scale $Work @Values | ForEach-Object {Write-Host $_; $_})
        if($LASTEXITCODE -or !$capture){ throw "Scale check failed for $Work" }
        $dir=$capture[0]
        $id=Split-Path $dir -Leaf
        if((Split-Path $dir -Parent) -ne $base -or $id -cnotmatch '^scale-[a-f0-9]{10}$'){throw 'Unexpected lab output'}
        $report=Get-Content -Raw -LiteralPath (Join-Path $dir "$Work.json") | ConvertFrom-Json
        if(!$report.synthetic -or $report.error -or $report.workload -ne $Work -or !$report.result){throw 'Invalid report'}
        $runs[$id]=$report
        return $id
    }
    if($Suite -in 'All','Catalog'){
        $project=Invoke-AtlasScaleCase seed $Assets
        foreach($work in 'scan','rescan','graph','graph-warm','snapshot','snapshot-warm','cancel'){
            $null=Invoke-AtlasScaleCase $work $project
        }
        $revision=Invoke-AtlasScaleCase revision $Assets
        foreach($work in 'diff','diff-warm','snapshot-diff'){
            $null=Invoke-AtlasScaleCase $work @($project,$revision)
        }
    }
    if($Suite -in 'All','Streams'){
        $null=Invoke-AtlasScaleCase frames $Frames
        $null=Invoke-AtlasScaleCase bursts $Paths
    }
    if($Suite -in 'All','Geometry'){
        $null=Invoke-AtlasScaleCase dense $Grid
        $null=Invoke-AtlasScaleCase batch $Models
    }
    $name=Join-Path $base ("scale-report-"+[guid]::NewGuid().ToString('N')+".json")
    $runs | ConvertTo-Json -Depth 14 | Out-File -LiteralPath $name -Encoding utf8 -NoClobber
    Write-Output $name
} finally {
    Pop-Location
}
