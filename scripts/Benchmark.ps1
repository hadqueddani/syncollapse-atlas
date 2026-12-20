. "$PSScriptRoot/Environment.ps1"
Push-Location $root
try {
    $env:ATLAS_SCALE = 'full'
    $lab=Join-Path $root 'artifacts\Measurements'
    $null=[IO.Directory]::CreateDirectory($lab)
    $env:ATLAS_REPORT=Join-Path $lab ('scale-'+[guid]::NewGuid().ToString('N')+'.json')
    Write-Host "Evidence path $env:ATLAS_REPORT"
    Invoke-AtlasDotnet test tests/Atlas.Tests --no-restore -c Release --filter 'FullyQualifiedName~ScanWhileDispatcherRemainsResponsive' -v minimal
    Get-Content -LiteralPath $env:ATLAS_REPORT
} finally {
    Remove-Item Env:\ATLAS_SCALE,Env:\ATLAS_REPORT -ErrorAction SilentlyContinue
    Pop-Location
}
