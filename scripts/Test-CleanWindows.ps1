#requires -Version 7.0
# Test only trusted local builds. This uses an ephemeral guest and never installs the app on the host.
param([Parameter(Mandatory)][string]$Packages,[switch]$UpgradeFrom11)
. "$PSScriptRoot\Environment.ps1"
$cli=(Get-Command wsb.exe -CommandType Application -ErrorAction Stop).Source
$release=Get-Content -LiteralPath (Join-Path $root 'packaging\release.json') -Raw | ConvertFrom-Json
$stem="SYNCOLLAPSE-Atlas-$($release.label)-win-x64"
$id=[guid]::NewGuid().ToString()
$base=Join-Path $root "artifacts\Sandbox\$id"
if(Test-Path $base){throw 'Unexpected guest staging folder.'}
$inDir=[IO.Directory]::CreateDirectory((Join-Path $base 'in')).FullName
$outDir=[IO.Directory]::CreateDirectory((Join-Path $base 'out')).FullName
Write-Host "Clean Windows test at $base"
$packagesPath=(Resolve-Path -LiteralPath $Packages).Path
$checksums=Get-Content -LiteralPath (Join-Path $packagesPath 'SHA256SUMS.txt')
$names=@{'Atlas.msi'="$stem.msi";'Atlas.zip'="$stem-portable.zip"}
$digests=@{}
foreach($key in $names.Keys){
    $name=$names[$key]
    $copy=Join-Path $inDir $key
    [IO.File]::Copy((Join-Path $packagesPath $name),$copy,$false)
    $digests[$key]=(Get-FileHash -LiteralPath $copy).Hash
    if(($digests[$key]+'  '+$name) -notin $checksums){throw "Checksum mismatch for $name."}
}
[IO.File]::Copy((Join-Path $PSScriptRoot 'Sandbox\Guest.ps1'),(Join-Path $inDir 'Guest.ps1'),$false)
if($UpgradeFrom11) {
    if($release.label -ne '1.2.0-rc.1'){throw 'This upgrade exercise targets 1.2.0 RC 1.'}
    $oldRelease=Get-Content -LiteralPath (Join-Path $root 'validation\distribution-1.1.json') -Raw|ConvertFrom-Json
    $oldMsi=Join-Path $root 'Distribution\1.1.0-rc.1\SYNCOLLAPSE-Atlas-1.1.0-rc.1-win-x64.msi'
    $previous=Join-Path $inDir 'Previous.msi'
    [IO.File]::Copy($oldMsi,$previous,$false)
    $previousHash=(Get-FileHash -LiteralPath $previous).Hash
    if($previousHash -ne $oldRelease.defaultLocation.installer.sha256){throw 'Unexpected 1.1 MSI.'}
    [IO.File]::Copy((Join-Path $PSScriptRoot 'Sandbox\Upgrade.ps1'),(Join-Path $inDir 'Upgrade.ps1'),$false)
}
$config='<Configuration><vGPU>Disable</vGPU><Networking>Disable</Networking><AudioInput>Disable</AudioInput><VideoInput>Disable</VideoInput><PrinterRedirection>Disable</PrinterRedirection><ClipboardRedirection>Disable</ClipboardRedirection><MemoryInMB>3072</MemoryInMB></Configuration>'
function Invoke-AtlasSandbox([string[]]$Options,[int]$Seconds=100){
    $argsInfo=[Diagnostics.ProcessStartInfo]::new($cli)
    $argsInfo.UseShellExecute=$false
    $argsInfo.CreateNoWindow=$true
    $argsInfo.WindowStyle=[Diagnostics.ProcessWindowStyle]::Hidden
    $argsInfo.RedirectStandardOutput=$argsInfo.RedirectStandardError=$true
    foreach($arg in @($Options)+@('--raw')){$argsInfo.ArgumentList.Add($arg)}
    $proc=[Diagnostics.Process]::Start($argsInfo)
    try{
        $text=$proc.StandardOutput.ReadToEndAsync()
        $errorText=$proc.StandardError.ReadToEndAsync()
        if(!$proc.WaitForExit($Seconds*1000)){$proc.Kill();throw "Sandbox timeout during $($Options[0])."}
        if($proc.ExitCode){throw "Sandbox $($Options[0]) failed. $($text.Result) $($errorText.Result)"}
        if($text.Result.Trim()){return $text.Result | ConvertFrom-Json}
    } finally {$proc.Dispose()}
}
$existing=Invoke-AtlasSandbox @('list')
if($id -in $existing.WindowsSandboxEnvironments.Id){throw 'Refusing to reuse an existing sandbox.'}
try {
    $started=Invoke-AtlasSandbox @('start','--config',$config,'--id',$id) 160
    if($started.Id -ne $id){throw 'Sandbox did not confirm its identity.'}
    $null=Invoke-AtlasSandbox @('share','--id',$id,'--host-path',$inDir,'--sandbox-path','C:\AtlasInput')
    $null=Invoke-AtlasSandbox @('share','--id',$id,'--host-path',$outDir,'--sandbox-path','C:\AtlasProof','--allow-write')
    $guest='powershell.exe -NoLogo -NoProfile -NonInteractive -ExecutionPolicy Bypass -File C:\AtlasInput\Guest.ps1'
    $guestTimeout=if($UpgradeFrom11){1500}else{780}
    $result=Invoke-AtlasSandbox @('exec','--id',$id,'--run-as','System','--command',$guest) $guestTimeout
    $report=Join-Path $outDir 'guest.json'
    if(!(Test-Path $report)){throw "No guest report. Exit code $($result.ExitCode)."}
    $guestReport=Get-Content -LiteralPath $report -Raw | ConvertFrom-Json
    if($result.ExitCode -ne 0 -or $guestReport.phase -ne 'completed'){
        throw "Guest test stopped at $($guestReport.phase) line $($guestReport.line). $($guestReport.failure)"
    }
    foreach($key in $names.Keys) {if($guestReport.$key -ne $digests[$key]){throw 'The guest received different files.'}}
    if($guestReport.online -or $guestReport.externalTools.Count -or $guestReport.globalDotnet -or
        !$guestReport.removed -or !$guestReport.gitLocalCommitAndPush -or
        !$guestReport.portable.closed -or !$guestReport.installer.closed){throw 'Incomplete guest evidence.'}
    if($UpgradeFrom11 -and ($guestReport.previousSha256 -ne $previousHash -or !$guestReport.previous.closed -or
        !$guestReport.upgrade.previousRemoved -or !$guestReport.upgrade.catalogIntegrity -or
        !$guestReport.upgrade.engineeringIntegrity -or !$guestReport.upgrade.preservedAfterRemoval)) {
        throw 'Incomplete upgrade evidence.'
    }
    [ordered]@{label=$release.label; configuration=$config; result=$guestReport} |
        ConvertTo-Json -Depth 13 | Set-Content (Join-Path $base 'verified.json') -Encoding utf8NoBOM
    Write-Output (Join-Path $base 'verified.json')
} finally {
    $running=Invoke-AtlasSandbox @('list')
    if($id -in $running.WindowsSandboxEnvironments.Id){$null=Invoke-AtlasSandbox @('stop','--id',$id)}
}
