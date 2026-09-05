# Codex Usage Overlay for Windows

> Unofficial community project. Not affiliated with or endorsed by OpenAI.

A small, always-on-top Windows overlay that displays live Codex context-window usage and the quota windows currently reported for the signed-in Codex account.

## Screenshots

Expanded mode:

![Codex Usage Overlay expanded mode](docs/images/overlay-expanded.jpg)

Compact mode:

![Codex Usage Overlay compact mode](docs/images/overlay-compact.jpg)

## Features

- Context-window usage for the most recently active local Codex session
- Live ChatGPT/Codex quota percentages and reset times
- Session-event fallback when live quota data is temporarily unavailable
- Expanded and compact layouts
- Adjustable interface scale from 75% to 160%
- Multi-monitor position recovery and a system-tray menu
- Three-second refresh interval
- No telemetry and no API key required

## Requirements

- Windows 10 or Windows 11
- .NET Framework 4.x
- Codex Desktop or Codex CLI installed
- A signed-in Codex account for live quota data

API-key-only Codex sessions may not expose ChatGPT subscription quota information. The overlay will still use locally available session token-count events when possible.

## Install

1. Open this repository's **Releases** page.
2. Download the Windows ZIP and its `SHA256SUMS.txt` file.
3. Verify the ZIP hash if desired, then extract it.
4. Run `CodexUsageOverlay.exe`.

The executable is currently unsigned, so Windows SmartScreen may show an unknown-publisher warning. If you do not want to run an unsigned community binary, build it from source instead.

Only one overlay instance runs at a time. Launching it again brings the existing window to the foreground.

## Privacy

The overlay is designed to remain local:

- It scans `%USERPROFILE%\.codex\sessions\**\*.jsonl` but only parses `event_msg` entries whose payload type is `token_count`.
- It starts the locally installed `codex app-server` process and calls the documented `account/rateLimits/read` method for current account quota data.
- It does not request, store, or transmit an API key.
- It does not save prompts, responses, hidden reasoning, or session contents.
- It stores only window position, compact-mode state, and interface scale in `%USERPROFILE%\.codex\usage-overlay-exe.json`.
- It contains no analytics or telemetry.

Do not attach complete Codex session files to bug reports. See [SECURITY.md](SECURITY.md) for safe reporting guidance.

## Build from source

No NuGet packages or third-party runtime libraries are required.

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\verify.ps1
```

`build.ps1` uses the Windows .NET Framework C# compiler and produces `CodexUsageOverlay.exe` in the repository root. `verify.ps1` validates quota parsing, session fallback selection, scalable layouts, and settings behavior without changing saved preferences.

If Codex is installed in a non-standard location, set `CODEX_USAGE_OVERLAY_CODEX_EXE` to the full path of `codex.exe` before launching the overlay.

## Data accuracy and compatibility

- Values can lag by a few seconds and reflect the most recently updated local session.
- Quota windows that Codex does not currently report are hidden rather than shown as 100% remaining.
- Context usage and account quota are different metrics and may update at different times.
- Codex App Server schemas are version-specific. Releases should be tested against current Codex versions.

Codex App Server documentation: <https://learn.chatgpt.com/docs/app-server>

## 中文說明

這是一個非官方、無遙測的 Windows Codex 使用量浮窗，可顯示目前工作階段的 context 使用率，以及 Codex 帳號實際回報的限額與重設時間。

下載 Release ZIP、解壓縮後執行 `CodexUsageOverlay.exe` 即可。程式不需要 API key，也不會保存或上傳提示詞、回答或 session 內容；回報問題時請勿附上完整的 `.codex` session 檔案。

## License

[MIT](LICENSE)
