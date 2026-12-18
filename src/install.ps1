# Install or update voice_hold for the current Windows user.
# From this folder, run powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\install.ps1
# Build and run from this folder using the Windows .NET Framework compiler.
$ErrorActionPreference = 'Stop'
$dir = Split-Path -Parent $MyInvocation.MyCommand.Path
$exe = Join-Path $dir 'voice_hold.exe'
$task = 'voice_hold'

# Stop any running instance. The startup check catches instances that are still active.
Get-Process voice_hold -ErrorAction SilentlyContinue | Where-Object { -not $_.HasExited } | Stop-Process -Force -ErrorAction SilentlyContinue
Start-Sleep -Milliseconds 500

# Rename a locked executable and clean up old copies that are no longer locked.
if (Test-Path $exe) {
    try { [IO.File]::Open($exe, 'Open', 'ReadWrite', 'None').Close() }
    catch { Rename-Item $exe ("voice_hold_old_{0:yyyyMMdd_HHmmss}.exe" -f (Get-Date)) }
}
Get-ChildItem $dir -Filter 'voice_hold_old_*.exe' | ForEach-Object { try { Remove-Item $_.FullName -ErrorAction Stop } catch { } }

# Compile the executable.
$csc = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$g = 'C:\Windows\Microsoft.NET\assembly\GAC_MSIL'
$refs = 'UIAutomationClient', 'UIAutomationTypes', 'WindowsBase' | ForEach-Object {
    '/r:' + (Get-ChildItem (Join-Path $g $_) -Recurse -Filter "$_.dll" | Select-Object -First 1).FullName
}
& $csc /nologo /codepage:65001 /target:winexe /platform:x64 /optimize "/out:$exe" @refs "$dir\voice_hold.cs"
if ($LASTEXITCODE -ne 0) { throw "Compilation failed." }

# Check the mouse button handling before registering the task.
$p = Start-Process $exe -ArgumentList '--selftest' -Wait -PassThru
$test = Get-Content "$dir\selftest.txt" -Encoding utf8
if ($p.ExitCode -ne 0) { $test; throw "The self-test failed." }

# Write the script that stops the running instance.
"Get-Process voice_hold -ErrorAction SilentlyContinue | Where-Object { -not `$_.HasExited } | ForEach-Object { Stop-Process -Id `$_.Id -Force; `"stopped `$(`$_.Id)`" }" |
    Out-File -Encoding utf8 "$dir\stop.ps1"

# Register a task to start at logon for the current Windows user.
$me = [Security.Principal.WindowsIdentity]::GetCurrent().Name
# Use normal priority for the mouse hook and let the task run indefinitely.
$set = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -ExecutionTimeLimit ([TimeSpan]::Zero) -MultipleInstances IgnoreNew -Priority 4
Register-ScheduledTask -TaskName $task -Force -Description 'Hold the right mouse button for 0.5 seconds to start dictation in Claude.' `
    -Action (New-ScheduledTaskAction -Execute $exe -WorkingDirectory $dir) `
    -Trigger (New-ScheduledTaskTrigger -AtLogOn -User $me) `
    -Principal (New-ScheduledTaskPrincipal -UserId $me -LogonType Interactive -RunLevel Limited) `
    -Settings $set | Out-Null

# Start the task and verify that the expected executable is running.
Start-ScheduledTask -TaskName $task
$running = @()
foreach ($i in 1..20) {
    Start-Sleep -Milliseconds 250
    $running = @(Get-Process voice_hold -ErrorAction SilentlyContinue | Where-Object { -not $_.HasExited })
    if ($running.Count -ge 1) { break }
}
Start-Sleep -Seconds 1
$running = @(Get-Process voice_hold -ErrorAction SilentlyContinue | Where-Object { -not $_.HasExited })
if ($running.Count -ne 1) { throw "Startup check failed. Expected one running instance, found $($running.Count)." }
if ($running[0].Path -ne $exe) { throw "Unexpected executable path: $($running[0].Path)" }

# Report only the new result from this --find run.
$before = @(Get-Content "$dir\log.txt" -Encoding utf8).Count
Start-Process $exe -ArgumentList '--find' -Wait
$find = Get-Content "$dir\log.txt" -Encoding utf8 | Select-Object -Skip $before | Where-Object { $_ -match 'find:' } | Select-Object -Last 1

"voice_hold is installed."
"Executable: $exe (PID $($running[0].Id))"
"Automatic startup: Task Scheduler runs '$task' at logon."
"Self-test: " + ($test | Select-Object -Last 1)
"Microphone button check: " + $(if ($find) { $find } else { 'No result. Open the Claude desktop app to check.' })
