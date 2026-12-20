# Run with PowerShell 7. The private SDK is never added to the machine PATH.
. "$PSScriptRoot/Environment.ps1"
if (-not (Test-Path (Join-Path $local 'dotnet.exe'))) {
    $zip = Join-Path $root '.tools\sdk.zip'
    [IO.Directory]::CreateDirectory((Split-Path $zip -Parent)) | Out-Null
    $hash = '0f6f74b00a3a610520f722ae54ef00fdd5039df797eae23f42ed705a0d7d156759ca4aedbf888f5039d60d75e9a547e330e03e3f73a567a06c519fb09237c282'
    Invoke-WebRequest 'https://builds.dotnet.microsoft.com/dotnet/Sdk/10.0.405/dotnet-sdk-10.0.405-win-x64.zip' -OutFile $zip
    if ((Get-FileHash -Algorithm SHA512 -LiteralPath $zip).Hash -ne $hash) { throw 'Invalid SDK hash' }
    [IO.Compression.ZipFile]::ExtractToDirectory($zip,$local)
    . "$PSScriptRoot/Environment.ps1"
}
Push-Location $root
try { Invoke-AtlasDotnet restore Atlas.slnx --locked-mode } finally { Pop-Location }
