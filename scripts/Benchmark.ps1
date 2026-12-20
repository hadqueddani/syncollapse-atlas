. "$PSScriptRoot/Environment.ps1"
Push-Location $root
try {
    $env:ATLAS_SCALE = 'full'
    $env:ATLAS_REPORT = Join-Path $root 'validation\scale.json'
    Invoke-AtlasDotnet test tests/Atlas.Tests --no-restore -c Release --filter 'FullyQualifiedName~ScanWhileDispatcherRemainsResponsive' -v minimal
    Get-Content -LiteralPath $env:ATLAS_REPORT
} finally {
    Remove-Item Env:\ATLAS_SCALE,Env:\ATLAS_REPORT -ErrorAction SilentlyContinue
    Pop-Location
}
