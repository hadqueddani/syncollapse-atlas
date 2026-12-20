param([string]$Label='SignalHarbor')
. "$PSScriptRoot/Environment.ps1"
if($Label -notmatch '^[A-Za-z0-9_-]+$'){throw 'Use a plain label'}
$version = '6000.3.8f1'
$lab = Join-Path $root "artifacts\UnityLab\$Label"
if(Test-Path -LiteralPath $lab){throw 'Select a fresh validation label'}
$log=Join-Path $root "artifacts\UnityLab\$Label.log"
$null = New-Item -ItemType Directory -Path "$lab\Assets\Editor","$lab\Assets\Harbor\Scripts","$lab\ProjectSettings","$lab\Packages" -Force
Set-Content -LiteralPath "$lab\ProjectSettings\ProjectVersion.txt" -Value "m_EditorVersion: $version" -Encoding utf8NoBOM
Set-Content -LiteralPath "$lab\.atlas-lab" -Value 'Private validation workspace'
Copy-Item -LiteralPath (Join-Path $root 'packages\com.syncollapse.atlas') -Destination "$lab\Packages" -Recurse
Copy-Item -LiteralPath (Join-Path $root 'tools\UnityLab\HarborBeacon.cs') -Destination "$lab\Assets\Harbor\Scripts"
Copy-Item -LiteralPath (Join-Path $root 'tools\UnityLab\CreateHarbor.cs'),(Join-Path $root 'tools\UnityLab\RunValidation.cs'),(Join-Path $root 'tools\UnityLab\RefineHarbor.cs') -Destination "$lab\Assets\Editor"
$running = unity editors running --format json | ConvertFrom-Json
if(($running.data.instances.projectPath -contains $lab) -or (Test-Path -LiteralPath "$lab\Temp\UnityLockfile")){throw 'This workspace is open'}
$check = unity command console status --project-path $lab --format json --timeout 3 | ConvertFrom-Json
$check.data.cursor
$check.errors.code
$check.notifications
if($check.success){throw 'Unexpected live editor for this new workspace'}
unity run $lab --editor-version $version --non-interactive --no-accelerator --log-file $log --no-tail --format json -- -nographics -executeMethod Syncollapse.Validation.RunValidation.Run
$exit=$LASTEXITCODE
Select-String -Path $log -Pattern 'error CS|error [A-Z]{2,5}[0-9]+|error while resolving|Exception:|\[Atlas\]|Aborting batchmode|Compilation failed|Failed to resolve' | Select-Object -Last 20 | ForEach-Object {$_.Line}
if($exit -ne 0 -or -not (Test-Path -LiteralPath "$lab\Library\SyncollapseAtlas\export-v1.ndjson")){throw "Unity validation failed, exit $exit"}
