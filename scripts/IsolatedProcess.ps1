function New-AtlasIsolatedProcess([string]$Executable) {
    $start=[Diagnostics.ProcessStartInfo]::new($Executable)
    $start.WorkingDirectory=[IO.Path]::GetDirectoryName($Executable)
    $start.UseShellExecute=$false
    $start.CreateNoWindow=$true
    $start.WindowStyle=[Diagnostics.ProcessWindowStyle]::Hidden
    foreach ($k in @($start.Environment.Keys)) {
        if ($k -match '^(DOTNET_|COREHOST_|GIT_|ATLAS_|MSBUILD|FFREPORT|FFMPEG|FFPROBE|AV_LOG_FORCE_)') {
            $null=$start.Environment.Remove($k)
        }
    }
    $start.Environment['Path']="$env:SystemRoot\System32;$env:SystemRoot"
    $start.Environment['DOTNET_ROOT']=$start.Environment['DOTNET_ROOT_X64']=Join-Path $start.WorkingDirectory '__no_dotnet_installation__'
    $start.Environment['DOTNET_MULTILEVEL_LOOKUP']='0'
    $start.Environment['GIT_CONFIG_GLOBAL']='NUL'
    $start.Environment['GIT_CONFIG_NOSYSTEM']='1'
    return $start
}
