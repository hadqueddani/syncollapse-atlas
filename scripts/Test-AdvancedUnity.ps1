#requires -Version 7.0
param([Parameter(Mandatory)][ValidatePattern('^Atlas130[A-Za-z0-9_-]{1,36}$')][string]$Label,
    [ValidateSet('Play','Pause','Development','Overhead','Disable','NoPerformance','Production','Models','Lods','Expand','VerifyRoute','Lease','Preview','Paint','Voyage','DevelopmentRoute')][string]$Action='Play',
    [ValidatePattern('^[a-zA-Z0-9_-]+$')][string]$LodFixture='lod-group-a',
    [switch]$NoGraphics)
. "$PSScriptRoot/Environment.ps1"
$parent=Join-Path $root 'artifacts/UnityLab'
$lab=Join-Path $parent $Label
if(Test-Path -LiteralPath $lab){throw 'A fresh Atlas130 lab is required.'}
$null=[IO.Directory]::CreateDirectory($parent)
$original=Join-Path $root 'samples/Signal Harbor'
$companion=Join-Path $root 'packages/com.syncollapse.atlas'
foreach($path in @($original,$companion,$parent)){
    if((Get-Item -LiteralPath $path).Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'Linked source'}
}
Copy-Item -LiteralPath $original -Destination $lab -Recurse
Copy-Item -LiteralPath $companion -Destination "$lab/Packages" -Recurse
$null=[IO.Directory]::CreateDirectory("$lab/Assets/Editor")
if($Action -in 'Disable','NoPerformance'){
    Copy-Item -LiteralPath "$root/tools/UnityLab/AdvancedOff.cs" -Destination "$lab/Assets/Editor"
    $symbol=if($Action -eq 'Disable'){'ATLAS_DISABLE_COMPANION'}else{'ATLAS_DISABLE_PERFORMANCE'}
    if(Test-Path -LiteralPath "$lab/Assets/csc.rsp"){throw 'Unexpected response file'}
    Set-Content -LiteralPath "$lab/Assets/csc.rsp" -Value "-define:$symbol" -Encoding ascii
} else {
    Copy-Item -LiteralPath "$root/tools/UnityLab/AdvancedLab.cs" -Destination "$lab/Assets/Editor"
    Copy-Item -LiteralPath "$root/tools/UnityLab/AdvancedPause.cs" -Destination "$lab/Assets/Editor"
    Copy-Item -LiteralPath "$root/tools/UnityLab/AdvancedHarbor.cs" -Destination "$lab/Assets/Editor"
    Copy-Item -LiteralPath "$root/tools/UnityLab/AdvancedPlayer.cs" -Destination "$lab/Assets"
    Copy-Item -LiteralPath "$root/tools/UnityLab/AdvancedCost.cs" -Destination "$lab/Assets"
}
Set-Content -LiteralPath "$lab/.atlas-lab-only" -Value 'Isolated advanced tools lab'
if($Action -eq 'Lods'){
    $store=Join-Path $root "artifacts/Advanced/captures/$LodFixture"
    $model=Join-Path $store 'Model.atlaslod'
    $index=Join-Path $store 'atlas-geometry.json'
    foreach($entry in @($store,$model,$index)){
        if((Get-Item -LiteralPath $entry).Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'Linked fixture'}
    }
    $manifest=Get-Content -LiteralPath $index -Raw | ConvertFrom-Json
    $expected=$manifest.artifacts|Where-Object name -eq 'Model.atlaslod'
    if($manifest.format -ne 'atlas.geometry' -or (Get-FileHash -LiteralPath $model).Hash -ne $expected.sha256){throw 'Incorrect fixture'}
    Copy-Item -LiteralPath $model -Destination "$lab/Assets/Harbor/Markers/HarborLOD.atlaslod"
    Copy-Item -LiteralPath $index -Destination "$lab/.lod-expect.json"
}
if($Action -eq 'Lease') {
    if(Test-Path -LiteralPath "$lab/.git"){throw 'Unexpected repository in sample'}
    git -C $lab init --quiet
    if($LASTEXITCODE -or !(Test-Path -LiteralPath "$lab/.git/HEAD")){throw 'Cannot isolate lab repository'}
    Set-Content -LiteralPath "$lab/.gitignore" -Value "/*`n!/Assets/`n/Assets/*`n!/Assets/Lease.txt`n!/Assets/Lease.txt.meta"
    Set-Content -LiteralPath "$lab/Assets/Lease.txt" -Value 'Atlas original QA fixture'
    Set-Content -LiteralPath "$lab/Assets/Lease.txt.meta" -Value "fileFormatVersion: 2`nguid: 006ec4b90f7d49c1ad55d1e57b432fd8`nTextScriptImporter:`n  externalObjects: {}`n  userData: `n  assetBundleName: `n  assetBundleVariant: "
    git -C $lab -c core.autocrlf=false add -- Assets/Lease.txt Assets/Lease.txt.meta
    if($LASTEXITCODE){throw 'Stage lab files'}
    git -C $lab -c user.name=Atlas -c user.email=atlas@localhost -c commit.gpgSign=false commit --quiet -m 'Add isolated lease fixture'
    if($LASTEXITCODE){throw 'Fixture commit failed'}
}
$log=Join-Path $parent "$Label.log"
$running=unity editors running --format json|ConvertFrom-Json
if($running.data.instances.projectPath -contains $lab -or (Test-Path -LiteralPath "$lab/Temp/UnityLockfile")){throw 'Lab already open'}
$cursor=unity command console status --project-path $lab --format json --timeout 3 | ConvertFrom-Json
if($cursor.success){throw 'Expected a new batch project'}
Write-Output ("Batch console starts in a private log ("+$cursor.errors.code+"): "+$log)
$editorArgs=@('-executeMethod',"AdvancedLab.$Action")
if($NoGraphics){$editorArgs=@('-nographics')+$editorArgs}
if($Action -in 'Play','Pause','Lease','Preview','Paint','Voyage'){
    # unity run injects -quit and would exit before the Play Mode transition.
    $pass='-logFile "'+$log+'" '+($editorArgs -join ' ')
    $open=unity open $lab --batchmode --editor-version 6000.3.8f1 --non-interactive --format json --args $pass | ConvertFrom-Json
    if(!$open.success -or !$open.data.launchedPid){throw ($open|ConvertTo-Json -Depth 5)}
    $editor=Get-Process -Id $open.data.launchedPid -ErrorAction SilentlyContinue
    if($editor -and !$editor.WaitForExit(1200000)){throw 'Await the existing batch job.'}
    $result=0
} else {
    unity run $lab --editor-version 6000.3.8f1 --non-interactive --no-accelerator --log-file $log --no-tail --format json -- @editorArgs
    $result=$LASTEXITCODE
}
Select-String -LiteralPath $log -Pattern 'error CS|error while resolving|Exception:|\[Atlas|Aborting batchmode|Compilation failed|Failed to resolve|warning CS'| Select-Object -Last 15|ForEach-Object {$_.Line}
if($result){throw "Unity lab failed ($result)"}
if($Action -in 'Preview','Paint' -and !(Test-Path -LiteralPath "$lab/Transit-2.png")){throw 'Missing screenshots.'}
if($Action -eq 'Pause' -and !(Test-Path -LiteralPath "$lab/.pause-passed")){throw 'Paused test did not finish.'}
if($Action -in 'Play','Pause','Voyage' -and !(Get-ChildItem -LiteralPath "$lab/Library/SyncollapseAtlas" -Filter 'performance-*.json')){throw 'Recording missing'}
if($Action -eq 'Lease' -and !(Test-Path -LiteralPath "$lab/.lease-passed")){throw 'No editor lease results.'}
if($Action -in 'Expand','VerifyRoute' -and !(Test-Path -LiteralPath "$lab/.expanded")){throw 'Harbor verification did not finish.'}
if($Action -eq 'Lods' -and !(Test-Path -LiteralPath "$lab/.lod-passed")){throw 'No Unity LOD verification.'}
if($Action -eq 'Models' -and !(Test-Path -LiteralPath "$lab/.models-passed")){throw 'No model results.'}
if($Action -in 'Disable','NoPerformance' -and !(Test-Path -LiteralPath "$lab/.disable-passed")){throw 'Opt-out was not verified'}
if($Action -eq 'Overhead'){
    $app=Join-Path $lab 'Lab-Development/AtlasLab.exe'
    $p=Start-Process -FilePath $app -WindowStyle Hidden -WorkingDirectory $lab -ArgumentList @('-batchmode','-screen-width','1280','-screen-height','720','-screen-fullscreen','0','-logFile','cost.log','-atlas-lab-cost') -PassThru
    if(!$p.WaitForExit(200000)){ $p.Kill($true);throw 'Measurement timed out' }
    Select-String -LiteralPath "$lab/cost.log" -Pattern '\[Atlas|Exception:'|ForEach-Object Line
    if($p.ExitCode -or !(Test-Path -LiteralPath "$lab/Timing/intervals.txt")){throw 'Incomplete measurement'}
}
if($Action -in 'Development','DevelopmentRoute'){
    $app=Join-Path $lab 'Lab-Development/AtlasLab.exe'
    $p=Start-Process -FilePath $app -WindowStyle Hidden -WorkingDirectory $lab -ArgumentList @('-batchmode','-screen-width','1280','-screen-height','720','-screen-fullscreen','0','-logFile','player.log','-atlas-performance','12') -PassThru
    if(!$p.WaitForExit(120000)){$p.Kill($true); throw 'Lab timed out'}
    if($p.ExitCode){throw "Player failed ($($p.ExitCode))"}
    $reports=Join-Path $env:USERPROFILE "AppData/LocalLow/SYNCOLLAPSE-Tests/$Label/SyncollapseAtlas"
    $file=Get-ChildItem -LiteralPath $reports -File -Filter 'performance-*.json' | Sort-Object LastWriteTime -Descending|Select-Object -First 1
    if(!$file){throw 'Missing development capture'}
    Copy-Item -LiteralPath $file.FullName -Destination "$lab/player-performance.json"
    Select-String -LiteralPath "$lab/player.log" -Pattern '\[Atlas|Exception:'|ForEach-Object Line
}
