# Builds a per-user 64-bit Windows Installer database using Windows Installer and MakeCab.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Publish,
    [Parameter(Mandatory)][string]$Output
)
. "$PSScriptRoot/Environment.ps1"
if (!$IsWindows -or ![Environment]::Is64BitProcess) { throw 'Use x64 PowerShell 7 on Windows.' }
$release = Get-Content -LiteralPath (Join-Path $root 'packaging/release.json') -Raw | ConvertFrom-Json
$source = (Resolve-Path -LiteralPath $Publish).Path
$target = [IO.Path]::GetFullPath($Output)
if ([IO.Path]::GetExtension($target) -ne '.msi' -or (Test-Path -LiteralPath $target)) { throw 'Use a new .msi output file.' }
if (!(Test-Path -LiteralPath (Join-Path $source 'Atlas.Desktop.exe')) -or (Test-Path -LiteralPath (Join-Path $source 'portable.flag'))) { throw 'A clean published directory is required.' }
$null = [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($target))
$work = Join-Path $root ("artifacts\msi\" + [guid]::NewGuid().ToString('N'))
$null = [IO.Directory]::CreateDirectory($work)
$payload = Get-ChildItem -LiteralPath $source -Recurse -File -Force | Sort-Object -Property FullName
if ($payload.Count -ge 32000 -or ($payload | Measure-Object Length -Sum).Sum -gt 1.7GB) { throw 'Payload exceeds the single-cabinet profile.' }
$files = [Collections.Generic.List[object]]::new()
$dirIds = @{''='INSTALLDIR'}
$folders = [Collections.Generic.List[object]]::new()
$ddf = [Collections.Generic.List[string]]::new()
foreach ($line in @('.OPTION EXPLICIT','.Set CabinetNameTemplate=atlas.cab','.Set DiskDirectory1=.','.Set MaxDiskSize=0',
        '.Set Cabinet=ON','.Set Compress=ON','.Set CompressionType=MSZIP','.Set MaxCabinetSize=0','.Set MaxDiskFileCount=0',
        '.Set InfFileName=atlas.inf','.Set RptFileName=atlas.rpt')) { $ddf.Add($line) }

function Get-AtlasComponentId([string]$Key) {
    $value = [Text.Encoding]::UTF8.GetBytes($release.upgradeCode + '/' + $Key.ToLowerInvariant())
    $hash = [Security.Cryptography.SHA256]::HashData($value)
    $hash[7] = ($hash[7] -band 15) -bor 0x50
    $hash[8] = ($hash[8] -band 63) -bor 0x80
    return [guid]::new([byte[]]$hash[0..15]).ToString('B').ToUpperInvariant()
}

foreach ($node in (Get-ChildItem -LiteralPath $source -Recurse -Directory -Force | Sort-Object {[int]$_.FullName.Length}, FullName)) {
    if ($node.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Links cannot be installed.' }
    $name = [IO.Path]::GetRelativePath($source,$node.FullName)
    $parent = [IO.Path]::GetDirectoryName($name)
    $id = 'd'+($folders.Count+1).ToString('D6')
    $dirIds[$name]=$id
    $folders.Add([pscustomobject]@{ Id=$id; Parent=$dirIds[$parent]; Name=($id.ToUpper()+'|'+$node.Name) })
}
foreach ($file in $payload) {
    if ($file.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Links cannot be installed.' }
    $path = [IO.Path]::GetRelativePath($source,$file.FullName)
    $sequence = $files.Count + 1
    $id = 'f'+$sequence.ToString('D6')
    $componentId = Get-AtlasComponentId $path
    $component = 'c'+$componentId.Trim('{}').Replace('-','')
    $files.Add([pscustomobject]@{ Id=$id; Seq=$sequence; File=$file; Path=$path; Component=$component; ComponentId=$componentId;
             Folder=$dirIds[[IO.Path]::GetDirectoryName($path)] })
    if ($path -eq 'Atlas.Desktop.exe') { $mainComponent=$component; $appFile=$id }
    $relative = [IO.Path]::GetRelativePath($work,$file.FullName)
    if ($relative -match '[^\x20-\x7e]') { throw "Cabinet paths must be ASCII relative to the staging area. $relative" }
    $ddf.Add('"'+$relative+'" '+$id)
}
$ddf | Set-Content -LiteralPath (Join-Path $work 'atlas.ddf') -Encoding ascii
Push-Location $work
try {
    & "$env:SystemRoot\System32\makecab.exe" /V1 /F atlas.ddf | Set-Content -LiteralPath 'makecab-report.txt'
    if ($LASTEXITCODE -ne 0 -or !(Test-Path -LiteralPath 'atlas.cab')) { Get-Content -LiteralPath 'makecab-report.txt' -Tail 6; throw 'MakeCab failed.' }
} finally { Pop-Location }

function Invoke-AtlasComMethod {
    param([object]$Com,[string]$Member,[object[]]$Parameters=@())
    for($i=0;$i -lt $Parameters.Count;$i++){if($null -ne $Parameters[$i]){ $Parameters[$i]=$Parameters[$i].PSObject.BaseObject }}
    return $Com.GetType().InvokeMember($Member,[Reflection.BindingFlags]::InvokeMethod,$null,$Com,$Parameters)
}
function Set-AtlasComProperty {
    param([object]$Com,[string]$Member,[object[]]$Parameters)
    for($i=0;$i -lt $Parameters.Count;$i++){if($null -ne $Parameters[$i]){ $Parameters[$i]=$Parameters[$i].PSObject.BaseObject }}
    $null=$Com.GetType().InvokeMember($Member,[Reflection.BindingFlags]::SetProperty,$null,$Com,$Parameters)
}
function New-AtlasMsiTable([string]$Name,[string]$Schema,[string]$Primary) {
    $quoted=[char]96
    $definitions=[Collections.Generic.List[string]]::new()
    $names=[Collections.Generic.List[string]]::new()
    $types=[Collections.Generic.List[string]]::new()
    foreach($field in $Schema.Split(' ',[StringSplitOptions]::RemoveEmptyEntries)){
        $label,$code=$field.Split(':')
        $base=switch($code.ToLower()[0]){
            's' { "CHAR($($code.Substring(1)))" }
            'l' { "CHAR($($code.Substring(1)))" }
            'i' { if($code -match '2$'){'SHORT'}else{'LONG'} }
            'v' { 'OBJECT' }
            default { throw "Unknown MSI type $code" }
        }
        if ([char]::IsLower($code[0])) {$base+=' NOT NULL'}
        if ($code -like 'l*') {$base+=' LOCALIZABLE'}
        $column="$quoted$label$quoted"
        $names.Add($column)
        $types.Add($code.ToLower()[0])
        $definitions.Add("$column $base")
    }
    $keys = ($Primary.Split(',')|ForEach-Object {"$quoted$_$quoted"}) -join ','
    $create="CREATE TABLE $quoted$Name$quoted ("+($definitions -join ',')+" PRIMARY KEY $keys)"
    try {
        $view=Invoke-AtlasComMethod $database 'OpenView' @($create)
        Invoke-AtlasComMethod $view 'Execute'
        Invoke-AtlasComMethod $view 'Close'
        $sql="INSERT INTO $quoted$Name$quoted ("+($names -join ',')+') VALUES ('+( (@('?') * $names.Count) -join ',')+')'
        $table[$Name]=@{ View=(Invoke-AtlasComMethod $database 'OpenView' @($sql)); Types=$types }
    } catch { throw "$create - $($_.Exception.Message)" }
}
function Add-AtlasMsiRow([string]$Name,[object[]]$Values) {
    $meta=$table[$Name]
    if ($meta.Types.Count -ne $Values.Count) { throw "Invalid $Name row with $($Values.Count) values. $Values" }
    $record=Invoke-AtlasComMethod $engine 'CreateRecord' @([int]$Values.Count)
    try {
        for ($i=0;$i -lt $Values.Count;$i++) {
            if ($null -eq $Values[$i]) { continue }
            switch ($meta.Types[$i]) {
                'v' { Invoke-AtlasComMethod $record 'SetStream' @(($i+1),[string]$Values[$i]) }
                'i' { Set-AtlasComProperty $record 'IntegerData' @(($i+1),[int]$Values[$i]) }
                default { Set-AtlasComProperty $record 'StringData' @(($i+1),[string]$Values[$i]) }
            }
        }
        Invoke-AtlasComMethod $meta.View 'Execute' @($record)
    } catch { throw "MSI insert failed on $Name - $Values - $($_.Exception.Message)" }
    finally { [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($record) }
}
$engine=New-Object -ComObject WindowsInstaller.Installer
$stage=Join-Path $work 'Atlas.msi'
$database=Invoke-AtlasComMethod $engine 'OpenDatabase' @([string]$stage,[int]3)
$table=@{}
try {
    $summary=$database.GetType().InvokeMember('SummaryInformation',[Reflection.BindingFlags]::GetProperty,$null,$database,@(20))
    $properties=@{1=1252;2='Installation Database';3=$release.name;4=$release.company;5='Installer, MSI, Atlas';6='Unity project management and recovery'
                  7='x64;1033';9=[guid]::NewGuid().ToString('B').ToUpperInvariant();14=500;15=10;18='SYNCOLLAPSE Atlas release tools';19=2}
    foreach ($field in $properties.GetEnumerator()){ Set-AtlasComProperty $summary 'Property' @([int]$field.Key,$field.Value) }
    Invoke-AtlasComMethod $summary 'Persist'
    [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($summary)

    New-AtlasMsiTable Property 'Property:s72 Value:l0' Property
    New-AtlasMsiTable Directory 'Directory:s72 Directory_Parent:S72 DefaultDir:l255' Directory
    New-AtlasMsiTable Component 'Component:s72 ComponentId:S38 Directory_:s72 Attributes:i2 Condition:S255 KeyPath:S72' Component
    New-AtlasMsiTable Feature 'Feature:s38 Feature_Parent:S38 Title:L64 Description:L255 Display:I2 Level:i2 Directory_:S72 Attributes:i2' Feature
    New-AtlasMsiTable FeatureComponents 'Feature_:s38 Component_:s72' 'Feature_,Component_'
    New-AtlasMsiTable File 'File:s72 Component_:s72 FileName:l255 FileSize:i4 Version:S72 Language:S20 Attributes:I2 Sequence:i2' File
    New-AtlasMsiTable Media 'DiskId:i2 LastSequence:i4 DiskPrompt:L64 Cabinet:S255 VolumeLabel:S32 Source:S72' DiskId
    New-AtlasMsiTable Registry 'Registry:s72 Root:i2 Key:l255 Name:L255 Value:L0 Component_:s72' Registry
    New-AtlasMsiTable Icon 'Name:s72 Data:v0' Name
    New-AtlasMsiTable Shortcut 'Shortcut:s72 Directory_:s72 Name:l128 Component_:s72 Target:s72 Arguments:S255 Description:L255 Hotkey:I2 Icon_:S72 IconIndex:I2 ShowCmd:I2 WkDir:S72' Shortcut
    New-AtlasMsiTable LaunchCondition 'Condition:s255 Description:l255' Condition
    New-AtlasMsiTable Upgrade 'UpgradeCode:s38 VersionMin:S20 VersionMax:S20 Language:S255 Attributes:i4 Remove:S255 ActionProperty:s72' 'UpgradeCode,VersionMin,VersionMax,Language,Attributes'
    New-AtlasMsiTable InstallExecuteSequence 'Action:s72 Condition:S255 Sequence:I2' Action
    New-AtlasMsiTable InstallUISequence 'Action:s72 Condition:S255 Sequence:I2' Action
    $table['_Streams']=@{ View=(Invoke-AtlasComMethod $database 'OpenView' @('INSERT INTO _Streams (Name, Data) VALUES (?, ?)')); Types=@('s','v') }
    Add-AtlasMsiRow '_Streams' @('atlas.cab',(Join-Path $work 'atlas.cab'))
    Add-AtlasMsiRow Media @(1,$files.Count,$null,'#atlas.cab',$null,$null)
    $props=@{ ProductName=$release.name; Manufacturer=$release.company; ProductCode=$release.productCode;
             ProductLanguage='1033'; ProductVersion=$release.version; UpgradeCode=$release.upgradeCode;
             ARPPRODUCTICON='Atlas.ico'; ARPNOMODIFY='1'; ARPCOMMENTS='SYNCOLLAPSE Atlas for Windows x64, release candidate';
             DefaultUIFont='AtlasText'; INSTALLLEVEL='1'; SecureCustomProperties='EARLIERATLAS;LATERATLAS;INSTALLDIR' }
    foreach($p in $props.GetEnumerator()){ Add-AtlasMsiRow Property @($p.Key,$p.Value) }
    Add-AtlasMsiRow LaunchCondition @('Installed OR (VersionNT64 AND NOT ALLUSERS)','Use 64-bit Windows and install for the current user.')
    Add-AtlasMsiRow LaunchCondition @('Installed OR NOT LATERATLAS','A newer version of Atlas is installed.')
    Add-AtlasMsiRow Upgrade @($release.upgradeCode,'0.0.0',$release.version,$null,768,$null,'EARLIERATLAS')
    Add-AtlasMsiRow Upgrade @($release.upgradeCode,$release.version,$null,$null,2,$null,'LATERATLAS')
    Add-AtlasMsiRow Directory @('TARGETDIR',$null,'SourceDir')
    Add-AtlasMsiRow Directory @('LocalAppDataFolder','TARGETDIR','.')
    Add-AtlasMsiRow Directory @('ProgramMenuFolder','TARGETDIR','.')
    Add-AtlasMsiRow Directory @('AtlasPrograms','LocalAppDataFolder','Programs')
    Add-AtlasMsiRow Directory @('AtlasVendor','AtlasPrograms','SYNCOLLA|SYNCOLLAPSE')
    Add-AtlasMsiRow Directory @('INSTALLDIR','AtlasVendor','Atlas')
    foreach ($folder in $folders){Add-AtlasMsiRow Directory @($folder.Id,$folder.Parent,$folder.Name)}
    Add-AtlasMsiRow Feature @('Atlas',$null,$release.name,'Desktop, sample, editor companion and documentation',1,1,'INSTALLDIR',0)
    foreach($f in $files) {
        $reg='r'+$f.Component.Substring(1)
        Add-AtlasMsiRow Component @($f.Component,$f.ComponentId,$f.Folder,260,$null,$reg)
        Add-AtlasMsiRow FeatureComponents @('Atlas',$f.Component)
        $version=$null
        if ($f.File.Extension -in '.exe','.dll'){
            $vi=[Diagnostics.FileVersionInfo]::GetVersionInfo($f.File.FullName)
            if ($vi.FileVersion) { $version="$($vi.FileMajorPart).$($vi.FileMinorPart).$($vi.FileBuildPart).$($vi.FilePrivatePart)" }
        }
        $longName=$f.Id.ToUpper()+'.BIN|'+$f.File.Name
        Add-AtlasMsiRow File @($f.Id,$f.Component,$longName,[int]$f.File.Length,$version,$null,512,$f.Seq)
        Add-AtlasMsiRow Registry @($reg,1,'Software\SYNCOLLAPSE\Atlas\Installer',$reg,'[ProductVersion]',$f.Component)
    }
    Add-AtlasMsiRow Icon @('Atlas.ico',(Join-Path $root 'src/Atlas.Desktop/Brand/Atlas.ico'))
    Add-AtlasMsiRow Shortcut @('AtlasMenu','ProgramMenuFolder','ATLAS|SYNCOLLAPSE Atlas',$mainComponent,"[#$appFile]",$null,
        'Inspect, analyze and protect Unity projects',$null,'Atlas.ico',0,1,'INSTALLDIR')
    $common=[ordered]@{FindRelatedProducts=25; LaunchConditions=100; ValidateProductID=700; CostInitialize=800; FileCost=900; CostFinalize=1000}
    $execute=[ordered]@{InstallValidate=1400; InstallInitialize=1500; RemoveExistingProducts=1501; ProcessComponents=1600;
        UnpublishFeatures=1800; RemoveShortcuts=3200; RemoveRegistryValues=3300; RemoveFiles=3500; RemoveFolders=3600;
        CreateFolders=3700; InstallFiles=4000; CreateShortcuts=4500; WriteRegistryValues=5000;
        RegisterUser=6000; RegisterProduct=6100; PublishFeatures=6300; PublishProduct=6400; InstallFinalize=6600}
    foreach ($action in $common.GetEnumerator()) {
        Add-AtlasMsiRow InstallExecuteSequence @($action.Key,$null,$action.Value)
        Add-AtlasMsiRow InstallUISequence @($action.Key,$null,$action.Value)
    }
    foreach ($action in $execute.GetEnumerator()) {Add-AtlasMsiRow InstallExecuteSequence @($action.Key,$null,$action.Value)}
    . "$PSScriptRoot/Installer-UI.ps1"
    foreach ($item in $table.Values) { Invoke-AtlasComMethod $item.View 'Close';[void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($item.View) }
    Invoke-AtlasComMethod $database 'Commit'
} finally {
    [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($database)
    [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($engine)
}
[IO.File]::Copy($stage,$target,$false)
Write-Output "Created $target ($($files.Count) installed files)."
