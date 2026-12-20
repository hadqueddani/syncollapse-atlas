$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$local = Join-Path $root '.tools\dotnet'
if(Test-Path -LiteralPath (Join-Path $local 'dotnet.exe')) {
    $env:DOTNET_ROOT = $local
    $env:PATH = "$local;$env:PATH"
}
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE = '1'
$env:AVALONIA_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'
$env:DOTNET_CLI_UI_LANGUAGE = 'en'
# PowerShell binds a null argument to an empty string in SetEnvironmentVariable.
# On recent runtimes that leaves a present environment variable with an empty value.
function Set-AtlasProcessVariable([string]$Name, $Value) {
    if($null -eq $Value) {
        Remove-Item -LiteralPath "Env:$Name" -ErrorAction SilentlyContinue
    } else {
        [Environment]::SetEnvironmentVariable($Name,$Value)
    }
}
function Invoke-AtlasDotnet {
    & dotnet @args
    if ($LASTEXITCODE -ne 0) { throw "dotnet failed with exit code $LASTEXITCODE" }
}
