#requires -Version 7.0
param([ValidateRange(1,2000)][int]$PerFamily=500)
. "$PSScriptRoot\Environment.ps1"
$null=& "$PSScriptRoot\Check-Tools.ps1"
$lab=Join-Path $root 'artifacts\Measurements'
$null=[IO.Directory]::CreateDirectory($lab)
$report=Join-Path $lab ("optimizer-"+[guid]::NewGuid().ToString('N')+".json")
$names='ATLAS_TEST_FFMPEG','ATLAS_OPTIMIZER_COUNT','ATLAS_MEASUREMENTS'
$previous=@{}
foreach ($name in $names) {$previous[$name]=[Environment]::GetEnvironmentVariable($name)}
Push-Location $root
try {
    $env:ATLAS_TEST_FFMPEG=Join-Path $root 'vendor\MediaKit\ffmpeg.exe'
    $env:ATLAS_OPTIMIZER_COUNT="$PerFamily"
    $env:ATLAS_MEASUREMENTS=$report
    Invoke-AtlasDotnet restore Atlas.slnx --locked-mode --verbosity quiet
    $trx=([IO.Path]::GetFileNameWithoutExtension($report)+'.trx')
    Write-Host "Evidence folder $lab $trx"
    Invoke-AtlasDotnet test tests/Atlas.Tests -c Release --no-restore --filter 'FullyQualifiedName~OptimizerScaleTests' --verbosity minimal --logger "trx;LogFileName=$trx" --results-directory $lab
    $r=Get-Content -LiteralPath $report -Raw | ConvertFrom-Json
    if ($r.result.processed -ne $PerFamily*3 -or $r.result.failed -or $r.result.pending) {throw 'Incomplete benchmark.'}
    Write-Host ("Verified {0} files. Scan {1} ms. Warm scan {2} ms. Queue {3} ms." -f $r.result.processed,$r.coldMs,$r.warmMs,$r.queueMs)
    Write-Output $report
} finally {
    Pop-Location
    foreach ($name in $names) {[Environment]::SetEnvironmentVariable($name,$previous[$name])}
}
