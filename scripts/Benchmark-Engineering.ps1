. "$PSScriptRoot/Environment.ps1"
Push-Location $root
try {
    $env:ATLAS_ENGINEERING_SCALE = 'full'
    $lab=Join-Path $root 'artifacts/Measurements'
    $null=[IO.Directory]::CreateDirectory($lab)
    $env:ATLAS_ENGINEERING_REPORT=Join-Path $lab ('engineering-'+[guid]::NewGuid().ToString('N')+'.json')
    Write-Host "Synthetic data, native Win32 window. Evidence path $env:ATLAS_ENGINEERING_REPORT"
    Invoke-AtlasDotnet test tests/Atlas.Tests --no-restore -c Release --filter 'FullyQualifiedName~EngineeringNativeWindowStress' -v minimal
    Get-Content -LiteralPath $env:ATLAS_ENGINEERING_REPORT
} finally {
    Remove-Item Env:\ATLAS_ENGINEERING_SCALE,Env:\ATLAS_ENGINEERING_REPORT -ErrorAction SilentlyContinue
    Pop-Location
}
