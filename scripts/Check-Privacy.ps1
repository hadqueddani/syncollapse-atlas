# Verify files without loading product assemblies. Do not copy private paths into the report.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Publish,
    [string[]]$PrivateRoot = @(),
    [string[]]$Containers = @()
)
$ErrorActionPreference = 'Stop'
$folder = (Resolve-Path -LiteralPath $Publish).Path
$private = @($PrivateRoot) + @((Split-Path $PSScriptRoot -Parent), [Environment]::GetFolderPath('UserProfile'))
$patterns = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
foreach ($directory in $private) {
    if ([string]::IsNullOrWhiteSpace($directory)) {continue}
    $full = [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath($directory))
    if ($full.Length -le [IO.Path]::GetPathRoot($full).Length) {continue}
    foreach ($variant in @($full, $full.Replace('\','/'), $full.Replace('\','\\'))) {
        foreach ($enc in @([Text.Encoding]::UTF8,[Text.Encoding]::Unicode)) {
            [void]$patterns.Add([Text.Encoding]::Latin1.GetString($enc.GetBytes($variant)))
        }
    }
}
if (!$patterns.Count) {throw 'No private roots available for verification.'}
# A prefix can straddle a block. Preserve its longest possible incomplete suffix.
$overlap = ($patterns | ForEach-Object Length | Measure-Object -Maximum).Maximum - 1
$block = [byte[]]::new(1MB)
# Check identities as well as the count. A renamed or nested assembly must not escape review.
$expectedAssemblies = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
foreach ($module in @('Analytics','Backups','Core','Desktop','Engineering','Infrastructure','Optimizer','Storage','Unity','VersionControl')) {
    [void]$expectedAssemblies.Add("Atlas.$module.dll")
}
$assemblies = 0
$files = @(Get-ChildItem -LiteralPath $folder -Recurse -File -Force)
$inventory = $files + @($Containers | ForEach-Object { Get-Item -LiteralPath $_ })
$rejected = [Collections.Generic.List[string]]::new()
foreach ($file in $inventory) {
    if ($file.Name -like 'Atlas.*.dll') {
        if ($file.DirectoryName -ne $folder -or !$expectedAssemblies.Remove($file.Name)) {
            throw 'Review the first-party assembly inventory. Unexpected file, location or duplicate.'
        }
        $stream = $file.OpenRead()
        try {
            $reader = [Reflection.PortableExecutable.PEReader]::new($stream)
            try {
                foreach ($entry in $reader.ReadDebugDirectory()) {
                    if ($entry.Type -in 'CodeView','EmbeddedPortablePdb') {
                        $rejected.Add($file.Name + ' (debug data)')
                        break
                    }
                }
                $assemblies++
            } finally { $reader.Dispose() }
        } finally { $stream.Dispose() }
    }
    $stream = $file.OpenRead()
    try {
        $tail = ''
        while (($length = $stream.Read($block,0,$block.Length)) -gt 0) {
            $data = $tail + [Text.Encoding]::Latin1.GetString($block,0,$length)
            $match = $false
            foreach ($pattern in $patterns) {
                if ($data.Contains($pattern,[StringComparison]::OrdinalIgnoreCase)) {
                    $rejected.Add($file.Name + ' (local path)')
                    $match = $true
                    break
                }
            }
            if ($match) {break}
            $tail = $data.Substring([Math]::Max(0,[int]($data.Length-$overlap)))
        }
    } finally { $stream.Dispose() }
}
if ($rejected.Count -gt 0) { throw ('Private build metadata in ' + ($rejected -join ', ')) }
if ($expectedAssemblies.Count) {throw "Missing application assemblies. $($expectedAssemblies -join ', ')"}
[ordered]@{files=$files.Count; containers=$Containers.Count; assemblies=$assemblies; debugReferences=0; privatePathMatches=0}
