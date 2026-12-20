. "$PSScriptRoot/Environment.ps1"
Push-Location $root
try {
    $env:ATLAS_BACKUP_SCALE='full'
    $lab=Join-Path $root 'artifacts\Measurements'
    $null=[IO.Directory]::CreateDirectory($lab)
    $env:ATLAS_BACKUP_REPORT=Join-Path $lab ('backup-scale-'+[guid]::NewGuid().ToString('N')+'.json')
    Write-Host "Evidence path $env:ATLAS_BACKUP_REPORT"
    Invoke-AtlasDotnet test tests/Atlas.Tests --no-restore -c Release --filter 'FullyQualifiedName~StreamWrittenDataAndRecover' -v minimal
    Get-Content -LiteralPath $env:ATLAS_BACKUP_REPORT
} finally {
    Remove-Item Env:\ATLAS_BACKUP_SCALE,Env:\ATLAS_BACKUP_REPORT -ErrorAction SilentlyContinue
    Pop-Location
}
