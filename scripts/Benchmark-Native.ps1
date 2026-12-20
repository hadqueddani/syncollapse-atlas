. "$PSScriptRoot/Environment.ps1"
Push-Location $root
try {
    $env:ATLAS_NATIVE_SCALE='full'
    $env:ATLAS_NATIVE_REPORT=Join-Path $root 'validation\native-window.json'
    Invoke-AtlasDotnet test tests/Atlas.Tests --no-restore -c Release --filter 'FullyQualifiedName~ScanAndReadReportsInNativeWindow' -v minimal
    Get-Content -LiteralPath $env:ATLAS_NATIVE_REPORT
} finally {
    Remove-Item Env:\ATLAS_NATIVE_SCALE,Env:\ATLAS_NATIVE_REPORT -ErrorAction SilentlyContinue
    Pop-Location
}
