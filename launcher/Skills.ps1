param([switch]$Undo, [string]$Source = "$HOME\.codex\skills")
$ErrorActionPreference = 'Stop'
$base = Join-Path $HOME '.chatgpt-switcher'
$target = Join-Path $base 'B\home\skills'
$manifest = Join-Path $base 'twinshift-links.json'
$utf8 = New-Object System.Text.UTF8Encoding($false)
foreach ($item in $base,"$base\B","$base\B\home",$target,$manifest) {
    if ((Test-Path -LiteralPath $item) -and ((Get-Item -LiteralPath $item -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw 'Redirected B profile or manifest.' }
}
if (!(Test-Path -LiteralPath $target -PathType Container)) { throw 'Open B once, then quit the client first.' }
$links = @()
if (Test-Path -LiteralPath $manifest) {
    $links = @([IO.File]::ReadAllText($manifest) | ConvertFrom-Json)
}
if ($Undo) {
    foreach ($entry in $links) {
        if ($entry.name -notmatch '^[a-zA-Z0-9_-]+$') { throw 'Unexpected name.' }
        $path = Join-Path $target $entry.name
        $link = Get-Item -LiteralPath $path -Force -ErrorAction SilentlyContinue
        if ($link -and $link.LinkType -eq 'Junction' -and $link.Target -contains $entry.path) {
            [IO.Directory]::Delete($path, $false)
        }
    }
    if (Test-Path -LiteralPath $manifest) { Remove-Item -LiteralPath $manifest }
    return
}
$sourceDir = Get-Item -LiteralPath $Source -Force
if (!$sourceDir.PSIsContainer -or $sourceDir.FullName -notmatch '^[a-zA-Z]:\\') { throw 'Select a local skills directory.' }
foreach ($item in Get-ChildItem -LiteralPath $sourceDir.FullName -Directory) {
    if ($item.Name -notmatch '^[a-zA-Z0-9_-]+$' -or $item.LinkType -or !(Test-Path -LiteralPath (Join-Path $item.FullName 'SKILL.md') -PathType Leaf)) { continue }
    $path = Join-Path $target $item.Name
    if (Test-Path -LiteralPath $path) { continue }
    $link = New-Item -ItemType Junction -Path $path -Target $item.FullName
    $links += [pscustomobject]@{name=$item.Name;path=@($link.Target)[0]}
    [IO.File]::WriteAllText($manifest,(ConvertTo-Json -InputObject $links -Compress),$utf8)
}
Write-Host "Linked skills: $($links.Count)"
