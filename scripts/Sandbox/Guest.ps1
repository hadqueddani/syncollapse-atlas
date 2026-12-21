# Windows PowerShell in an ephemeral, offline Windows Sandbox only.
$ErrorActionPreference='Stop'
if(![Security.Principal.WindowsIdentity]::GetCurrent().IsSystem -or
    $PSScriptRoot -ne 'C:\AtlasInput' -or !(Test-Path 'C:\AtlasProof' -PathType Container) -or
    (Test-Path 'C:\AtlasLab') -or [Net.NetworkInformation.NetworkInterface]::GetIsNetworkAvailable()) {
    throw 'Run this script only through Test-CleanWindows on a fresh, offline guest.'
}
$evidence=[ordered]@{startUtc=[DateTime]::UtcNow.ToString('o'); os=[Environment]::OSVersion.VersionString
    system=[Security.Principal.WindowsIdentity]::GetCurrent().IsSystem; online=$false}
function Write-AtlasPhase([string]$Name) {
    $evidence.phase=$Name
    [IO.File]::WriteAllText('C:\AtlasProof\guest.json',($evidence | ConvertTo-Json -Depth 9))
}
function Invoke-AtlasCheck([string]$Exe,[string]$Options,[string]$At='C:\AtlasLab',[int]$Seconds=210) {
    $start=[Diagnostics.ProcessStartInfo]::new($Exe,$Options)
    $start.WorkingDirectory=$At
    $start.WindowStyle=[Diagnostics.ProcessWindowStyle]::Hidden
    $start.UseShellExecute=$false
    $start.CreateNoWindow=$true
    $start.RedirectStandardOutput=$true
    $start.RedirectStandardError=$true
    $proc=[Diagnostics.Process]::Start($start)
    try {
        $text=$proc.StandardOutput.ReadToEndAsync()
        $errorText=$proc.StandardError.ReadToEndAsync()
        if(!$proc.WaitForExit($Seconds*1000)) { $proc.Kill(); throw "Guest timeout for $Exe." }
        if($proc.ExitCode) { throw "Guest failure $($proc.ExitCode) $Exe. $($text.Result) $($errorText.Result)" }
        return $text.Result.Trim()
    } finally {$proc.Dispose()}
}
function Test-AtlasCleanPackage([string]$Folder,[string]$CatalogPath,[string]$Name) {
    Write-AtlasPhase "$Name-convert"
    $exe=Join-Path $Folder 'Atlas.Desktop.exe'
    $proof=Invoke-AtlasCheck $exe '--verify-installation' $Folder | ConvertFrom-Json
    $evidence[$Name]=[ordered]@{diagnostic=$proof}
    if(!$proof.ok -or $proof.verified -ne 3 -or !$proof.git -or !$proof.report -or @($proof.activeHardware).Count -gt 0) {
        throw 'Unexpected software conversion result.'
    }
    if($proof.engineering.captures -ne 9 -or $proof.engineering.outputDelta -ne -10644304 -or
        $proof.engineering.samples -ne 15 -or $proof.engineering.modeledGpuSaving -le 0 -or
        $proof.engineering.plannedFiles -ne 1 -or !$proof.engineering.html){
        throw 'Engineering workflows unavailable in the guest.'
    }
    $advanced=$proof.engineering.advanced
    if($advanced.recordings -ne 4 -or $advanced.frames -ne 1725 -or $advanced.p95 -le 0 -or
        $advanced.links -le 0 -or !$advanced.observed -or $advanced.changes -le 0 -or !$advanced.light -or
        $advanced.disabledRules -ne 4 -or $advanced.reviewed -ne 1 -or $advanced.triangles -ne 36248 -or
        $advanced.reimported -le 0 -or $advanced.reimported -ge $advanced.triangles) {
        throw 'Incomplete advanced workflows in the self-contained installation.'
    }
    Test-AtlasGuestWindow $Folder $CatalogPath $Name
}
function Test-AtlasGuestWindow([string]$Folder,[string]$CatalogPath,[string]$Name) {
    $exe=Join-Path $Folder 'Atlas.Desktop.exe'
    Write-AtlasPhase "$Name-window"
    $start=[Diagnostics.ProcessStartInfo]::new($exe)
    $start.WorkingDirectory=$Folder
    $start.WindowStyle=[Diagnostics.ProcessWindowStyle]::Hidden
    $start.UseShellExecute=$false
    $proc=[Diagnostics.Process]::Start($start)
    try {
        $timer=[Diagnostics.Stopwatch]::StartNew()
        $db=Join-Path $CatalogPath 'atlas.sqlite3'
        do {
            Start-Sleep -Milliseconds 300
            $proc.Refresh()
            if($proc.HasExited){throw "Unexpected application exit $($proc.ExitCode)."}
            $handle=[AtlasGuestWindow]::Locate($proc)
        } until(($handle -ne [IntPtr]::Zero -and (Test-Path -LiteralPath $db)) -or $timer.Elapsed.TotalSeconds -gt 50)
        $evidence[$Name].responding=[AtlasGuestWindow]::Responsive($handle)
        if(!$evidence[$Name].responding -or !(Test-Path -LiteralPath $db)) {
            throw "Missing or unresponsive window $handle or database $(Test-Path -LiteralPath $db)."
        }
        $libs=@('coreclr.dll','hostpolicy.dll','libSkiaSharp.dll','libHarfBuzzSharp.dll','e_sqlite3.dll')
        foreach($lib in $libs){
            $inside=@($proc.Modules | Where-Object {$_.FileName -eq (Join-Path $Folder $lib)})
            if($inside.Count -ne 1){throw "Did not load local $lib."}
        }
        $evidence[$Name].window='SYNCOLLAPSE Atlas'
        $evidence[$Name].privateModules=$libs
        $evidence[$Name].database=$true
        if(![AtlasGuestWindow]::Close($proc,$handle) -or !$proc.WaitForExit(20000) -or $proc.ExitCode -ne 0){throw 'Unexpected desktop shutdown.'}
        $evidence[$Name].closed=$true
    } finally { $proc.Dispose() }
}
try {
    Write-AtlasPhase 'environment'
    $evidence.externalTools=@(Get-Command -Name dotnet.exe,ffmpeg.exe,ffprobe.exe,git.exe,unity.exe -CommandType Application -ErrorAction SilentlyContinue | ForEach-Object Name)
    $evidence.globalDotnet=Test-Path -LiteralPath (Join-Path $env:ProgramFiles 'dotnet\dotnet.exe')
    if($evidence.externalTools.Count -ne 0 -or $evidence.globalDotnet){throw 'Preinstalled developer tools on guest.'}
    $null=[IO.Directory]::CreateDirectory('C:\AtlasLab')
    # GetTempPath2 ignores TEMP/TMP for SYSTEM. Give this process tree its own
    # private temporary directory outside the intentionally protected Windows folder.
    $security=[Security.AccessControl.DirectorySecurity]::new()
    $security.SetSecurityDescriptorSddlForm('D:P(A;OICI;FA;;;SY)(A;OICI;FA;;;BA)')
    $env:SystemTemp=$env:Temp=$env:TMP=[IO.Directory]::CreateDirectory('C:\AtlasLab\Temporary',$security).FullName
    $evidence.privateSystemTemp=$true
    $env:Path="$env:SystemRoot\system32;$env:SystemRoot;$env:SystemRoot\System32\WindowsPowerShell\v1.0"
    Set-Location 'C:\AtlasLab'
    # In the guest's noninteractive service desktop, Process.MainWindowHandle
    # can miss hidden windows. Inspect only the threads of the process just started.
    Add-Type -TypeDefinition @"
using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
public static class AtlasGuestWindow {
    delegate bool WindowHandler(IntPtr hwnd,IntPtr state);
    [DllImport("user32.dll")] static extern bool EnumThreadWindows(int id,WindowHandler callback,IntPtr state);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr hwnd,StringBuilder text,int size);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd,out int pid);
    [DllImport("user32.dll")] static extern IntPtr SendMessageTimeoutW(IntPtr hwnd,uint message,IntPtr wp,IntPtr lp,uint flags,uint timeout,out IntPtr result);
    [DllImport("user32.dll")] static extern bool PostMessageW(IntPtr hwnd,uint message,IntPtr wp,IntPtr lp);
    public static IntPtr Locate(Process app) {
        IntPtr found=IntPtr.Zero;
        foreach(ProcessThread t in app.Threads) {
            EnumThreadWindows(t.Id, delegate(IntPtr win,IntPtr state) {
                int pid;
                GetWindowThreadProcessId(win,out pid);
                if(pid!=app.Id) return true;
                StringBuilder title=new StringBuilder(128);
                GetWindowText(win,title,title.Capacity);
                if(title.ToString()!="SYNCOLLAPSE Atlas")return true;
                found=win;
                return false;
            },IntPtr.Zero);
            if(found!=IntPtr.Zero) break;
        }
        return found;
    }
    public static bool Responsive(IntPtr win) {
        IntPtr result;
        return win!=IntPtr.Zero && SendMessageTimeoutW(win,0,IntPtr.Zero,IntPtr.Zero,2,5000,out result)!=IntPtr.Zero;
    }
    public static bool Close(Process app,IntPtr win) {
        int pid;
        GetWindowThreadProcessId(win,out pid);
        return pid==app.Id && PostMessageW(win,16,IntPtr.Zero,IntPtr.Zero);
    }
}
"@
    Write-AtlasPhase 'copy'
    foreach($leaf in @('Atlas.msi','Atlas.zip')){
        $file=Join-Path 'C:\AtlasLab' $leaf
        [IO.File]::Copy((Join-Path $PSScriptRoot $leaf),$file,$false)
        $evidence[$leaf]=(Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash
    }
    Write-AtlasPhase 'portable-extract'
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $zipRoot='C:\AtlasLab\Media '+[char]0x00f1
    [IO.Compression.ZipFile]::ExtractToDirectory('C:\AtlasLab\Atlas.zip',$zipRoot)
    $portable=Join-Path $zipRoot 'SYNCOLLAPSE Atlas'
    Test-AtlasCleanPackage $portable (Join-Path $portable 'Data') 'portable'
    Write-AtlasPhase 'git'
    $git=Join-Path $portable 'GitKit\bin\git.exe'
    $repo=[IO.Directory]::CreateDirectory('C:\AtlasLab\repo').FullName
    [IO.File]::WriteAllText('C:\AtlasLab\repo\clip.txt','sandbox')
    $null=Invoke-AtlasCheck $git 'init --quiet -b main' $repo
    $null=Invoke-AtlasCheck $git 'add -- clip.txt' $repo
    $null=Invoke-AtlasCheck $git '-c user.name=Atlas -c user.email=atlas@localhost commit -m isolated' $repo
    $null=Invoke-AtlasCheck $git 'init --bare --quiet -b main C:/AtlasLab/remote.git' $repo
    $null=Invoke-AtlasCheck $git 'push C:/AtlasLab/remote.git main' $repo
    $commit=Invoke-AtlasCheck $git 'rev-parse HEAD' $repo
    if((Invoke-AtlasCheck $git 'rev-parse refs/heads/main' 'C:\AtlasLab\remote.git') -ne $commit){throw 'Local remote differs.'}
    $evidence.gitLocalCommitAndPush=$true
    $msiexec=Join-Path $env:SystemRoot 'System32\msiexec.exe'
    $local=[Environment]::GetFolderPath('LocalApplicationData')
    $installed=Join-Path $local 'Programs\SYNCOLLAPSE\Atlas'
    if(Test-Path $installed){throw 'An unexpected installation exists in the sandbox.'}
    $catalog=Join-Path $local 'SYNCOLLAPSE\Atlas'
    $upgrade=Test-Path -LiteralPath 'C:\AtlasInput\Previous.msi'
    if($upgrade){
        . 'C:\AtlasInput\Upgrade.ps1'
        Initialize-AtlasPrevious $installed $catalog
    }
    Write-AtlasPhase 'msi-install'
    $null=Invoke-AtlasCheck $msiexec '/i C:\AtlasLab\Atlas.msi /qn /norestart /l*v C:\AtlasLab\install.log' 'C:\AtlasLab' 420
    Test-AtlasCleanPackage $installed $catalog 'installer'
    if($upgrade){Test-AtlasUpgrade $installed $catalog}
    Write-AtlasPhase 'msi-remove'
    $null=Invoke-AtlasCheck $msiexec '/x C:\AtlasLab\Atlas.msi /qn /norestart /l*v C:\AtlasLab\remove.log'
    if(Test-Path (Join-Path $installed 'Atlas.Desktop.exe')){throw 'Removal failed.'}
    if($upgrade){
        Test-AtlasPreviousData $catalog
        $evidence.upgrade.preservedAfterRemoval=$true
    }
    $evidence.removed=$true
    $evidence.finishedUtc=[DateTime]::UtcNow.ToString('o')
    Write-AtlasPhase 'completed'
} catch {
    $evidence.failure=$_.Exception.Message
    $evidence.line=$_.InvocationInfo.ScriptLineNumber
    Write-AtlasPhase $evidence.phase
    if(Test-Path 'C:\AtlasLab\install.log'){[IO.File]::Copy('C:\AtlasLab\install.log','C:\AtlasProof\install.log',$false)}
    exit 1
}
