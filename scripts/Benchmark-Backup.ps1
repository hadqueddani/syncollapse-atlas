. "$PSScriptRoot/Environment.ps1"
Push-Location $root
try {
    $env:ATLAS_BACKUP_SCALE='full'
    $env:ATLAS_BACKUP_REPORT=Join-Path $root 'validation\backup-scale.json'
    Invoke-AtlasDotnet test tests/Atlas.Tests --no-restore -c Release --filter 'FullyQualifiedName~StreamWrittenDataAndRecover' -v minimal
    Get-Content -LiteralPath $env:ATLAS_BACKUP_REPORT
} finally {
    Remove-Item Env:\ATLAS_BACKUP_SCALE,Env:\ATLAS_BACKUP_REPORT -ErrorAction SilentlyContinue
    Pop-Location
}
