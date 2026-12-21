$ErrorActionPreference = 'Stop'
if (Test-Path -LiteralPath "$HOME\.chatgpt-switcher\twinshift-links.json") {
    & (Join-Path $PSScriptRoot 'Skills.ps1') -Undo
}
$project = Split-Path -Parent $PSScriptRoot
$exe = Join-Path $PSScriptRoot 'Switch.exe'
$shell = New-Object -ComObject WScript.Shell
$path = Join-Path $project 'TwinShift.lnk'
if (Test-Path -LiteralPath $path -PathType Leaf) {
    $link = $shell.CreateShortcut($path)
    if ($link.TargetPath -eq $exe -and !$link.Arguments) {
        Remove-Item -LiteralPath $path
    }
}
foreach ($item in 'Switch.exe','python.path','sync.enabled') {
    $file = Join-Path $PSScriptRoot $item
    if (Test-Path -LiteralPath $file -PathType Leaf) { Remove-Item -LiteralPath $file }
}
'Removed the local launcher. Delete moved shortcuts manually. Both profiles were preserved.'
