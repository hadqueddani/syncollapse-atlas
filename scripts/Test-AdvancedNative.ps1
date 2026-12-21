#requires -Version 7.0
# Use the single scale-report-*.json filename emitted by Test-AdvancedScale.ps1 -Suite All.
param([Parameter(Mandatory)][ValidatePattern('^scale-report-[a-f0-9]{32}\.json$')][string]$ScaleReport)
. "$PSScriptRoot/Environment.ps1"
if(!$IsWindows){throw 'A real Windows desktop session is required.'}
$base=Join-Path $root 'artifacts/Advanced'
$report=Get-Content -LiteralPath (Join-Path $base $ScaleReport) -Raw | ConvertFrom-Json -AsHashtable
$keys=foreach($case in 'seed','revision','frames','dense'){
    $ids=@($report.Keys | Where-Object {$report[$_].workload -eq $case})
    if($ids.Count -ne 1 -or $ids[0] -cnotmatch '^scale-[0-9a-f]{10}$'){throw "Missing $case"}
    $ids[0]
}
$folder=[IO.Directory]::CreateDirectory((Join-Path $base ('native-'+[guid]::NewGuid().ToString('N')))).FullName
$prior=$env:ATLAS_ADVANCED_SET,$env:ATLAS_CAPTURE,$env:TEMP,$env:TMP
Push-Location $root
try {
    $env:ATLAS_ADVANCED_SET=$keys -join ','
    $env:ATLAS_CAPTURE=$folder
    $env:TEMP=$env:TMP=[IO.Directory]::CreateDirectory((Join-Path $folder 'scratch')).FullName
    Write-Host $folder
    Invoke-AtlasDotnet test tests/Atlas.Tests --no-restore -c Release -v minimal '-m:3' --filter 'FullyQualifiedName~AdvancedToolsNativeWindow' --logger 'trx;LogFileName=native.trx' --results-directory $folder
    Write-Output (Get-Item -LiteralPath (Join-Path $folder 'advanced-native.json')).FullName
} finally {
    Set-AtlasProcessVariable ATLAS_ADVANCED_SET $prior[0]
    Set-AtlasProcessVariable ATLAS_CAPTURE $prior[1]
    Set-AtlasProcessVariable TEMP $prior[2]
    Set-AtlasProcessVariable TMP $prior[3]
    Pop-Location
}
