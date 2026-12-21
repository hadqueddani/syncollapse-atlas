# Generated from the user-facing Markdown. Regenerate after edits with PowerShell 7.
param([switch]$Check)
. "$PSScriptRoot/Environment.ps1"
$release=Get-Content -LiteralPath (Join-Path $root 'packaging\release.json') -Raw | ConvertFrom-Json
$docs=Join-Path $root 'docs'
$template=[IO.File]::ReadAllText((Join-Path $docs 'guide.template'))
$profiles=@(
    @{Lang='en'; File='index.html'; Other='es.html'; Alt='Leer en español'; Title='User guide';
      Notice='Independent software for Unity developers.';
      Pages=@('USER_GUIDE.md','ENGINEERING.md','ADVANCED.md','ASSETOPTIMIZER.md','INSTALL.md','COMPANION.md','GIT.md','BACKUPS.md','RECOVERY.md','PRIVACY.md','ENGINEERING-FORMATS.md','ADVANCED-FORMATS.md','..\CHANGELOG.md','..\THIRD-PARTY-NOTICES.md')},
    @{Lang='es'; File='es.html'; Other='index.html'; Alt='Read in English'; Title='Guía de uso';
      Notice='Software independiente para desarrolladores de Unity.';
      Pages=@('GUIA.md','INGENIERIA.md','AVANZADO.md','OPTIMIZADOR.md')}
)
function Get-NormalAtlasText([string]$Value) {
    return $Value.Replace("`r`n","`n").TrimEnd()+"`n"
}
foreach ($profile in $profiles) {
    $links=[Collections.Generic.List[string]]::new()
    $body=[Collections.Generic.List[string]]::new()
    $seen=[Collections.Generic.HashSet[string]]::new()
    foreach ($page in $profile.Pages) {
        $file=[IO.Path]::GetFullPath((Join-Path $docs $page))
        $fragment=(ConvertFrom-Markdown -LiteralPath $file).Html.Replace('href="licenses/','href="../licenses/')
        foreach($heading in [regex]::Matches($fragment,'<h([12]) id="([^"]+)">([^<]+)</h[12]>')) {
            $id=$heading.Groups[2].Value
            if (!$seen.Add($id)) {throw "Duplicate documentation anchor $id"}
            $css=if($heading.Groups[1].Value -eq '1'){'chapter'}else{'child'}
            $links.Add('<a class="'+$css+'" href="#'+$id+'">'+$heading.Groups[3].Value+'</a>')
        }
        $body.Add($fragment)
    }
    $source=$template.Replace('@@LANG@@',$profile.Lang).Replace('@@TITLE@@',$profile.Title).Replace('@@VERSION@@',$release.label)
    $source=$source.Replace('@@LINKS@@',($links -join "`n")).Replace('@@BODY@@',($body -join "`n"))
    $source=$source.Replace('@@OTHER@@',$profile.Other).Replace('@@ALT@@',$profile.Alt).Replace('@@NOTICE@@',$profile.Notice)
    $source=Get-NormalAtlasText $source
    if($source -match '@@|<script|<iframe|<form|<link |<img |src=|url\(' -or $links.Count -lt 10){ throw 'Unexpected dynamic content, unfinished template or missing sections.' }
    foreach ($match in [regex]::Matches($source,'href="([^"]+)"')) {
        $href=$match.Groups[1].Value
        if ($href -eq $profile.Other -or $href.StartsWith('https://')) {continue}
        if ($href.StartsWith('#') -and $seen.Contains($href.Substring(1))) {continue}
        if ($href.StartsWith('../licenses/') -and (Test-Path -LiteralPath (Join-Path $docs $href) -PathType Leaf)) {continue}
        throw "Unexpected or broken guide link $href"
    }
    $output=Join-Path $docs $profile.File
    if ($Check) {
        if ((Get-NormalAtlasText ([IO.File]::ReadAllText($output))) -cne $source) { throw "Stale documentation $output" }
    } else {
        [IO.File]::WriteAllText($output,$source,[Text.UTF8Encoding]::new($false))
    }
    Write-Output "$($profile.File) $($links.Count) local headings"
}
