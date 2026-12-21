# From a clean Git checkout. Without -VerifyAndDeliver, leave candidate packages under artifacts only.
[CmdletBinding()]
param(
    [string]$FFmpeg,
    [string]$CompanionLab,
    [switch]$VerifyAndDeliver
)
. "$PSScriptRoot/Environment.ps1"
if (!$IsWindows -or ![Environment]::Is64BitProcess) { throw 'Use x64 PowerShell 7 on Windows.' }
$release=Get-Content -LiteralPath (Join-Path $root 'packaging/release.json') -Raw | ConvertFrom-Json
if ($release.label -notmatch '^\d+\.\d+\.\d+(-[a-z0-9.]+)?$' -or $release.name -ne 'SYNCOLLAPSE Atlas') {throw 'Review release metadata.'}
$delivery=Join-Path $root ('Distribution\'+$release.label)
if ($VerifyAndDeliver -and (Test-Path -LiteralPath $delivery)) {throw 'The delivery already exists. Use a new version.'}
$gitRoot=git -C $root rev-parse --show-toplevel
if ($LASTEXITCODE -or [IO.Path]::GetFullPath($gitRoot) -ne $root) { throw 'Use the Atlas Git checkout, outside other repositories.' }
$dirty=git -C $root status --porcelain
if ($LASTEXITCODE -or $dirty) { throw 'Commit the intended source before exporting a release.' }
$revision=git -C $root rev-parse HEAD
if ($LASTEXITCODE -or $revision -notmatch '^[0-9a-f]{40,64}$') {throw 'Cannot identify the source commit.'}
$id=[Guid]::NewGuid().ToString('N').Substring(0,12)
$run=Join-Path $root "artifacts\Releases\$id"
if (Test-Path -LiteralPath $run) {throw 'Staging path in use.'}
$null=[IO.Directory]::CreateDirectory($run)
$source=Join-Path $run 'source'
$publish=Join-Path $run 'publish'
$staged=Join-Path $run 'packages'
$null=[IO.Directory]::CreateDirectory($staged)
$base='SYNCOLLAPSE-Atlas-'+$release.label+'-win-x64'
$msi=Join-Path $staged ($base+'.msi')
$portable=Join-Path $staged ($base+'-portable.zip')
$companion=Join-Path $staged ('SYNCOLLAPSE-Atlas-Companion-'+$release.label+'.tgz')
$sourceZip=Join-Path $run 'source.zip'
$proof=[ordered]@{source=$revision; label=$release.label; startedUtc=[DateTime]::UtcNow; platform=[Environment]::OSVersion.VersionString}
Write-Host "Exporting $revision into $run"
git -C $root -c core.autocrlf=false archive --format=zip --output=$sourceZip $revision
if ($LASTEXITCODE) { throw 'Git archive failed.' }
[IO.Compression.ZipFile]::ExtractToDirectory($sourceZip,$source)
$tools=Join-Path $source 'scripts'
$proof.sourceZipSha256=(Get-FileHash -LiteralPath $sourceZip).Hash
$props=([xml](Get-Content -LiteralPath (Join-Path $source 'Directory.Build.props') -Raw)).Project.PropertyGroup
if ($props.Version -ne $release.label -or $props.Product -ne $release.name) {throw 'Source version does not match the release.'}
$proof.tools=& "$tools\Check-Tools.ps1" -Application (Join-Path $source 'vendor')
if (!$FFmpeg) { $FFmpeg=Join-Path $source 'vendor\MediaKit\ffmpeg.exe' }
$FFmpeg=(Resolve-Path -LiteralPath $FFmpeg).Path
if ($CompanionLab) {
    $CompanionLab=(Resolve-Path -LiteralPath $CompanionLab).Path
    $fixture=Join-Path $CompanionLab 'Library\SyncollapseAtlas\export-v1.ndjson'
    if (!(Test-Path -LiteralPath $fixture)) { throw 'Companion fixture missing.' }
    $info=Get-Content -LiteralPath $fixture -First 1 | ConvertFrom-Json
    if ($info.packages -notcontains ('com.syncollapse.atlas@'+$release.label) -or
        !(Test-Path -LiteralPath (Join-Path $CompanionLab 'Assets\Harbor\Scenes\Marker Run.unity'))) {
        throw 'Regenerate the companion lab for this version with VerifyCompanion.ps1.'
    }
}
$previous=@{}
foreach ($name in @('ATLAS_TEST_FFMPEG','ATLAS_COMPANION_LAB','ATLAS_CAPTURE','ATLAS_SCALE','ATLAS_REPORT','ATLAS_BACKUP_SCALE','ATLAS_BACKUP_REPORT','ATLAS_NATIVE_SCALE','ATLAS_NATIVE_REPORT','ATLAS_OPTIMIZER_COUNT','ATLAS_MEASUREMENTS','ATLAS_MONITOR_REPORT','ATLAS_NATIVE_CHILD','ATLAS_TEST_CHILD_ROOT','ATLAS_ENGINEERING_SCALE','ATLAS_ENGINEERING_REPORT','ATLAS_BUILD_WITNESS','ATLAS_ADVANCED_SET','ATLAS_DPI_MATRIX')) {
    $previous[$name]=[Environment]::GetEnvironmentVariable($name)
    Set-AtlasProcessVariable $name $null
}
Push-Location $source
try {
    if ($FFmpeg) {$env:ATLAS_TEST_FFMPEG=$FFmpeg}
    if ($CompanionLab) {$env:ATLAS_COMPANION_LAB=$CompanionLab}
    $env:ATLAS_CAPTURE=Join-Path $run 'captures'
    $null=[IO.Directory]::CreateDirectory($env:ATLAS_CAPTURE)
    $proof.sdk=dotnet --version
    & "$tools\New-Guide.ps1" -Check
    Invoke-AtlasDotnet restore Atlas.slnx --locked-mode -v quiet
    Invoke-AtlasDotnet build Atlas.slnx -c Release --no-restore '-m:3' -v quiet
    $results=Join-Path $run 'TestResults'
    Invoke-AtlasDotnet test tests/Atlas.Tests --no-restore --no-build -c Release --verbosity minimal '--logger' 'trx;LogFileName=atlas.trx' --results-directory $results
    $counters=([xml](Get-Content -LiteralPath (Join-Path $results 'atlas.trx') -Raw)).TestRun.ResultSummary.Counters
    $proof.tests=[ordered]@{total=[int]$counters.total; passed=[int]$counters.passed; failed=[int]$counters.failed; skipped=([int]$counters.total-[int]$counters.executed); unity=[bool]$CompanionLab; ffmpeg=[bool]$FFmpeg}
    if (!$proof.tests.passed -or $proof.tests.failed) { throw 'Incomplete test evidence.' }
    if ($CompanionLab -and ($proof.tests.skipped -or $proof.tests.passed -ne $proof.tests.total)) {
        throw 'The fully provisioned release requires every integration check to run and pass.'
    }
    $audit=(Invoke-AtlasDotnet package list --project src/Atlas.Desktop --vulnerable --include-transitive --format json --no-restore | Out-String) | ConvertFrom-Json
    if ($audit.problems -or $audit.projects.Count -ne 1 -or $audit.projects[0].frameworks -or !$audit.sources) {
        throw 'Review the package audit before proceeding.'
    }
    $proof.nuget=[ordered]@{sources=$audit.sources; vulnerablePackagesReported=0; includesTransitive=$true}
    Invoke-AtlasDotnet publish src/Atlas.Desktop --no-restore -r win-x64 --self-contained true -c Release -o $publish '-p:DebugSymbols=false' '-p:DebugType=None' -v quiet
    & "$tools\Check-Runtime.ps1" -Publish $publish
    $proof.standalone=& "$tools\Test-Standalone.ps1" -Application $publish
    $proof.runtimePackages=@(Get-Content -LiteralPath (Join-Path $publish 'licenses\runtime-packages.json') -Raw | ConvertFrom-Json | ForEach-Object { $_.name }).Count
    & "$tools\New-Installer.ps1" -Publish $publish -Output $msi
    & "$tools\New-Portable.ps1" -Publish $publish -Output $portable
    $proof.companion=& "$tools\New-Companion.ps1" -Package (Join-Path $publish 'Extras\com.syncollapse.atlas') -Output $companion
    $proof.privacy=& "$tools\Check-Privacy.ps1" -Publish $publish -PrivateRoot @($root,$source) -Containers @($msi,$portable,$companion)
    Write-Host "Checked $($proof.privacy.files) published files and $($proof.privacy.containers) containers for private build paths."
} finally {
    Pop-Location
    foreach ($name in $previous.Keys) { Set-AtlasProcessVariable $name $previous[$name] }
}
$hashes=@($msi,$portable,$companion) | ForEach-Object {
    (Get-FileHash -LiteralPath $_ -Algorithm SHA256).Hash.ToLowerInvariant()+'  '+[IO.Path]::GetFileName($_)
}
$hashes | Set-Content -LiteralPath (Join-Path $staged 'SHA256SUMS.txt') -Encoding ascii
if ($VerifyAndDeliver) {
    # Both passes operate only on an absent, unregistered product. No pre-existing installations are touched.
    & "$PSScriptRoot\Test-Distribution.ps1" -Publish $publish -Installer $msi -Wizard -DefaultLocation -SkipLaunch -Label "Profile-$id"
    & "$PSScriptRoot\Test-Distribution.ps1" -Publish $publish -Installer $msi -Portable $portable -Wizard -Label "Both-$id"
    $proof.defaultLocation=Get-Content -LiteralPath (Join-Path $root "artifacts\DistributionQA\Profile-$id\verification.json") -Raw | ConvertFrom-Json
    $proof.isolatedLaunch=Get-Content -LiteralPath (Join-Path $root "artifacts\DistributionQA\Both-$id\verification.json") -Raw | ConvertFrom-Json
    foreach ($check in @($proof.defaultLocation.installer,$proof.isolatedLaunch.installer)) {
        if ($check.sha256 -ne (Get-FileHash -LiteralPath $msi).Hash -or !$check.uninstall -or !$check.repair) { throw 'Installer evidence mismatch.' }
    }
    if ($proof.isolatedLaunch.portable.sha256 -ne (Get-FileHash -LiteralPath $portable).Hash) {throw 'Portable evidence mismatch.'}
    if (Test-Path -LiteralPath $delivery) { throw 'Destination changed during verification.' }
    $null=[IO.Directory]::CreateDirectory($delivery)
    foreach ($file in Get-ChildItem -LiteralPath $staged -File) {
        $copy=Join-Path $delivery $file.Name
        [IO.File]::Copy($file.FullName,$copy,$false)
        if ((Get-FileHash -LiteralPath $copy).Hash -ne (Get-FileHash -LiteralPath $file.FullName).Hash) {throw 'Delivery copy changed.'}
    }
    $expanded=Join-Path $delivery 'Portable'
    [IO.Compression.ZipFile]::ExtractToDirectory($portable,$expanded)
    $ready=Join-Path $expanded $release.name
    if (!(Test-Path -LiteralPath (Join-Path $ready 'portable.flag')) -or (Test-Path -LiteralPath (Join-Path $ready 'Data'))) { throw 'Invalid ready-to-run location.' }
    foreach ($file in Get-ChildItem -LiteralPath $publish -Recurse -File -Force) {
        $copy=Join-Path $ready ([IO.Path]::GetRelativePath($publish,$file.FullName))
        if ((Get-FileHash -LiteralPath $copy).Hash -ne (Get-FileHash -LiteralPath $file.FullName).Hash) {throw 'Unpacked payload changed.'}
    }
    $proof.finishedUtc=[DateTime]::UtcNow
    $proof | ConvertTo-Json -Depth 12 | Set-Content -LiteralPath (Join-Path $root 'validation\distribution.json') -Encoding utf8NoBOM
    Write-Host "Verified distribution at $delivery"
}
$proof | ConvertTo-Json -Depth 12 | Set-Content -LiteralPath (Join-Path $run 'build.json') -Encoding utf8NoBOM
Write-Host "Build report at $run\build.json"
$hashes
