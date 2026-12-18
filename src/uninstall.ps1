# Remove the voice_hold logon task and stop any running instance.
$ErrorActionPreference = 'Stop'

Get-ScheduledTask |
    Where-Object { $_.TaskPath -eq '\' -and $_.TaskName -eq 'voice_hold' } |
    Unregister-ScheduledTask -Confirm:$false

Get-Process voice_hold -ErrorAction SilentlyContinue |
    Where-Object { -not $_.HasExited } |
    Stop-Process -Force

"voice_hold was uninstalled. Files were left in place."
