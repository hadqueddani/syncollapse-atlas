param([string]$Label='ShippingCompanion')
. "$PSScriptRoot/Environment.ps1"
if($Label -notmatch '^[A-Za-z0-9_-]+$'){throw 'Use a plain label'}
$lab = Join-Path $root "artifacts\UnityLab\$Label"
if(Test-Path -LiteralPath $lab){throw 'Select a fresh validation label'}
$log=Join-Path $root "artifacts\UnityLab\$Label.log"
$null = New-Item -ItemType Directory -Force -Path (Split-Path $lab -Parent)
Copy-Item -LiteralPath (Join-Path $root 'samples\Signal Harbor') -Destination $lab -Recurse
Copy-Item -LiteralPath (Join-Path $root 'packages\com.syncollapse.atlas') -Destination "$lab\Packages" -Recurse
if(Test-Path -LiteralPath "$lab\Temp\UnityLockfile"){throw 'Workspace is open'}
unity run $lab --editor-version 6000.3.8f1 --non-interactive --no-accelerator --log-file $log --no-tail --format json -- -nographics -executeMethod Syncollapse.Atlas.AtlasExport.ExportBatch
$exit=$LASTEXITCODE
Select-String -Path $log -Pattern 'error CS|error [A-Z]{2,5}[0-9]+|error while resolving|Exception:|\[Atlas\]|Aborting batchmode|Compilation failed|Failed to resolve' | Select-Object -Last 20 | ForEach-Object {$_.Line}
$export=Join-Path $lab 'Library\SyncollapseAtlas\export-v1.ndjson'
if($exit -ne 0 -or -not (Test-Path -LiteralPath $export)){throw "Unity companion validation failed, exit $exit"}
$rows=Get-Content -LiteralPath $export -Encoding utf8 | ForEach-Object { $_ | ConvertFrom-Json }
$head=$rows[0]
$footer=$rows[-1]
if($head.kind -ne 'header' -or $head.version -ne 1 -or $head.editor -ne '6000.3.8f1' -or ($head.packages -notcontains 'com.syncollapse.atlas@1.0.0') -or
    $footer.kind -ne 'complete' -or $footer.count -ne ($rows.Count-2) -or $footer.failed -ne 0){ throw 'Invalid companion snapshot' }
$scene = $rows | Where-Object path -eq 'Assets/Harbor/Scenes/Signal Harbor.unity'
$prefab = $rows | Where-Object path -eq 'Assets/Harbor/Prefabs/North Light.prefab'
if(!$scene -or !$prefab -or $scene.dependencies -notcontains $prefab.path -or $prefab.dependencies -notcontains 'Assets/Harbor/Scripts/HarborBeacon.cs'){throw 'Sample links missing'}
[ordered]@{ editor=$head.editor; pipeline=$head.pipeline; assets=$footer.count; failures=$footer.failed; packages=$head.packages.Count; edges=($rows | Where-Object kind -eq 'asset' | ForEach-Object {$_.dependencies}).Count; scene=$scene.detail; prefab=$prefab.detail } | ConvertTo-Json | Tee-Object -FilePath "$lab.validation.json"
