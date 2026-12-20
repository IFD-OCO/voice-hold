# Installing voice-hold — instructions for AI coding agents

A user has asked you (Claude Code or another coding agent) to install voice-hold on their Windows PC. Follow these steps in order. Use Windows PowerShell.

## 1. Check the PC

- Windows 10 or 11, 64-bit: `[Environment]::Is64BitOperatingSystem` must be `True`.
- The Claude desktop app is installed and its chat box shows a microphone button.

If either check fails, stop and tell the user why.

## 2. Pick the folder

Install to `$env:USERPROFILE\voice-hold`. The scheduled task runs the program from this folder, so it must stay there.

Do not install under `AppData`. When an agent runs inside the Claude desktop app, writes to `AppData` can be redirected to a private copy that Task Scheduler cannot see.

If the folder already holds voice-hold, update it in place.

## 3. Get the files

With git:

```powershell
git clone https://github.com/IFD-OCO/voice-hold "$env:USERPROFILE\voice-hold"
```

Without git:

```powershell
$tmp = Join-Path $env:TEMP 'voice-hold-zip'
Remove-Item $tmp -Recurse -Force -ErrorAction SilentlyContinue
Invoke-WebRequest https://github.com/IFD-OCO/voice-hold/archive/refs/heads/main.zip -OutFile "$tmp.zip" -UseBasicParsing
Expand-Archive "$tmp.zip" $tmp -Force
New-Item -ItemType Directory "$env:USERPROFILE\voice-hold" -Force | Out-Null
Copy-Item "$tmp\voice-hold-main\*" "$env:USERPROFILE\voice-hold" -Recurse -Force
```

## 4. Install

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "$env:USERPROFILE\voice-hold\src\install.ps1"
```

The installer stops any running `voice_hold`, builds `src\voice_hold.exe` with the C# compiler included in Windows, runs a self-test, registers the `voice_hold` logon task for the current user, and starts it. No administrator rights are needed.

Success looks like:

```
voice_hold is installed.
Self-test: ALL OK
Microphone button check: find: ...
```

If the self-test fails, show the user the failing `NG` lines from `src\selftest.txt` and stop.

## 5. Check the microphone button

Report the `Microphone button check` line. If it says `No result` or `mic button not found`, ask the user to open a Claude chat with the microphone button visible, then run:

```powershell
& "$env:USERPROFILE\voice-hold\src\voice_hold.exe" --find
Get-Content "$env:USERPROFILE\voice-hold\src\log.txt" -Tail 20
```

`--find` only looks for the button. It does not click it.

## 6. Tell the user how to use it

- In the Claude app, hold the **right mouse button** for 0.5 seconds. Dictation starts.
- Speak while holding.
- Release anywhere else: dictation stops and the text is sent.
- Release over the microphone button: dictation stops and the text stays in the box.
- A short right-click is a normal right-click.

Stop until next sign-in: `src\stop.ps1`. Remove the logon task: `src\uninstall.ps1`.

## Do not

- Do not click Claude's microphone button or start dictation yourself. It records audio.
- Do not edit `voice_hold.cs` unless the user asks.
- `src\log.txt` can include window and control names. Ask the user before you paste it anywhere outside this PC.
