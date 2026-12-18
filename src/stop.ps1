Get-Process voice_hold -ErrorAction SilentlyContinue | Where-Object { -not $_.HasExited } | ForEach-Object { Stop-Process -Id $_.Id -Force; "stopped $($_.Id)" }
