# Run under 64-bit Windows PowerShell 5.1 as the desktop user.
[CmdletBinding()]
param([switch]$SyncHistory, [switch]$CheckOnly, [string]$Python)
$ErrorActionPreference = 'Stop'
$bin = Join-Path $PSScriptRoot 'launcher'
$root = Join-Path ([Environment]::GetFolderPath('UserProfile')) '.chatgpt-switcher'
$exe = Join-Path $bin 'Switch.exe'
$entry = Join-Path $PSScriptRoot 'TwinShift.lnk'
$utf8 = New-Object System.Text.UTF8Encoding($false)
if (![Environment]::Is64BitProcess -or $env:PROCESSOR_ARCHITECTURE -ne 'AMD64') { throw 'Use Windows PowerShell x64 on x64 Windows.' }
if ($PSVersionTable.PSEdition -ne 'Desktop') { throw 'Run with powershell.exe, not pwsh.exe.' }
if ([Environment]::GetEnvironmentVariable('CODEX_HOME','User') -or [Environment]::GetEnvironmentVariable('CODEX_HOME','Machine')) {
    throw 'A must use the default .codex folder. Persistent CODEX_HOME is not supported.'
}
function Find-TwinShiftPython {
    $paths = @()
    if ($Python) { $paths += (Resolve-Path -LiteralPath $Python).ProviderPath }
    else {
        foreach ($version in '313','312','314') {
            $paths += Join-Path $env:LOCALAPPDATA "Programs\Python\Python$version\python.exe"
            $paths += Join-Path $env:ProgramFiles "Python$version\python.exe"
        }
        $paths += @(Get-Command python.exe -CommandType Application -All -ErrorAction SilentlyContinue |
            Where-Object { $_.Source -notlike '*\WindowsApps\*' } | Select-Object -ExpandProperty Source)
    }
    foreach ($file in $paths) {
        if (!(Test-Path -LiteralPath $file -PathType Leaf)) { continue }
        & $file -I -B -c 'import sys, sqlite3, tomllib, pathlib; sys.exit(0 if (3,12) <= sys.version_info[:2] <= (3,14) else 1)'
        if ($LASTEXITCODE -eq 0) { return $file }
    }
    throw 'Install Python 3.13 for Windows or supply -Python with the full path to python.exe.'
}
$runtime = Find-TwinShiftPython
Write-Host 'Python runtime OK.'
$package = Get-AppxPackage -Name OpenAI.Codex | Where-Object PackageFamilyName -eq 'OpenAI.Codex_2p2nqsd0c76g0' | Select-Object -First 1
if (!$package) { throw 'Install the supported Microsoft Store desktop package (OpenAI.Codex) first.' }
$app = Join-Path $package.InstallLocation 'app'
foreach ($name in 'ChatGPT.exe','resources\codex.exe','resources\app.asar') {
    if (!(Test-Path -LiteralPath (Join-Path $app $name) -PathType Leaf)) { throw "Incompatible package, missing $name." }
}
Write-Host "Desktop package $($package.Version) detected."
foreach ($name in 'Build.ps1','Switch.cs','Picker.cs','activity.py','profiles.py','history.py','projects.py') {
    if (!(Test-Path -LiteralPath (Join-Path $bin $name) -PathType Leaf)) { throw "Incomplete checkout, missing $name." }
}
foreach ($path in $bin,$root,"$root\B","$root\B\home","$root\B\web","$root\B\home\config.toml",$exe,$entry,"$bin\python.path","$bin\sync.enabled","$HOME\.codex") {
    if ((Test-Path -LiteralPath $path) -and ((Get-Item -LiteralPath $path -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw "Redirected path: $path" }
}
if (!(Test-Path -LiteralPath "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe")) { throw 'Missing .NET Framework compiler.' }
if ($CheckOnly) { Write-Host 'Prerequisites OK. No installation performed.'; return }
$shell = New-Object -ComObject WScript.Shell
if (Test-Path -LiteralPath $entry) {
    if ($shell.CreateShortcut($entry).TargetPath -ne $exe) { throw 'TwinShift.lnk belongs to another installation.' }
}
& (Join-Path $bin 'Build.ps1') -Icon (Join-Path $app 'resources\icon-chatgpt.ico')
if (!(Test-Path -LiteralPath $root)) {
    New-Item -ItemType Directory -Path $root | Out-Null
    $sid = [Security.Principal.WindowsIdentity]::GetCurrent().User.Value
    & "$env:WINDIR\System32\icacls.exe" $root /inheritance:r /grant:r "*$($sid):(OI)(CI)F" '*S-1-5-18:(OI)(CI)F' | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'Cannot secure profile directory.' }
}
foreach ($folder in "$root\B","$root\B\home","$root\B\web") {
    if (!(Test-Path -LiteralPath $folder)) { New-Item -ItemType Directory -Path $folder | Out-Null }
}
$config = Join-Path $root 'B\home\config.toml'
if (!(Test-Path -LiteralPath $config)) {
    Set-Content -LiteralPath $config -Value 'cli_auth_credentials_store = "file"' -Encoding Ascii
}
[IO.File]::WriteAllText("$bin\python.path",$runtime,$utf8)
foreach ($id in 'A','B') {
    $result = Start-Process -FilePath $exe -ArgumentList "$id --check" -WindowStyle Hidden -PassThru -Wait
    if ($result.ExitCode -notin 0,10) { throw "Profile check failed: $id / $($result.ExitCode). See README." }
}
if ($SyncHistory) {
    [IO.File]::WriteAllText("$bin\sync.enabled",'1',$utf8)
    Write-Host 'Cross-profile local project and history sync ON.'
} else {
    if (Test-Path -LiteralPath "$bin\sync.enabled") { Remove-Item -LiteralPath "$bin\sync.enabled" }
    Write-Host 'Sync OFF. Existing copies were preserved.'
}
$link = $shell.CreateShortcut($entry)
$link.TargetPath = $exe
$link.WorkingDirectory = $bin
$link.Arguments = ''
$link.IconLocation = "$exe,0"
$link.Save()
if ($shell.CreateShortcut($entry).TargetPath -ne $exe) { throw 'Shortcut verification failed.' }
Write-Host 'TwinShift installed. Open TwinShift.lnk and sign in through the official app.'
