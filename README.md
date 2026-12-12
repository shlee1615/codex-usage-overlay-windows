# Codex Usage Overlay for Windows

> Unofficial community project. Not affiliated with OpenAI, Anthropic, or Google.

An always-on-top Windows overlay for **Codex, Claude Code and Google Antigravity**. Context (CTX) is shown as **used**. Account quotas are shown as **remaining**. All three services can be visible at once.

[Download for Windows](https://github.com/shlee1615/codex-usage-overlay-windows/releases/latest) · [CTX setup](docs/CTX.md#english) · [繁體中文](#中文說明) · [CTX 設定教學](docs/CTX.md#繁體中文)

## Screenshots

These are the v1.7 Windows views in English, using **sample data**. Double-click to cycle through the views.

**Expanded · 完整** — Context used, quotas remaining and local reset times.

<img src="docs/images/usage-expanded.png" width="434" alt="Expanded mode: context and quota bars with reset times for three services">

**Compact · 精簡** — Compare CTX, 5-hour and 7-day limits at a glance.

<img src="docs/images/usage-compact.png" width="478" alt="Compact mode: CTX used, 5h left and 7d left by service and quota pool">

**Minimal · 極簡** — One line of weekly quotas. G = Gemini and C/G = Claude / GPT, both under Antigravity.

<img src="docs/images/usage-minimal.png" width="667" alt="Minimal mode: weekly quotas on one line, including both Antigravity pools">

## Features

- Context-window usage for the most recently active local Codex session
- Live ChatGPT/Codex quota percentages and reset times
- Session-event fallback when live quota data is temporarily unavailable
- Claude account-wide limits and model-specific limits when reported
- Separate Antigravity quota pools, including Gemini and Claude / GPT
- Expanded, compact and one-line minimal layouts
- Interface language (Windows default, Traditional Chinese, English) and live transparency preview (0–75%)
- Adjustable interface scale from 75% to 160%
- Multi-monitor position recovery and a system-tray menu
- Per-service visibility, CLI path overrides, and manual refresh using ↻ or F5
- No telemetry and no API key required

## Requirements

- Windows 10 or Windows 11
- .NET Framework 4.x
- For each service you turn on, sign in through its local client. The overlay cannot tell whether a website or desktop app uses the same account.

| Service | Required client | Quota source | Refresh |
| --- | --- | --- | --- |
| Codex | Codex Desktop or Codex CLI | App Server, general `codex` bucket | 3 seconds |
| Claude | Claude Code CLI (`claude.exe` 2.1.273+) | Built-in `/usage`, used subtracted from 100 | 3 minutes |
| Antigravity | Antigravity CLI (`agy.exe` 1.4.8+) | Built-in `/usage`, remaining as reported | 3 minutes |

These are the CLI version checks used by the overlay. A desktop-only Claude or Antigravity installation is not enough. Each CLI must return subscription limits for `/usage`. An Antigravity “Claude / GPT” row is a Google quota, **not** part of the Claude account above it.

API-key-only Codex sessions may not expose ChatGPT subscription quota information. The overlay will still use locally available session token-count events when possible.

## Install

1. Open the [latest release](https://github.com/shlee1615/codex-usage-overlay-windows/releases/latest).
2. Under **Assets**, download `CodexUsageOverlay-windows.zip` and `SHA256SUMS.txt`. The “Source code” archives do not include the executable.
3. Compare `Get-FileHash .\CodexUsageOverlay-windows.zip -Algorithm SHA256` in PowerShell with the checksum. Extract the ZIP into a folder you control. When upgrading, close the old overlay and keep the same executable path.
4. Run `CodexUsageOverlay.exe`.

The executable is currently unsigned, so Windows SmartScreen may show an unknown-publisher warning. If you do not want to run an unsigned community binary, build it from source instead.

Only one overlay runs at a time. **Lost the window?** Run `CodexUsageOverlay.exe` again or double-click its tray icon. The existing window returns to the upper center of your primary display and remembers that position. This keeps your mode, scale and transparency. The taskbar and Alt+Tab are enabled by default (`--taskbar` remains valid). Start with `--tray-only` to hide the taskbar entry.

If a second launch cannot confirm a visible window within five seconds, it displays a warning instead of silently exiting. For a read-only check, run `.\CodexUsageOverlay.exe --diagnose | Out-String` in PowerShell. It prints only the process ID and window/display state. A region type of 1 means the window is completely clipped. The overlay checks this automatically and rebuilds invalid shapes without moving a correctly positioned window.

## Controls

In all three modes, clicking **X**, pressing Alt+F4 or choosing **Exit** opens a confirmation. **Cancel** is selected by default. Press Esc or close the prompt to keep the overlay running.

Open the sliders button to choose services, change text size or locate the two CLI executables. Unchecked services stop being queried. Use only trusted, official binaries. Double-click the overlay to switch modes. Drag it to reposition it. Hover over a quota for its source, query time and reset time in local time. A tilde (~) or “Session” marks historical Codex data. Missing values stay blank. Failed Claude or Antigravity queries are retried after 15 minutes or on manual refresh.

The mode button and double-click cycle through **Expanded → Compact → Minimal**. Settings and the right-click menu let you pick a view directly. Minimal shows weekly quotas only, not CTX or scoped Claude limits. Antigravity reports separate pools, not a shared total. Equal percentages appear once. Otherwise G = Gemini and C/G = Claude / GPT. A dash means unavailable, not zero. Hover for each pool’s reset time.

Save applies the language and mode immediately. Scale and transparency preview as you adjust them. Cancel restores the original settings. Transparency applies only to the overlay, not its settings; 0% is opaque.

## Optional Claude / Antigravity context

Account quotas need no status line. For CTX, open Settings and use the **Optional CTX** buttons. Follow the [setup and verification guide](docs/CTX.md#english) to back up and merge each CLI’s `statusLine`. CTX follows the **last interactive CLI session to report**, not desktop or web chats. Compact and Expanded show it; Minimal only shows weekly quotas.

## Privacy

The overlay processes data locally. Each enabled CLI can contact its own service using its normal sign-in:

- It scans `%USERPROFILE%\.codex\sessions\**\*.jsonl` but only parses `event_msg` entries whose payload type is `token_count`.
- It starts the locally installed `codex app-server` process and calls the documented `account/rateLimits/read` method for current account quota data.
- It does not request, store, or transmit an API key.
- It does not save prompts, responses, hidden reasoning, or session contents.
- It reads the built-in CLI quota reports without sending an inference prompt. Raw CLI output and identity fields are not displayed or saved by the overlay.
- It stores window position, mode, language, transparency, scale, enabled services and optional executable paths in `%USERPROFILE%\.codex\usage-overlay-exe.json`.
- The optional bridge keeps only a percentage and its file timestamp in `%LOCALAPPDATA%\CodexUsageOverlay\*.ctx`. It does not change either client's settings.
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

- Quota values reflect the last successful poll, not continuous measurements. The Codex session fallback can be older than the live account data.
- Absent or expired quota windows are hidden, not assumed to be full. An unknown reset time (including the Unix epoch) does not invalidate an explicitly reported percentage.
- Context usage and account quota are different metrics and may update at different times.
- Codex App Server schemas are version-specific. Releases should be tested against current Codex versions.

Provider documentation: [Codex App Server](https://learn.chatgpt.com/docs/app-server), [Claude usage reports](https://code.claude.com/docs/en/agent-sdk/typescript#sdkusagereport), [Antigravity CLI print mode](https://antigravity.google/docs/cli/headless/), [Claude status line](https://code.claude.com/docs/en/statusline), [Antigravity status line](https://antigravity.google/docs/cli/statusline).

## 中文說明

[下載 Windows 版](https://github.com/shlee1615/codex-usage-overlay-windows/releases/latest) · [三種模式的英文截圖](#screenshots) · [Claude 與 Antigravity 的 CTX 設定教學](docs/CTX.md#繁體中文)

在下載頁的 Assets 選 `CodexUsageOverlay-windows.zip`，可用 `SHA256SUMS.txt` 核對檔案。解壓縮至固定位置；升級時先關閉舊浮窗，再將新版放回原處。執行檔尚未簽章，也可自行編譯。

執行 `CodexUsageOverlay.exe` 可同時看 Codex、Claude Code、Google Antigravity 的額度。上方滑桿按鈕可選服務、指定 CLI 的位置、選擇跟隨 Windows／繁體中文／English，或預覽字型和透明度（0–75%，0% 不透明）。按「儲存」套用，按「取消」還原。

三種模式下，點 **X**、按 Alt+F4 或從系統匣選「退出」都會先詢問。預設選「取消」，按 Esc 或關閉確認框也會保留浮窗。選「退出」才會結束程式。

**找不到浮窗？** 再執行一次 `CodexUsageOverlay.exe`，或雙擊系統匣圖示。原本的浮窗會回到主螢幕上方中央並記住位置，保留顯示模式、縮放與透明度。預設可從工作列和 Alt+Tab 找到它；加上 `--tray-only` 啟動可隱藏工作列圖示。

浮窗會自動修復空白或尺寸不符的繪製區域。若再次執行後 5 秒內仍未確認原視窗已顯示，程式會提示你。可在 PowerShell 執行 `.\CodexUsageOverlay.exe --diagnose | Out-String` 檢查，僅輸出程序編號和視窗、螢幕狀態，不含帳號及用量。

雙擊浮窗本身依序切換 **完整 → 精簡 → 極簡**，也可從設定或右鍵直接選模式。極簡模式只顯示一行週剩餘額度。Antigravity 的兩個額度池相等時顯示一次，不同時並列 G（Gemini）和 C/G（Claude / GPT），不計算平均值。「—」表示沒有資料，不是 0%。

- **5h、7d 是剩餘額度**，以各家命令列程式登入的帳號為準。Claude 的模型專屬限額會另列。Antigravity 內的 Claude / GPT 屬於 Google 的額度。沒有回報的數字留白。滑鼠停在數字上可看來源與時間。
- **CTX 是已用的上下文**。Codex 使用最近有資料的本機工作階段。Claude 和 Antigravity 只查帳號額度時不需要改設定。如果也要看互動式 CLI 的 CTX，在浮窗設定中按服務名稱複製 `statusLine`，備份並合併到對應的 CLI 設定檔，再重開 CLI。請保留原有的自訂狀態列。超過 15 分鐘沒收到新資料，CTX 會隱藏。
- Codex 每 3 秒更新，另兩家額度每 3 分鐘查一次。按 ↻ 或 F5 可立即查詢。若與網站顯示不同，請核對登入帳號、額度群組和更新時間。`~` 或「紀錄」代表 Codex 暫時改用歷史資料。

浮窗沒有遙測，不需輸入 API key，不會保存或上傳提示詞、回答或工作階段內容。回報問題時請勿附上完整的工作階段或帳號檔案。

## License

[MIT](LICENSE)
