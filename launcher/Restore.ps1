param([Parameter(Mandatory)][ValidateSet('A','B')][string]$ProfileId,
      [Parameter(Mandatory)][ValidateSet('Projects','Desktop','History')][string]$Part)
$ErrorActionPreference = 'Stop'
$exe = Join-Path $PSScriptRoot 'Switch.exe'
$test = Start-Process -FilePath $exe -ArgumentList "$ProfileId --check" -WindowStyle Hidden -PassThru -Wait
if ($test.ExitCode -ne 0) { throw 'Close ChatGPT completely and check the selected profile.' }
$option = if ($Part -eq 'Desktop') { '--undo-ui' } else { '--undo' }
$scriptFile = if ($Part -eq 'History') { 'history.py' } else { 'projects.py' }
$runtime = [IO.File]::ReadAllText((Join-Path $PSScriptRoot 'python.path')).Trim()
& $runtime -I -B (Join-Path $PSScriptRoot $scriptFile) $ProfileId $option
if ($LASTEXITCODE -ne 0) { throw 'No matching safe snapshot. No automatic overwrite.' }
