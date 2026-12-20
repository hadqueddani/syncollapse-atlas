# Loaded by New-Installer.ps1. MSI dialogs and built-in MSI actions only.
New-AtlasMsiTable TextStyle 'TextStyle:s72 FaceName:s32 Size:i2 Color:I4 StyleBits:I2' TextStyle
New-AtlasMsiTable Dialog 'Dialog:s72 HCentering:i2 VCentering:i2 Width:i2 Height:i2 Attributes:I4 Title:L128 Control_First:s50 Control_Default:S50 Control_Cancel:S50' Dialog
New-AtlasMsiTable Control 'Dialog_:s72 Control:s50 Type:s20 X:i2 Y:i2 Width:i2 Height:i2 Attributes:I4 Property:S50 Text:L0 Control_Next:S50 Help:L50' 'Dialog_,Control'
New-AtlasMsiTable ControlEvent 'Dialog_:s72 Control_:s50 Event:s50 Argument:l255 Condition:S255 Ordering:I2' 'Dialog_,Control_,Event,Argument,Condition'
New-AtlasMsiTable EventMapping 'Dialog_:s72 Control_:s50 Event:s50 Attribute:s50' 'Dialog_,Control_,Event'
New-AtlasMsiTable ActionText 'Action:s72 Description:L0 Template:L0' Action
New-AtlasMsiTable Binary 'Name:s72 Data:v0' Name
# MSI's Icon control uses the first frame. Isolate the 64 px artwork for this control.
$icon=[IO.File]::ReadAllBytes((Join-Path $root 'src/Atlas.Desktop/Brand/Atlas.ico'))
$offset=6
while ($offset -lt (6+16*[BitConverter]::ToUInt16($icon,4)) -and $icon[$offset] -ne 64){$offset+=16}
if ($offset -ge (6+16*[BitConverter]::ToUInt16($icon,4))) { throw 'Missing wizard icon.' }
$count=[BitConverter]::ToInt32($icon,$offset+8)
$start=[BitConverter]::ToInt32($icon,$offset+12)
$wizardIcon=Join-Path $work 'Brand.ico'
$iconWriter=[IO.BinaryWriter]::new([IO.File]::Open($wizardIcon,[IO.FileMode]::CreateNew))
try {
    $iconWriter.Write([byte[]]@(0,0,1,0,1,0))
    $iconWriter.Write($icon,$offset,12)
    $iconWriter.Write([int]22)
    $iconWriter.Write($icon,$start,$count)
} finally { $iconWriter.Dispose() }
Add-AtlasMsiRow Binary @('Brand',$wizardIcon)
Add-AtlasMsiRow TextStyle @('AtlasText','Segoe UI',9,3351064,0)
Add-AtlasMsiRow TextStyle @('AtlasTitle','Segoe UI',15,2102544,1)
Add-AtlasMsiRow TextStyle @('AtlasBlue','Segoe UI',9,11359259,1)

function Add-AtlasWindow([string]$Id,[string]$Heading,[string]$First,[string]$Back,[int]$Flags=3) {
    Add-AtlasMsiRow Dialog @($Id,50,50,375,221,$Flags,'SYNCOLLAPSE Atlas Setup',$First,$First,$Back)
    Add-AtlasMsiRow Control @($Id,'Icon','Icon',16,12,32,32,3,$null,'Brand',$null,$null)
    Add-AtlasMsiRow Control @($Id,'Title','Text',55,10,306,25,3,$null,('{&AtlasTitle}'+$Heading),$null,$null)
    Add-AtlasMsiRow Control @($Id,'Release','Text',56,35,295,15,3,$null,('{&AtlasBlue}SYNCOLLAPSE    /    '+($release.label -replace '-rc\.',' RC ')+'    /    Windows x64'),$null,$null)
    Add-AtlasMsiRow Control @($Id,'Top','Line',0,57,375,1,1,$null,$null,$null,$null)
    Add-AtlasMsiRow Control @($Id,'Bottom','Line',0,180,375,1,1,$null,$null,$null,$null)
}
function Add-AtlasControlButton([string]$Dialog,[string]$Name,[int]$X,[string]$Label,[string]$Next,[string]$Result) {
    Add-AtlasMsiRow Control @($Dialog,$Name,'PushButton',$X,191,74,19,3,$null,$Label,$Next,$null)
    Add-AtlasMsiRow ControlEvent @($Dialog,$Name,'EndDialog',$Result,'1',10)
}

Add-AtlasWindow Welcome 'Install Atlas' Install Cancel
Add-AtlasMsiRow Control @('Welcome','Overview','Text',20,71,337,36,3,$null,'Install Atlas, AssetOptimizer, FFmpeg, Git, offline guides and the Signal Harbor project for your Windows account. Open Atlas from Start.',$null,$null)
Add-AtlasMsiRow Control @('Welcome','Destination','Text',20,112,337,32,3,$null,'[INSTALLDIR]',$null,$null)
Add-AtlasMsiRow Control @('Welcome','Hint','Text',20,145,337,25,3,$null,'Setup leaves Unity installations and projects unchanged. Close any running copy of Atlas before continuing.',$null,$null)
Add-AtlasControlButton Welcome Install 204 '&Install' Cancel Return
Add-AtlasControlButton Welcome Cancel 283 'Cancel' Install Exit

Add-AtlasWindow Maintain 'Manage Atlas' Repair Cancel
Add-AtlasMsiRow Control @('Maintain','Details','Text',20,71,337,73,3,$null,'Repair the installed application or remove it from this account. Projects, backups and the local Atlas catalog remain on this computer. Close Atlas before continuing.',$null,$null)
Add-AtlasControlButton Maintain Repair 125 '&Repair' Remove Return
Add-AtlasControlButton Maintain Remove 204 '&Remove' Cancel Return
Add-AtlasControlButton Maintain Cancel 283 'Cancel' Repair Exit
Add-AtlasMsiRow ControlEvent @('Maintain','Repair','ReinstallMode','omus','1',1)
Add-AtlasMsiRow ControlEvent @('Maintain','Repair','Reinstall','ALL','1',2)
Add-AtlasMsiRow ControlEvent @('Maintain','Remove','Remove','ALL','1',1)

Add-AtlasWindow Progress 'Updating Atlas' Cancel Cancel 1
Add-AtlasMsiRow Control @('Progress','Step','Text',20,80,337,29,3,$null,'Preparing files...',$null,$null)
Add-AtlasMsiRow Control @('Progress','ProgressBar','ProgressBar',20,115,335,11,1,$null,'Progress',$null,$null)
Add-AtlasMsiRow EventMapping @('Progress','ProgressBar','SetProgress','Progress')
Add-AtlasMsiRow EventMapping @('Progress','Step','ActionText','Text')
Add-AtlasControlButton Progress Cancel 283 'Cancel' Cancel Exit
foreach($entry in @{'InstallFiles'='Installing application files';'CreateShortcuts'='Creating the Start shortcut';'RegisterProduct'='Registering Atlas';'RemoveFiles'='Removing application files';'RemoveShortcuts'='Removing the shortcut';
    'InstallInitialize'='Preparing setup';'InstallFinalize'='Finishing setup';'ProcessComponents'='Updating components';
    'WriteRegistryValues'='Saving installation details';'RemoveRegistryValues'='Removing installation details';
    'Rollback'='Undoing installation changes';'RollbackCleanup'='Cleaning up setup files';'GenerateScript'='Preparing changes';
    'PublishFeatures'='Registering components';'PublishProduct'='Publishing installation details';
    'UnpublishFeatures'='Unregistering components';'RemoveFolders'='Removing application folders'}.GetEnumerator()){
    Add-AtlasMsiRow ActionText @($entry.Key,$entry.Value,$null)
}

foreach($finish in @(
    @{Id='Finished';Sequence=-1;Title='Setup complete';Description='Atlas setup finished successfully. If you installed the application, find SYNCOLLAPSE Atlas in Start. Select Create demo copy to explore Signal Harbor.'},
    @{Id='Cancelled';Sequence=-2;Title='Setup cancelled';Description='Setup stopped. Run the installer again when you are ready.'},
    @{Id='Failed';Sequence=-3;Title='Setup could not finish';Description='Close Atlas, check disk space and folder permissions, and try again. Your Unity projects are separate from the installed application.'}
)){
    Add-AtlasWindow $finish.Id $finish.Title Close Close
    Add-AtlasMsiRow Control @($finish.Id,'Result','Text',20,75,337,80,3,$null,$finish.Description,$null,$null)
    Add-AtlasControlButton $finish.Id Close 283 '&Close' Close Return
    Add-AtlasMsiRow InstallUISequence @($finish.Id,$null,$finish.Sequence)
}
Add-AtlasMsiRow InstallUISequence @('Welcome','NOT Installed',1200)
Add-AtlasMsiRow InstallUISequence @('Maintain','Installed AND NOT REMOVE AND NOT REINSTALL AND NOT RESUME',1210)
Add-AtlasMsiRow InstallUISequence @('Progress',$null,1280)
Add-AtlasMsiRow InstallUISequence @('ExecuteAction',$null,1300)
