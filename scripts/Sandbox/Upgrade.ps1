# Loaded only in a new Windows Sandbox by Guest.ps1. All data below is synthetic.
if ($PSScriptRoot -ne 'C:\AtlasInput' -or !(Test-Path 'C:\AtlasLab') -or
    ![Security.Principal.WindowsIdentity]::GetCurrent().IsSystem -or
    [Net.NetworkInformation.NetworkInterface]::GetIsNetworkAvailable()) {throw 'Expected the offline guest.'}

# Use the Windows SQLite component against the lab catalog while both apps are closed.
# Never create the database here. Separate the in-guest seed from the read-only checks.
Add-Type -TypeDefinition @'
using System;
using System.IO;
using System.Runtime.InteropServices;
public static class AtlasUpgradeProbe {
    const string Native = "winsqlite3.dll";
    [DllImport(Native,CallingConvention=CallingConvention.Cdecl)]
    static extern int sqlite3_open_v2(byte[] file, out IntPtr db, int flags, IntPtr vfs);
    [DllImport(Native,CallingConvention=CallingConvention.Cdecl)]
    static extern int sqlite3_close(IntPtr db);
    [DllImport(Native,CallingConvention=CallingConvention.Cdecl)]
    static extern int sqlite3_exec(IntPtr db, byte[] sql, IntPtr callback, IntPtr state, IntPtr error);
    [DllImport(Native,CallingConvention=CallingConvention.Cdecl)]
    static extern int sqlite3_prepare_v2(IntPtr db, byte[] sql, int bytes, out IntPtr stmt, IntPtr tail);
    [DllImport(Native,CallingConvention=CallingConvention.Cdecl)]
    static extern int sqlite3_step(IntPtr stmt);
    [DllImport(Native,CallingConvention=CallingConvention.Cdecl)]
    static extern IntPtr sqlite3_column_text16(IntPtr stmt, int i);
    [DllImport(Native,CallingConvention=CallingConvention.Cdecl)]
    static extern int sqlite3_finalize(IntPtr stmt);
    static byte[] Bytes(string text) {return System.Text.Encoding.UTF8.GetBytes(text + "\0");}
    public static string Check(string path, string sql, bool write) {
        if(!File.Exists(path))throw new IOException("Missing database.");
        IntPtr db=IntPtr.Zero;
        try {
            if(sqlite3_open_v2(Bytes(path),out db,write?2:1,IntPtr.Zero)!=0)throw new IOException("Cannot open catalog.");
            if(write) {
                if(sqlite3_exec(db,Bytes(sql),IntPtr.Zero,IntPtr.Zero,IntPtr.Zero)!=0)throw new IOException("Cannot seed demo data.");
                return "seeded";
            }
            IntPtr stmt=IntPtr.Zero;
            try {
                if(sqlite3_prepare_v2(db,Bytes(sql),-1,out stmt,IntPtr.Zero)!=0 || sqlite3_step(stmt)!=100)
                    throw new IOException("No matching catalog record.");
                string result=Marshal.PtrToStringUni(sqlite3_column_text16(stmt,0));
                if(sqlite3_step(stmt)!=101)throw new IOException("Unexpected catalog rows.");
                return result;
            } finally {if(stmt!=IntPtr.Zero)sqlite3_finalize(stmt);}
        } finally {if(db!=IntPtr.Zero)sqlite3_close(db);}
    }
}
'@

function Initialize-AtlasPrevious([string]$Installed,[string]$HomePath) {
    $previous='C:\AtlasLab\Previous.msi'
    [IO.File]::Copy('C:\AtlasInput\Previous.msi',$previous,$false)
    $evidence.previousSha256=(Get-FileHash -LiteralPath $previous).Hash
    $from12=$evidence.previousSha256 -eq '1FF4A8C112845F45B566F8E06125F4E2F09C5D02C267BD679250B2DDFB821204'
    if(!$from12 -and $evidence.previousSha256 -ne '4ED669AA94E1B6399C2D92B63A4D5712B7F6BFD77B97A1EBF4DF7903DAD5F26D'){
        throw 'Unexpected previous MSI.'
    }
    if(Test-Path $HomePath){throw 'Refusing an existing lab catalog.'}
    Write-AtlasPhase 'previous-install'
    $null=Invoke-AtlasCheck $msiexec '/i C:\AtlasLab\Previous.msi /qn /norestart /l*v C:\AtlasLab\previous.log' 'C:\AtlasLab' 330
    $exe=Join-Path $Installed 'Atlas.Desktop.exe'
    $evidence.previous=[ordered]@{version=(Get-Item -LiteralPath $exe).VersionInfo.FileVersion}
    $expected=if($from12){'1.2.0.0'}else{'1.1.0.0'}
    if ($evidence.previous.version -ne $expected -or (Test-Path (Join-Path $Installed 'Atlas.Engineering.dll')) -ne $from12) {
        throw "Expected $expected binaries before upgrade."
    }
    Test-AtlasGuestWindow $Installed $HomePath 'previous'
    Write-AtlasPhase 'previous-seed'
    Copy-Item -LiteralPath (Join-Path $Installed 'Extras\Signal Harbor') -Destination 'C:\AtlasLab\Harbor' -Recurse
    $seed=@'
BEGIN IMMEDIATE;
INSERT INTO projects(id,root,normalized,version,pipeline,git,modified,assets,settings,manifest,favorite,tags)
VALUES(42,'C:\AtlasLab\Harbor','C:\ATLASLAB\HARBOR','6000.3.8f1','Built-in',0,638730144000000000,1,1,1,1,'upgrade, harbor');
INSERT OR REPLACE INTO settings(key,json) VALUES('preferences','{"Language":"es","Light":true,"ActiveProject":42,"LargeFileMiB":73,"GitLimitMiB":101}');
COMMIT;
'@
    $db=Join-Path $HomePath 'atlas.sqlite3'
    $null=[AtlasUpgradeProbe]::Check($db,$seed,$true)
    if($from12) {
        $eng=Join-Path $HomePath 'engineering.sqlite3'
        if([AtlasUpgradeProbe]::Check($eng,'PRAGMA user_version;',$false) -ne '2'){throw 'Missing previous schema.'}
        $null=[AtlasUpgradeProbe]::Check($eng,"INSERT INTO preferences VALUES(42,'guest-migration','42');",$true)
    }
    Test-AtlasPreviousData $HomePath
    $evidence.previous.seeded=$true
}

function Test-AtlasPreviousData([string]$HomePath) {
    $db=Join-Path $HomePath 'atlas.sqlite3'
    $probe=@'
SELECT s.json FROM settings s, projects p WHERE s.key='preferences'
AND p.id=42 AND p.favorite=1 AND p.tags='upgrade, harbor' AND p.root='C:\AtlasLab\Harbor';
'@
    if($evidence.previous.version -eq '1.2.0.0'){
        $eng=Join-Path $HomePath 'engineering.sqlite3'
        if([AtlasUpgradeProbe]::Check($eng,"SELECT value FROM preferences WHERE project=42 AND key='guest-migration';",$false) -ne '42'){
            throw 'Upgrade did not preserve previous analysis preferences.'
        }
    }
    $prefs=[AtlasUpgradeProbe]::Check($db,$probe,$false) | ConvertFrom-Json
    if($prefs.Language -ne 'es' -or !$prefs.Light -or $prefs.ActiveProject -ne 42 -or
        $prefs.LargeFileMiB -ne 73 -or $prefs.GitLimitMiB -ne 101 -or
        [AtlasUpgradeProbe]::Check($db,'PRAGMA quick_check;',$false) -ne 'ok') {
        throw 'The upgraded catalog did not preserve the project and user settings.'
    }
}

function Test-AtlasUpgrade([string]$Installed,[string]$HomePath) {
    Write-AtlasPhase 'upgrade-verify'
    Test-AtlasPreviousData $HomePath
    $app=Get-Item -LiteralPath (Join-Path $Installed 'Atlas.Desktop.exe')
    $engineering=Join-Path $HomePath 'engineering.sqlite3'
    if($app.VersionInfo.FileVersion -ne '1.3.0.0' -or
        [AtlasUpgradeProbe]::Check($engineering,'PRAGMA user_version;',$false) -ne '5' -or
        [AtlasUpgradeProbe]::Check($engineering,'PRAGMA quick_check;',$false) -ne 'ok'){
        throw 'Missing 1.3 engineering database.'
    }
    $service=New-Object -ComObject WindowsInstaller.Installer
    $prior=if($evidence.previous.version -eq '1.2.0.0'){'{02F2D3A8-5F31-4011-8A9D-DFB2B5AAB887}'}else{'{C9AC7FA9-02BA-4A11-9C02-DC6463BD4D58}'}
    $old=$service.GetType().InvokeMember('ProductState',[Reflection.BindingFlags]::GetProperty,$null,$service,@($prior))
    $current=$service.GetType().InvokeMember('ProductState',[Reflection.BindingFlags]::GetProperty,$null,$service,@('{AFBC0D1A-313A-4F61-B5AD-DA1D76B0CC61}'))
    if($old -ne -1 -or $current -ne 5){throw "Unexpected package registrations ($old,$current)."}
    $evidence.upgrade=[ordered]@{version=$app.VersionInfo.FileVersion; previousRemoved=$true; projectPreserved=$true
        favoriteAndTags=$true; spanishLight=$true; activeProject=42; largeFileMiB=73; gitLimitMiB=101
        catalogIntegrity=$true; engineeringSchema=5; engineeringIntegrity=$true}
}
