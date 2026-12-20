[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Publish,
    [string]$Installer,
    [string]$Portable,
    [string]$Label = ('QA-' + [guid]::NewGuid().ToString('N')),
    [switch]$Wizard,
    [switch]$DefaultLocation,
    [switch]$SkipLaunch
)
. "$PSScriptRoot/Environment.ps1"
. "$PSScriptRoot/IsolatedProcess.ps1"
if ($Label -notmatch '^[a-zA-Z0-9_-]+$') { throw 'Use a plain test name.' }
if (!$Installer -and !$Portable) { throw 'Select an installer or a portable archive.' }
if ($DefaultLocation -and (!$Wizard -or !$SkipLaunch -or !$Installer)) { throw 'Use -DefaultLocation with -Wizard -Installer and -SkipLaunch to avoid user data.' }
$lab = Join-Path $root "artifacts\DistributionQA\$Label"
if (Test-Path -LiteralPath $lab) { throw 'Choose a new validation label.' }
$null=[IO.Directory]::CreateDirectory($lab)
$source=(Resolve-Path -LiteralPath $Publish).Path
$release=Get-Content -LiteralPath (Join-Path $root 'packaging/release.json') -Raw | ConvertFrom-Json
$report=[ordered]@{ platform=[Environment]::OSVersion.VersionString; release=$release.label; startedUtc=[DateTime]::UtcNow }
$manifest=Get-ChildItem -LiteralPath $source -File -Recurse -Force | ForEach-Object {
    [pscustomobject]@{ Path=[IO.Path]::GetRelativePath($source,$_.FullName); Hash=(Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash }
}
function Confirm-AtlasFiles([string]$Application,[switch]$PortableMode,[switch]$AfterRepair) {
    if (!$AfterRepair) {
        $expected=$manifest.Count+[int]$PortableMode.IsPresent
        if (@(Get-ChildItem -LiteralPath $Application -Recurse -Force -File).Count -ne $expected) {throw 'Unexpected files in the deployed payload.'}
    }
    foreach($item in $manifest) {
        $path=Join-Path $Application $item.Path
        if (!(Test-Path -LiteralPath $path -PathType Leaf)) { throw "Missing file $($item.Path)" }
        if ((Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -ne $item.Hash) { throw "File changed $($item.Path)" }
    }
    Write-Host "Verified $($manifest.Count) file hashes in $Application"
}
function Test-AtlasExecutable([string]$Application) {
    # Use a fresh data root under this single-use test installation, leaving the actual user profile untouched.
    $exe=Join-Path $Application 'Atlas.Desktop.exe'
    $marker=Join-Path $Application 'portable.flag'
    if (!(Test-Path -LiteralPath $marker)) { [IO.File]::WriteAllText($marker,'Isolated distribution validation') }
    $database=Join-Path $Application 'Data\atlas.sqlite3'
    $measurements = foreach ($attempt in 1..2) {
        $time=[Diagnostics.Stopwatch]::StartNew()
        $process=[Diagnostics.Process]::Start((New-AtlasIsolatedProcess $exe))
        try {
            do {
                Start-Sleep -Milliseconds 150
                $process.Refresh()
                if ($process.HasExited) { throw "Atlas terminated early with exit code $($process.ExitCode)" }
            } until (($process.MainWindowHandle -ne 0 -and (Test-Path -LiteralPath $database)) -or $time.Elapsed.TotalSeconds -ge 30)
            if (!(Test-Path -LiteralPath $database) -or !$process.MainWindowHandle -or !$process.Responding -or $process.MainWindowTitle -ne $release.name){
                throw "No responding Atlas window. Handle $($process.MainWindowHandle), title $($process.MainWindowTitle)"
            }
            $startup=$time.ElapsedMilliseconds
            Start-Sleep -Milliseconds 1700
            $process.Refresh()
            # Verify actual loaded native dependencies, even when another .NET runtime is installed.
            $privateLibraries=@('coreclr.dll','hostpolicy.dll','e_sqlite3.dll','libHarfBuzzSharp.dll','libSkiaSharp.dll')
            $modules=$process.Modules
            foreach($library in $privateLibraries) {
                $loaded=@($modules | Where-Object { $_.ModuleName -eq $library })
                if ($loaded.Count -ne 1 -or $loaded[0].FileName -ne (Join-Path $Application $library)) {
                    throw "Expected exactly one private copy of $library in the running process."
                }
            }
            $process.Refresh()
            $cpuStart=$process.TotalProcessorTime.TotalMilliseconds
            $now=$time.ElapsedMilliseconds
            Start-Sleep -Milliseconds 2000
            $process.Refresh()
            $observation=[ordered]@{ run=$attempt; windowReadyMs=$startup; workingSet=$process.WorkingSet64;
                cpuMs=[math]::Round($process.TotalProcessorTime.TotalMilliseconds-$cpuStart,2); idleSampleMs=($time.ElapsedMilliseconds-$now);
                responding=$process.Responding; title=$process.MainWindowTitle; privateModules=$privateLibraries }
            if (!$process.CloseMainWindow() -or !$process.WaitForExit(12000) -or $process.ExitCode -ne 0) { throw 'Atlas did not exit normally.' }
            $observation
        } finally {
            if (!$process.HasExited -and [IO.Path]::GetFullPath($process.MainModule.FileName) -eq $exe) { $process.Kill(); $null=$process.WaitForExit(5000) }
            $process.Dispose()
        }
    }
    if (!(Test-Path -LiteralPath $database) -or (Test-Path -LiteralPath (Join-Path $Application 'Data\operations.log'))) { throw 'Startup persistence check failed.' }
    return $measurements
}
function Get-AtlasInstallState {
    return $engine.GetType().InvokeMember('ProductState',[Reflection.BindingFlags]::GetProperty,$null,$engine,@([string]$release.productCode))
}
function Invoke-AtlasPackage([string]$Action,[string]$Options) {
    $log=Join-Path $lab "$Action.log"
    if ($Wizard -and $Action -ne 'fallback') {
        $task=switch($Action) { 'cancel' {'Cancel'} 'install' {'Install'} 'repair' {'Repair'} 'uninstall' {'Remove'} default {throw 'Unexpected installer action'} }
        $report.wizard[$task]=[AtlasWizardProbe]::Exercise($msi,$application,$task,$log,$DefaultLocation.IsPresent)
        Write-Host "Windows Installer wizard completed $task."
        return
    }
    $commandLine="$Options /qn /norestart /l*v ""$log"""
    $job=Start-Process -FilePath "$env:WINDIR\System32\msiexec.exe" -ArgumentList $commandLine -WindowStyle Hidden -PassThru -Wait
    if ($job.ExitCode -ne 0) {
        Select-String -LiteralPath $log -Pattern 'Return value 3|error [0-9]{4}|Note: 1: 2[0-9]{3}' -Context 4,0 | Select-Object -Last 3 | ForEach-Object {$_.Context.PreContext; $_.Line} | Write-Host
        throw "$Action failed with Windows Installer code $($job.ExitCode). $log"
    }
    Write-Host "Windows Installer completed $Action."
}

if ($Installer) {
    $msi=(Resolve-Path -LiteralPath $Installer).Path
    $engine=New-Object -ComObject WindowsInstaller.Installer
    $shortcut=Join-Path ([Environment]::GetFolderPath('Programs')) 'SYNCOLLAPSE Atlas.lnk'
    # Install under a fresh, local user profile path on the same volume as the normal LocalAppDataFolder.
    $appRoot=Join-Path ([IO.Path]::GetTempPath()) ("SYNCOLLAPSE-Test-"+[Guid]::NewGuid().ToString('N'))
    if (Test-Path -LiteralPath $appRoot){ throw 'Expected unused destination' }
    $application=Join-Path $appRoot 'Installed Atlas'
    $defaultPath=Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'Programs\SYNCOLLAPSE\Atlas'
    if ($DefaultLocation) { $application=$defaultPath }
    [IO.File]::WriteAllText((Join-Path $lab 'destination.txt'),$application)
    if ((Get-AtlasInstallState) -ne -1 -or (Test-Path -LiteralPath $shortcut) -or (Test-Path -LiteralPath $defaultPath)) {
        throw 'An Atlas installation or Start shortcut already exists. Use a clean test account.'
    }
    $related=$engine.GetType().InvokeMember('RelatedProducts',[Reflection.BindingFlags]::GetProperty,$null,$engine,@([string]$release.upgradeCode))
    $relatedCount=$related.GetType().InvokeMember('Count',[Reflection.BindingFlags]::GetProperty,$null,$related,@())
    if ($relatedCount -ne 0) { throw 'A related product is installed. Refusing to upgrade it during testing.' }
    if ($Wizard) {
        if (!('AtlasWizardProbe' -as [type])) { Add-Type -Path (Join-Path $root 'tools\Distribution\WizardProbe.cs') }
        $report.wizard=[ordered]@{}
        Invoke-AtlasPackage cancel ''
        if((Get-AtlasInstallState) -ne -1 -or (Test-Path -LiteralPath $application) -or (Test-Path -LiteralPath $shortcut)){throw 'Setup cancel changed the installation.'}
    }
    $installed=$false
    try {
        Invoke-AtlasPackage install "/i ""$msi"" INSTALLDIR=""$application"""
        $installed=$true
        if ((Get-AtlasInstallState) -ne 5) { throw 'Product was not registered.' }
        Confirm-AtlasFiles $application
        if (!(Test-Path -LiteralPath $shortcut)) { throw 'Start shortcut missing.' }
        $shell=New-Object -ComObject WScript.Shell
        $link=$shell.CreateShortcut($shortcut)
        if ($link.TargetPath -ne (Join-Path $application 'Atlas.Desktop.exe')) { throw "Unexpected shortcut target $($link.TargetPath)" }
        $report.installer=[ordered]@{defaultLocation=$DefaultLocation.IsPresent; sha256=(Get-FileHash -LiteralPath $msi).Hash; productRegistered=$true; startShortcut=$true; filesVerified=$manifest.Count}
        if (!$SkipLaunch) {
            $report.installer.standalone=& "$PSScriptRoot/Test-Standalone.ps1" -Application $application
            $report.installer.runs=Test-AtlasExecutable $application
        }
        if (!$DefaultLocation) {
            # Stage one verified application file outside this fresh temporary installation.
            $missing=Join-Path $application 'Documentation\GUIA.md'
            if ((Get-FileHash -LiteralPath $missing).Hash -ne (Get-FileHash -LiteralPath (Join-Path $source 'Documentation\GUIA.md')).Hash) { throw 'Unexpected file before repair.' }
            Move-Item -LiteralPath $missing -Destination (Join-Path $appRoot 'withheld-guide.md')
            if (Test-Path -LiteralPath $missing) { throw 'Missing-file scenario was not set up.' }
        }
        Invoke-AtlasPackage repair "/fomus ""$msi"" INSTALLDIR=""$application"""
        Confirm-AtlasFiles $application -AfterRepair
        $report.installer.repair=$true
        if (!$DefaultLocation) { $report.installer.replacedMissingFile=$true }
    } finally {
        if ((Get-AtlasInstallState) -eq 5 -and ($installed -or (Test-Path -LiteralPath (Join-Path $application 'Atlas.Desktop.exe')))) {
            try { Invoke-AtlasPackage uninstall "/x $($release.productCode) INSTALLDIR=""$application""" }
            finally {
                if ($Wizard -and (Get-AtlasInstallState) -eq 5) { Invoke-AtlasPackage fallback "/x $($release.productCode) INSTALLDIR=""$application""" }
            }
        }
    }
    if ((Get-AtlasInstallState) -ne -1 -or (Test-Path -LiteralPath $shortcut) -or (Test-Path -LiteralPath (Join-Path $application 'Atlas.Desktop.exe'))) {
        throw 'Uninstall verification failed.'
    }
    if (!$SkipLaunch -and !(Test-Path -LiteralPath (Join-Path $application 'Data\atlas.sqlite3'))) { throw 'User data was removed.' }
    foreach($item in $manifest) {
        if (Test-Path -LiteralPath (Join-Path $application $item.Path)) { throw "Uninstall left $($item.Path) behind." }
    }
    if ($SkipLaunch -and (Test-Path -LiteralPath $application)) { throw 'Installed program folder remains.' }
    $report.installer.uninstall=$true
    $notices=@(Get-ChildItem -LiteralPath $lab -Filter '*.log' | Select-String -Pattern 'DEBUG: Error|Note: 1: 1926|Setting File Security failed|Return value 3' | Where-Object { $_.Path -notlike '*cancel.log' })
    # Windows Installer may try to remove its rollback directory more than once.
    # Keep this diagnostic in the report, only after confirming the directory is absent.
    $rollbackRoot=Join-Path $env:SystemDrive 'Config.Msi'
    $cleanupPattern='^DEBUG: Error 2911:\s+Could not remove the folder '+[regex]::Escape($rollbackRoot)+'\\\.$'
    $cleanupNotes=@($notices | Where-Object {$_.Line -match $cleanupPattern -and !(Test-Path -LiteralPath $rollbackRoot)})
    $report.installer.cleanupDiagnostics=$cleanupNotes.Count
    $alerts=@($notices | Where-Object {$_ -notin $cleanupNotes})
    if ($alerts.Count) { $alerts | Select-Object -First 4 | ForEach-Object Line; throw 'Review MSI errors even when the engine returned success.' }
    if (!$SkipLaunch) { $report.installer.catalogPreserved=$true }
}
if ($Portable) {
    $zip=(Resolve-Path -LiteralPath $Portable).Path
    $extracted=Join-Path $lab 'Portable'
    [IO.Compression.ZipFile]::ExtractToDirectory($zip,$extracted)
    $app=Get-ChildItem -LiteralPath $extracted -Recurse -File -Filter 'Atlas.Desktop.exe'
    if (@($app).Count -ne 1 -or !(Test-Path -LiteralPath (Join-Path $app.DirectoryName 'portable.flag'))) { throw 'Invalid portable archive.' }
    if ($app.DirectoryName -ne (Join-Path $extracted $release.name) -or @(Get-ChildItem -LiteralPath $extracted -Force).Count -ne 1) { throw 'Unexpected portable root.' }
    Confirm-AtlasFiles $app.DirectoryName -PortableMode
    $report.portable=[ordered]@{sha256=(Get-FileHash -LiteralPath $zip).Hash; filesVerified=$manifest.Count}
    if (!$SkipLaunch) {
        $report.portable.standalone=& "$PSScriptRoot/Test-Standalone.ps1" -Application $app.DirectoryName
        $report.portable.runs=Test-AtlasExecutable $app.DirectoryName
    }
}
$report.finishedUtc=[DateTime]::UtcNow
$report | ConvertTo-Json -Depth 6 | Tee-Object -FilePath (Join-Path $lab 'verification.json')
