[CmdletBinding()]
param([Parameter(Mandatory)][ValidatePattern('^[\w-]+$')][string]$Run, [switch]$Offline)
$ErrorActionPreference='Stop'
$root=Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$qa=[IO.Directory]::CreateDirectory((Join-Path $root 'artifacts/Advanced/GltfCheck')).FullName
foreach($name in @('package.json','package-lock.json')) {
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot "qa/$name") -Destination $qa
}
Push-Location -LiteralPath $root
try {
    $options=@('ci','--prefix',$qa,'--no-audit','--no-fund','--ignore-scripts')
    if($Offline){$options+='--offline'}
    & npm.cmd @options
    if($LASTEXITCODE){throw 'Could not prepare the independent readers'}
    & node.exe ./tools/MeshKit/Validate.mjs $Run
    if($LASTEXITCODE){throw 'glTF inspection failed'}
} finally { Pop-Location }
