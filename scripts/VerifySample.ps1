param([string]$Label='HarborWithoutPackage')
. "$PSScriptRoot/Environment.ps1"
if($Label -notmatch '^[A-Za-z0-9_-]+$'){throw 'Use a plain label'}
$lab = Join-Path $root "artifacts\UnityLab\$Label"
if(Test-Path -LiteralPath $lab){throw 'Select a fresh validation label'}
$log=Join-Path $root "artifacts\UnityLab\$Label.log"
$null = New-Item -ItemType Directory -Force -Path (Split-Path $lab -Parent)
Copy-Item -LiteralPath (Join-Path $root 'samples\Signal Harbor') -Destination $lab -Recurse
New-Item -ItemType Directory -Path "$lab\Assets\Editor" | Out-Null
Set-Content -LiteralPath "$lab\.atlas-sample-validation" -Value 'Local validation'
Copy-Item -LiteralPath (Join-Path $root 'tools\UnityLab\VerifySample.cs') -Destination "$lab\Assets\Editor"
$method='Syncollapse.Validation.VerifySample.Run'
if(Test-Path -LiteralPath "$lab\Temp\UnityLockfile"){throw 'Workspace is open'}
unity run $lab --editor-version 6000.3.8f1 --non-interactive --no-accelerator --log-file $log --no-tail --format json -- -executeMethod $method
$exit=$LASTEXITCODE
Select-String -Path $log -Pattern 'error CS|error [A-Z]{2,5}[0-9]+|error while resolving|Exception:|\[Atlas\]|Aborting batchmode|Compilation failed|Failed to resolve' | Select-Object -Last 20 | ForEach-Object {$_.Line}
if($exit -ne 0 -or -not (Select-String -Path $log -Pattern 'Sample verified without companion. Tidal Station' -Quiet)){throw "Unity sample validation failed, exit $exit"}
