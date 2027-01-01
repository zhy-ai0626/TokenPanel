# Starts the built app as a user would, and measures what it uses while its window is closed. Meant for GitHub's PC:
# it ends every TokenPanel that is running.
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$exe = (Resolve-Path dist\TokenPanel\TokenPanel.exe).Path
function Must($ok, $what) { if ($ok) { Write-Host "ok    $what" } else { throw "FAIL  $what" } }

$first = Start-Process $exe -PassThru; $null = $first.Handle
Start-Sleep 20
$first.Refresh()
Must (-not $first.HasExited) 'it starts and stays'
Must ($first.MainWindowHandle -ne 0) 'it shows its window'
$second = Start-Process $exe -PassThru; $null = $second.Handle
Must ($second.WaitForExit(15000) -and $second.ExitCode -eq 0) 'a second start leaves at once'
Must (-not $first.HasExited) 'the first goes on'

$null = $first.CloseMainWindow(); Start-Sleep 10; $first.Refresh()
Must (-not $first.HasExited) 'closing the window leaves it in the tray'
$before = $first.TotalProcessorTime.TotalMilliseconds; Start-Sleep 60; $first.Refresh()
Write-Host ("info  60 s with the window closed: {0:N0} ms of processor time, {1:N0} MB of memory" -f ($first.TotalProcessorTime.TotalMilliseconds - $before), ($first.PrivateMemorySize64 / 1MB))
$log = "$env:LOCALAPPDATA\TokenPanel\errors.log"
if (Test-Path $log) { Get-Content $log; throw 'FAIL  errors were written down' }
Stop-Process $first -Force

$check = Start-Process $exe -ArgumentList '--check', 'dist\selfcheck\check.txt' -PassThru; $null = $check.Handle
Must ($check.WaitForExit(120000) -and $check.ExitCode -eq 0) 'the check-up writes its report'
