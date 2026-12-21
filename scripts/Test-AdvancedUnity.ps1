#requires -Version 7.0
param([Parameter(Mandatory)][ValidatePattern('^Atlas130[A-Za-z0-9_-]{1,36}$')][string]$Label,
    [ValidateSet('Play','Development','Production','Models','Expand')][string]$Action='Play',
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
Copy-Item -LiteralPath "$root/tools/UnityLab/AdvancedLab.cs" -Destination "$lab/Assets/Editor"
Copy-Item -LiteralPath "$root/tools/UnityLab/AdvancedPlayer.cs" -Destination "$lab/Assets"
Set-Content -LiteralPath "$lab/.atlas-lab-only" -Value 'Isolated advanced tools lab'
$log=Join-Path $parent "$Label.log"
$running=unity editors running --format json|ConvertFrom-Json
if($running.data.instances.projectPath -contains $lab -or (Test-Path -LiteralPath "$lab/Temp/UnityLockfile")){throw 'Lab already open'}
$cursor=unity command console status --project-path $lab --format json --timeout 3 | ConvertFrom-Json
if($cursor.success){throw 'Expected a new batch project'}
Write-Output ("Batch console starts in a private log ("+$cursor.errors.code+"): "+$log)
$editorArgs=@('-executeMethod',"AdvancedLab.$Action")
if($NoGraphics){$editorArgs=@('-nographics')+$editorArgs}
if($Action -eq 'Play'){
    # unity run injects -quit and would exit before the Play Mode transition.
    $pass='-logFile "'+$log+'" '+($editorArgs -join ' ')
    $open=unity open $lab --batchmode --editor-version 6000.3.8f1 --non-interactive --format json --args $pass | ConvertFrom-Json
    if(!$open.success -or !$open.data.launchedPid){throw ($open|ConvertTo-Json -Depth 5)}
    $editor=Get-Process -Id $open.data.launchedPid -ErrorAction SilentlyContinue
    if($editor -and !$editor.WaitForExit(420000)){throw 'Await the existing batch job.'}
    $result=0
} else {
    unity run $lab --editor-version 6000.3.8f1 --non-interactive --no-accelerator --log-file $log --no-tail --format json -- @editorArgs
    $result=$LASTEXITCODE
}
Select-String -LiteralPath $log -Pattern 'error CS|error while resolving|Exception:|\[Atlas|Aborting batchmode|Compilation failed|Failed to resolve|warning CS'| Select-Object -Last 15|ForEach-Object {$_.Line}
if($result){throw "Unity lab failed ($result)"}
if($Action -eq 'Play' -and !(Get-ChildItem -LiteralPath "$lab/Library/SyncollapseAtlas" -Filter 'performance-*.json')){throw 'Recording missing'}
if($Action -eq 'Development'){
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
