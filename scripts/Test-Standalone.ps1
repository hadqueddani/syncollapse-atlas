#requires -Version 7.0
param([Parameter(Mandatory)][string]$Application)
$ErrorActionPreference='Stop'
. "$PSScriptRoot\IsolatedProcess.ps1"
$root=(Resolve-Path -LiteralPath $Application).Path
$tools=& "$PSScriptRoot\Check-Tools.ps1" -Application $root
$imports=& "$PSScriptRoot\Check-Imports.ps1" -Application $root
function Invoke-AtlasIsolated([string]$File,[string[]]$Options) {
    $start=New-AtlasIsolatedProcess (Join-Path $root $File)
    $start.RedirectStandardOutput=$start.RedirectStandardError=$true
    foreach ($option in $Options){ $start.ArgumentList.Add($option) }
    $proc=[Diagnostics.Process]::Start($start)
    try {
        $output=$proc.StandardOutput.ReadToEndAsync()
        $errors=$proc.StandardError.ReadToEndAsync()
        if (!$proc.WaitForExit(190000)) { $proc.Kill($true); throw "Timeout testing $File." }
        if ($proc.ExitCode) {throw "Failure $($proc.ExitCode) testing $File $($output.Result) $($errors.Result)"}
        return $output.Result.Trim()
    } finally { $proc.Dispose() }
}
$protocols=Invoke-AtlasIsolated 'MediaKit\ffmpeg.exe' @('-hide_banner','-protocols')
if (($protocols -replace '\s+',' ') -cne 'Supported file protocols: Input: file pipe Output: file pipe') {throw "Unexpected protocols. $protocols"}
$license=Invoke-AtlasIsolated 'MediaKit\ffmpeg.exe' @('-hide_banner','-L')
if ($license -notmatch 'GNU Lesser General Public') {throw 'Unexpected media engine license.'}
$proof=Invoke-AtlasIsolated 'Atlas.Desktop.exe' @('--verify-installation') | ConvertFrom-Json
if (!$proof.ok -or $proof.verified -ne 3 -or !$proof.git -or !$proof.engine -or !$proof.report) {throw 'Incomplete installation test.'}
if ($proof.engineering.captures -ne 9 -or $proof.engineering.outputDelta -ne -10644304 -or
    $proof.engineering.samples -ne 15 -or $proof.engineering.modeledGpuSaving -le 0 -or
    $proof.engineering.plannedFiles -ne 1 -or !$proof.engineering.html) {throw 'Incomplete project analysis verification.'}
$advanced=$proof.engineering.advanced
if($advanced.recordings -ne 4 -or $advanced.frames -ne 1725 -or $advanced.p95 -le 0 -or
    $advanced.links -le 0 -or !$advanced.observed -or $advanced.changes -le 0 -or !$advanced.light -or
    $advanced.disabledRules -ne 4 -or $advanced.reviewed -ne 1 -or $advanced.triangles -ne 36248 -or
    $advanced.reimported -le 0 -or $advanced.reimported -ge $advanced.triangles) {
    throw 'Incomplete advanced workflows in the self-contained installation.'
}
return [ordered]@{toolFiles=$tools; nativeImports=$imports; protocols=@('file','pipe'); systemPathOnly=$true; selfTest=$proof}
