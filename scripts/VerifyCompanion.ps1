param([string]$Label='ShippingCompanion',[switch]$Linked,[string]$DeployedExtras,[string]$Tarball)
. "$PSScriptRoot/Environment.ps1"
if($Label -notmatch '^[A-Za-z0-9_-]+$'){throw 'Use a plain label'}
$lab = Join-Path $root "artifacts\UnityLab\$Label"
if(Test-Path -LiteralPath $lab){throw 'Select a fresh validation label'}
$log=Join-Path $root "artifacts\UnityLab\$Label.log"
$null = New-Item -ItemType Directory -Force -Path (Split-Path $lab -Parent)
function Resolve-AtlasExampleSource([string]$Expected) {
    $trusted=Join-Path $root $Expected
    if (!$DeployedExtras) {return $trusted}
    $candidate=(Resolve-Path -LiteralPath (Join-Path $DeployedExtras (Split-Path $trusted -Leaf))).Path
    $files=@(Get-ChildItem -LiteralPath $candidate -Force -Recurse)
    if ((Get-Item -LiteralPath $candidate).Attributes -band [IO.FileAttributes]::ReparsePoint -or
        ($files | Where-Object { $_.Attributes -band [IO.FileAttributes]::ReparsePoint })) {throw 'Invalid fixture link.'}
    $original=@(Get-ChildItem -LiteralPath $trusted -Recurse -File -Force)
    if (@($files | Where-Object { !$_.PSIsContainer }).Count -ne $original.Count) {throw 'Different fixture layout.'}
    $encoding=[Text.UTF8Encoding]::new($false,$true)
    foreach($item in $original) {
        $target=Join-Path $candidate ([IO.Path]::GetRelativePath($trusted,$item.FullName))
        if ((Get-FileHash -LiteralPath $target).Hash -eq (Get-FileHash -LiteralPath $item.FullName).Hash) {continue}
        # Git normalizes text on archive export. Binary resources must be exactly identical.
        if ($item.Extension -in '.png','.wav' -or
            [IO.File]::ReadAllText($target,$encoding).Replace([char]13+[string][char]10,[string][char]10) -cne
            [IO.File]::ReadAllText($item.FullName,$encoding).Replace([char]13+[string][char]10,[string][char]10)) {
            throw "Different sample or package source $target"
        }
    }
    return $candidate
}
$sample=Resolve-AtlasExampleSource 'samples\Signal Harbor'
$package=Resolve-AtlasExampleSource 'packages\com.syncollapse.atlas'
$companionVersion=(Get-Content -LiteralPath (Join-Path $package 'package.json') -Raw | ConvertFrom-Json).version
$expected=(Get-Content -LiteralPath (Join-Path $root 'packaging/release.json') -Raw | ConvertFrom-Json).label
if ($companionVersion -ne $expected) {throw 'Companion and application versions differ.'}
if ($Linked -and $Tarball) {throw 'Use only one external package source.'}
$external=$Linked -or [bool]$Tarball
$mode=if($Tarball){'local-tarball'}elseif($Linked){'local'}else{'embedded'}
$linkedPath=if ($Tarball){$lab+'.tgz'}else{$lab+'.package'}
if ($external -and (Test-Path -LiteralPath $linkedPath)){throw 'Choose a new lab package path.'}
Copy-Item -LiteralPath $sample -Destination $lab -Recurse
$versionPath=Join-Path $lab 'ProjectSettings\ProjectVersion.txt'
$originalVersion=([IO.File]::ReadAllText($versionPath)).Trim()
if ($external) {
    if ($Tarball) {
        [IO.File]::Copy((Resolve-Path -LiteralPath $Tarball).Path,$linkedPath,$false)
        $tarProof=& "$PSScriptRoot/New-Companion.ps1" -Package $package -Output $linkedPath -VerifyOnly
    } else {Copy-Item -LiteralPath $package -Destination $linkedPath -Recurse}
    $manifest=Join-Path $lab 'Packages\manifest.json'
    $description=Get-Content -LiteralPath $manifest -Raw | ConvertFrom-Json -AsHashtable
    $description.dependencies['com.syncollapse.atlas']='file:../../'+(Split-Path $linkedPath -Leaf)
    $description | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $manifest -Encoding utf8NoBOM
} else {
    Copy-Item -LiteralPath $package -Destination "$lab\Packages" -Recurse
}
if(Test-Path -LiteralPath "$lab\Temp\UnityLockfile"){throw 'Workspace is open'}
unity run $lab --editor-version 6000.3.8f1 --non-interactive --no-accelerator --log-file $log --no-tail --format json -- -nographics -executeMethod Syncollapse.Atlas.AtlasExport.ExportBatch
$exit=$LASTEXITCODE
Select-String -Path $log -Pattern 'error CS|error [A-Z]{2,5}[0-9]+|error while resolving|Exception:|\[Atlas\]|Aborting batchmode|Compilation failed|Failed to resolve' | Select-Object -Last 20 | ForEach-Object {$_.Line}
$export=Join-Path $lab 'Library\SyncollapseAtlas\export-v1.ndjson'
if($exit -ne 0 -or -not (Test-Path -LiteralPath $export)){throw "Unity companion validation failed, exit $exit"}
$rows=Get-Content -LiteralPath $export -Encoding utf8 | ForEach-Object { $_ | ConvertFrom-Json }
$head=$rows[0]
$footer=$rows[-1]
if($head.kind -ne 'header' -or $head.version -ne 1 -or $head.editor -ne '6000.3.8f1' -or ($head.packages -notcontains "com.syncollapse.atlas@$companionVersion") -or
    $footer.kind -ne 'complete' -or $footer.count -ne ($rows.Count-2) -or $footer.failed -ne 0){ throw 'Invalid companion snapshot' }
$station=$rows | Where-Object path -eq 'Assets/Harbor/Scenes/Tidal Station.unity'
$material=$rows | Where-Object path -eq 'Assets/Harbor/Station/Sounding grid.mat'
$assets=@($rows | Where-Object kind -eq 'asset')
$legacy=@($assets | Where-Object path -notmatch '^Assets/Harbor/(Markers/|Resources/|Reference/Retired route\.json$|Scripts/MarkerRun\.cs$|Scenes/Marker Run\.unity$)')
if($legacy.Count -ne 26 -or @($legacy | ForEach-Object {$_.dependencies}).Count -ne 40 -or
    $footer.count -ne 46 -or @($assets | ForEach-Object {$_.dependencies}).Count -ne 61 -or
    !$station -or !$material -or $station.dependencies -notcontains $material.path -or
    $material.dependencies -notcontains 'Assets/Harbor/Station/Tidal chart.png'){throw 'Station references differ from the verified sample.'}
$marker=$assets | Where-Object path -eq 'Assets/Harbor/Resources/Signal/Marker.prefab'
$paint=$assets | Where-Object path -eq 'Assets/Harbor/Markers/Cobalt.mat'
$crossing=$assets | Where-Object path -eq 'Assets/Harbor/Scenes/Marker Run.unity'
if(!$marker -or !$paint -or !$crossing -or $paint.dependencies -notcontains 'Assets/Harbor/Markers/Waterline.png' -or
    $crossing.dependencies -notcontains 'Assets/Harbor/Scripts/MarkerRun.cs'){throw 'Marker Run evidence missing.'}
foreach($name in 'Breakwater','Nearshore'){
    $path="Assets/Harbor/Markers/$name.obj"
    $buoy=$assets | Where-Object path -eq $path
    if(!$buoy -or $marker.dependencies -notcontains $path -or $buoy.dependencies -notcontains $paint.path){throw "Marker material missing for $name"}
}
$scene = $rows | Where-Object path -eq 'Assets/Harbor/Scenes/Signal Harbor.unity'
$prefab = $rows | Where-Object path -eq 'Assets/Harbor/Prefabs/North Light.prefab'
if(!$scene -or !$prefab -or $scene.dependencies -notcontains $prefab.path -or $prefab.dependencies -notcontains 'Assets/Harbor/Scripts/HarborBeacon.cs'){throw 'Sample links missing'}
if ([IO.File]::ReadAllText($versionPath).Trim().Replace([string][char]13,'') -cne $originalVersion.Replace([string][char]13,'')) {throw 'Unity version changed.'}
if ($external) {
    $resolved=(Get-Content -LiteralPath (Join-Path $lab 'Packages\packages-lock.json') -Raw | ConvertFrom-Json).dependencies.'com.syncollapse.atlas'
    if ($resolved.source -ne $mode) {throw 'UPM did not resolve the external local package.'}
}
[ordered]@{ companion=$companionVersion; fromDistribution=[bool]$DeployedExtras; packageMode=$mode; packageSha256=$tarProof.sha256; editor=$head.editor; pipeline=$head.pipeline; assets=$footer.count; failures=$footer.failed; packages=$head.packages.Count; edges=($rows | Where-Object kind -eq 'asset' | ForEach-Object {$_.dependencies}).Count; scene=$scene.detail; prefab=$prefab.detail } | ConvertTo-Json | Tee-Object -FilePath "$lab.validation.json"
