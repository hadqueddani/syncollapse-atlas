#requires -Version 7
# This lab accepts the packaged application and a new lab label, never a user's project.
param([Parameter(Mandatory)][string]$Application,[string]$Label=('Media-'+[guid]::NewGuid().ToString('N').Substring(0,10)))
. "$PSScriptRoot\Environment.ps1"
if($Label -notmatch '^[a-zA-Z0-9_-]+$'){throw 'Invalid test folder label.'}
$Application=(Resolve-Path -LiteralPath $Application).Path
$null=& "$PSScriptRoot\Check-Tools.ps1" -Application $Application
if(Test-Path (Join-Path $root "artifacts\UnityLab\$Label")){throw 'Choose a new test label.'}
$app=(Resolve-Path -LiteralPath $Application).Path
$lab=Join-Path $root "artifacts\UnityLab\$Label"
$runner=$lab+'.runner'
$proof=$lab+'.proof'
$source=Join-Path $root 'tools\UnityLab\MediaRoundTrip.cs'
$export=Join-Path $lab 'Library\SyncollapseAtlas\export-v1.ndjson'
$before=$lab+'.before.ndjson'
$editorLog=$lab+'.after.log'
$refVersion=(Get-Content -LiteralPath "$app\Atlas.Desktop.runtimeconfig.json" -Raw | ConvertFrom-Json).runtimeOptions.includedFrameworks[0].version
$dotnet=[IO.Path]::GetDirectoryName((Get-Command dotnet.exe -CommandType Application | Select-Object -First 1).Source)
$compiler=Join-Path $dotnet "sdk\$(dotnet --version)\Roslyn\bincore\csc.dll"
$refs=Join-Path $dotnet "packs\Microsoft.NETCore.App.Ref\$refVersion\ref\net10.0"
if(!(Test-Path $compiler) -or !(Test-Path $refs)){throw 'Use the SDK and reference pack for the distributed runtime.'}
if((Test-Path $runner) -or (Test-Path $proof) -or (Test-Path $before)){throw 'Use a new label.'}
$null=[IO.Directory]::CreateDirectory($runner)
Get-ChildItem -LiteralPath $app -File | Where-Object {$_.Extension -in @('.dll','.json')} | Copy-Item -Destination $runner
Get-ChildItem -LiteralPath (Join-Path $app 'MediaKit') -File | Where-Object {$_.Extension -in @('.dll','.exe')} | ForEach-Object {
    $null=[IO.Directory]::CreateDirectory((Join-Path $runner 'MediaKit'))
    Copy-Item -LiteralPath $_.FullName -Destination (Join-Path $runner 'MediaKit')
}
$references=@(Get-ChildItem -LiteralPath $refs -File -Filter '*.dll')+@(Get-ChildItem -LiteralPath $runner -File -Filter 'Atlas.*.dll')
$arguments=@($references | ForEach-Object { '-reference:'+$_.FullName })
$check=Join-Path $runner 'MediaRoundTrip.dll'
Invoke-AtlasDotnet $compiler -nologo '-target:exe' '-nullable:enable' -warnaserror+ -nostdlib+ "-out:$check" @arguments $source
& "$PSScriptRoot\VerifyCompanion.ps1" -DeployedExtras (Join-Path $app 'Extras') -Linked -Label $Label
if(!(Test-Path $export) -or (Test-Path "$lab\Temp\UnityLockfile")){throw 'Expected a completed batch export.'}
Copy-Item -LiteralPath $export -Destination $before
function Read-AtlasFixtureHashes {
    $hashes=[ordered]@{}
    foreach($f in Get-ChildItem -LiteralPath "$lab\Assets","$lab\ProjectSettings","$lab\Packages" -Recurse -Force -File) {
        if($f.Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'Refusing linked fixture content.'}
        $key=[IO.Path]::GetRelativePath($lab,$f.FullName).Replace('\','/')
        $hashes[$key]=(Get-FileHash -LiteralPath $f.FullName).Hash
    }
    return $hashes
}
$baseline=Read-AtlasFixtureHashes
$baseline | ConvertTo-Json | Set-Content -LiteralPath ($lab+'.files.json') -Encoding utf8NoBOM
$json=Invoke-AtlasDotnet exec --runtimeconfig "$runner\Atlas.Desktop.runtimeconfig.json" --depsfile "$runner\Atlas.Desktop.deps.json" $check
$media=$json | ConvertFrom-Json
$media | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath ($lab+'.media.json') -Encoding utf8NoBOM
if(Test-Path "$lab\Temp\UnityLockfile"){throw 'Project is still open.'}
$answer=unity run $lab --editor-version 6000.3.8f1 --timeout 360 --non-interactive --no-accelerator --log-file $editorLog --no-tail --format json -- -nographics -executeMethod Syncollapse.Atlas.AtlasExport.ExportBatch
$exit=$LASTEXITCODE
$answer | Set-Content -LiteralPath ($lab+'.after.cli.json') -Encoding utf8NoBOM
$answer | Write-Host
if($exit -or !(Select-String -LiteralPath $editorLog -SimpleMatch '[Atlas] Batch export complete' -Quiet)){throw 'Second editor export failed.'}
foreach($log in @(($lab+'.log'),$editorLog)){
    if(Select-String -LiteralPath $log -Quiet -Pattern 'error CS|error [A-Z]{2,5}[0-9]+|error while resolving|Exception:|Aborting batchmode|Compilation failed|Failed to resolve'){throw "Review $log"}
}
$after=Read-AtlasFixtureHashes
$asset='Assets/Harbor/Textures/Tide.png'
$changes=@($after.Keys | Where-Object {$after[$_] -ne $baseline[$_]})
if($changes.Count -ne 1 -or $changes[0] -ne $asset -or $after.Count -ne $baseline.Count -or
    $after[$asset] -ne $media.texture.outputSha256 -or $baseline[$asset] -ne $media.texture.sourceSha256){
    throw 'Unexpected changes to the demo project.'
}
$old=Get-Content -LiteralPath $before
$new=Get-Content -LiteralPath $export
$info=$new[0] | ConvertFrom-Json
$previous=$old[0] | ConvertFrom-Json
$finished=$new[-1] | ConvertFrom-Json
if($info.utc -le $previous.utc -or $info.editor -ne '6000.3.8f1' -or $info.root -ne $lab -or
    $info.importing -or $info.diagnostics.Count -or $finished.failed -or $finished.count -ne 46 -or
    (Compare-Object ($old | Select-Object -Skip 1) ($new | Select-Object -Skip 1))){
    throw 'Unity import changed the asset description or dependency graph, or failed to publish.'
}
$rows=$new | ForEach-Object {$_ | ConvertFrom-Json} | Where-Object kind -eq 'asset'
$links=@($rows | ForEach-Object {$_.dependencies})
$material=$rows | Where-Object path -eq 'Assets/Harbor/Materials/Sound.mat'
if($links.Count -ne 61 -or $material.dependencies -notcontains $asset -or
    !(Select-String -LiteralPath $editorLog -SimpleMatch ("Start importing "+$asset+" using Guid("+$media.texture.guid+")") -Quiet)){
    throw 'Texture import or material relationship missing.'
}
$report=[ordered]@{
    utc=[DateTime]::UtcNow
    editor=$info.editor; pipeline=$info.pipeline; packages=$info.packages.Count
    toolSha256=(Get-FileHash -LiteralPath "$runner\Atlas.Optimizer.dll").Hash
    assets=$finished.count; directEdges=$links.Count; failed=$finished.failed; identicalGraph=$true
    filesCompared=$after.Count; changes=$changes; material=$material.path; reimported=$true
    conversions=$media
}
$report | ConvertTo-Json -Depth 9 | Tee-Object -FilePath ($lab+'.roundtrip.json')
