#requires -Version 7.0
# Inspect import tables without loading binaries from the package into the PowerShell process.
param([Parameter(Mandatory)][string]$Application)
$ErrorActionPreference='Stop'
$root=(Resolve-Path -LiteralPath $Application).Path
$files=Get-ChildItem -LiteralPath $root -Recurse -Force -File | Where-Object { $_.Extension -in @('.exe','.dll') }
$external=@{}
$local=@{}
$count=0
foreach($file in $files) {
    $stream=[IO.File]::OpenRead($file.FullName)
    try {
        $pe=[Reflection.PortableExecutable.PEReader]::new($stream)
        try {
            $headers=$pe.PEHeaders
            $h=$headers.PEHeader
            if(!$h){ throw "No Windows executable header for $($file.Name)." }
            if(!$pe.HasMetadata -and $headers.CoffHeader.Machine -ne [Reflection.PortableExecutable.Machine]::Amd64) {
                throw "Wrong CPU architecture for $($file.Name)."
            }
            # Managed DLLs can include an mscoree stub. .NET reads these files directly.
            if($pe.HasMetadata){continue}
            $count++
            foreach($delay in @($false,$true)) {
                $d=if($delay){$h.DelayImportTableDirectory}else{$h.ImportTableDirectory}
                if(!$d.RelativeVirtualAddress){ continue }
                $entrySize=if($delay){32}else{20}
                $table=$pe.GetSectionData($d.RelativeVirtualAddress).GetReader()
                for ($i=0;$i+$entrySize -le $d.Size;$i+=$entrySize) {
                    $table.Offset=$i+$(if($delay){4}else{12})
                    $nameRva=$table.ReadInt32()
                    if(!$nameRva){break}
                    $reader=$pe.GetSectionData($nameRva).GetReader()
                    $chars=[Text.StringBuilder]::new()
                    while(($ch=$reader.ReadByte()) -ne 0){
                        if($chars.Length -gt 256){throw "Invalid import in $($file.Name)."}
                        $null=$chars.Append([char]$ch)
                    }
                    $name=$chars.ToString().ToLowerInvariant()
                    if($name -notmatch '^[a-z0-9_.-]+\.dll$'){ throw "Unexpected native dependency in $($file.Name)." }
                    $map=if(Test-Path -LiteralPath (Join-Path $file.DirectoryName $name) -PathType Leaf){$local}else{$external}
                    if(!$map.ContainsKey($name)){$map[$name]=@()}
                    $map[$name]+=$file.Name
                }
            }
        } finally {$pe.Dispose()}
    } finally {$stream.Dispose()}
}
if(!$count -or !$external.ContainsKey('kernel32.dll') -or !$local.ContainsKey('avcodec-62.dll')) {
    throw 'Incomplete native import audit.'
}
# Keep a reviewed list. Checking whether Windows happens to find a DLL on the build
# machine could hide developer runtimes, local codec packs or vendor-specific drivers.
$system=@('advapi32','bcrypt','crypt32','d3d12','d3dcompiler_47','dbghelp','dxgi','fontsub',
    'iphlpapi','kernel32','msvcrt','ntdll','ole32','oleaut32','rpcrt4','secur32','shell32',
    'sspicli','user32','version','winmm','wldap32','ws2_32')
foreach($name in $external.Keys) {
    if($name -match '^api-ms-win-(core-(synch-l1-2|winrt-l1-1)|crt-(convert|environment|filesystem|heap|locale|math|runtime|stdio|string|time|utility)-l1-1)-0\.dll$') { continue }
    if([IO.Path]::GetFileNameWithoutExtension($name) -notin $system) {
        throw "Unreviewed native dependency $name from $($external[$name] -join ', ')."
    }
}
return [ordered]@{files=$count; external=@($external.Keys | Sort-Object); local=@($local.Keys | Sort-Object)}
