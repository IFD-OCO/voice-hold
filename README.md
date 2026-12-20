# voice-hold

![Hold the right mouse button to talk, release to send](docs/demo.svg)

## Quick install with Claude Code

Paste this into Claude Code (or another coding agent) on the Windows PC:

```text
Install https://github.com/IFD-OCO/voice-hold on this PC. Follow AGENTS.md in that repository.
```

It downloads the project, builds it, runs the self-test, and starts it. The steps it follows are in [AGENTS.md](AGENTS.md).

## What it does

Hold the **right mouse button** over the Claude desktop app for **0.5 seconds** to start dictation. **Release to send.** To review the text first, move the pointer over Claude's microphone button and release there.

Claude's desktop app has no dedicated dictation hotkey. This small Windows utility gives you a mouse shortcut to Claude's own microphone button. It runs in the background with no window or tray icon.

| Gesture | Result |
| --- | --- |
| Right-click briefly | Normal right-click |
| Hold, then release over the mic | Stop dictation and leave the draft in the editor |
| Hold, then release elsewhere | Stop dictation and press Enter once new text appears |
| Start a right-click outside Claude | Normal mouse behavior |

Enter submits the **whole draft**, including anything already in the editor.

## Requirements

- Windows 10 or 11, x64
- Claude desktop app with a working dictation button
- Windows PowerShell and the .NET Framework compiler included with Windows

## Install or update

Download the project with `git clone https://github.com/IFD-OCO/voice-hold` or **Code → Download ZIP** on GitHub, and keep it in a writable folder outside `AppData`, such as `%USERPROFILE%\voice-hold`. The program runs from this folder. No prebuilt `.exe` is distributed: the installer builds it on your PC from the source here.

Open PowerShell in the project folder (in File Explorer, type `powershell` in the address bar) and run

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\src\install.ps1
```

The installer stops existing `voice_hold` processes, builds `src\voice_hold.exe` locally, runs the self-test, and registers the `voice_hold` task for your Windows account. It starts the task immediately and at each sign-in. Keep Claude open during setup to see the microphone lookup result.

## Stop or uninstall

To stop until the next sign-in, run

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\src\stop.ps1
```

To stop and remove the scheduled task, run

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\src\uninstall.ps1
```

Uninstalling leaves all files in place. Both scripts stop running processes named `voice_hold`.

## How it works

1. A mouse hook checks the window under the pointer when you press the right button. In Claude, it delays the click and replays it if you release early.
2. Windows UI Automation finds the mic and nearby editor in that window. At the hold threshold, voice-hold clicks the mic. On release, it checks the release coordinates and clicks the mic again.
3. For automatic sending, voice-hold waits up to 20 seconds for the mic's original label to return and the editor to contain changed, nonempty text. It checks that the original Claude window is in front before pressing Enter.

Raw Input helps recover missed releases and reinstall a lost hook. A watchdog can start a replacement if the message loop stalls.

Claude handles the audio. Voice-hold reads the editor to detect changes and does not record audio itself.

## Troubleshooting and limitations

- **`mic button not found`** — Open a chat with the mic visible. Check the nearby `mic-like names` entry in `src\log.txt` for possible new labels. To repeat the lookup without clicking, run `.\src\voice_hold.exe --find` and look for `find:` in the log.
- **Text stays in the editor** — Check for `autosend:` in the log. Releasing on the mic, unchanged text, a timeout, or a failed focus check can prevent sending.
- **Logs** — `log.txt` sits beside the executable and can include control names, process names, pointer coordinates, and text lengths. Review it before sharing.
- **Compatibility** — Claude updates may change the UI labels or layout and break detection. Japanese and English labels are supported. The English labels ("Dictation", "Stop dictation", "Press and hold to record") were taken from the strings bundled in Claude desktop 19.x and are covered by the self-test, but have not yet been tried on a real English UI.

## 日本語

Windows 10／11（x64）の Claude デスクトップアプリ用です。Claude の画面で右ボタンを **0.5秒** 押し続けると音声入力が始まります。離すと、文字が入ってから入力欄の全文を送信します。**送信せずに確認するには、マイクボタンの上で離してください。** 短く押すと通常の右クリックになります。

いちばん簡単な入れ方は、Claude Code に次の1行を貼ることです。

```text
https://github.com/IFD-OCO/voice-hold をこの PC に入れて。リポジトリの AGENTS.md の手順どおりに。
```

自分で入れる場合は、上の Install の PowerShell コマンドを使います。停止は `stop.ps1`、自動起動の解除と停止は `uninstall.ps1` です。Claude の更新後にボタンが見つからないときは、`src\log.txt` の `mic-like names` を確認してください。英語表示のボタン名（Dictation など）はアプリ内の文字列から取って試験に入れていますが、実際の英語画面ではまだ試していません。

## Updates

Updates on X: [@IFD_OCO](https://x.com/IFD_OCO) · Bugs and label changes: [Issues](https://github.com/IFD-OCO/voice-hold/issues) · More tools: [github.com/IFD-OCO](https://github.com/IFD-OCO)

## License

[MIT](LICENSE) © 2026 IFD-OCO
