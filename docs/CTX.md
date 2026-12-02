# Claude Code & Antigravity CLI · CTX

[繁體中文](#繁體中文) · [English](#english) · [JSON](#json) · [Screenshots / 執行截圖](../README.md#screenshots)

## 繁體中文

**只看 5 小時和 7 天剩餘額度，不需要設定狀態列。** 以下步驟只用來顯示互動式 CLI 對話的上下文已用比例（CTX），看不到桌面聊天或網頁對話。

### 啟用

1. 將浮窗解壓縮到你能管理的固定資料夾，執行 `CodexUsageOverlay.exe`。在要使用的 CLI 完成登入和首次設定。
2. 按浮窗右上角的滑桿圖示，勾選服務。在「選用 CTX」下按 **Claude** 或 **Antigravity**，複製含有浮窗實際路徑的 JSON。按鈕只會複製文字，不會代改設定。
3. 備份對應的 `settings.json`。檔案已存在時，只把 `statusLine` 欄位合併到最外層的 `{ }`，和其他欄位以逗號隔開；不要覆蓋整份檔案，也不要新增重複欄位。檔案不存在時可貼上完整 JSON。兩套 CLI 請分開設定，見 [JSON 範例](#json)。
4. 儲存，重開互動式 CLI，在你信任的工作資料夾正常使用。收到第一則模型回覆後，查看底部的 `CTX …% used`。**不需要為了檢查而另外送一題。**

已有自訂狀態列？不要直接取代。讓原程式把收到的同一份 JSON 經標準輸入傳給浮窗命令，仍輸出原本的狀態列。Antigravity 的 `stack_with_default` 只保留內建狀態列，不會串接其他自訂命令。

### 核對與排查

- 等約 3 秒。精簡模式看該服務的「CTX 已用」，完整模式看「上下文」及 CLI 回報時間。極簡模式只看週額度，不顯示 CTX。
- `0%` 是 CLI 回報的比例，不等於零個 token。`—` 或沒有 CTX 欄位，代表沒有可用資料，或距上次回報已達 15 分鐘。同時開多個對話時，以該服務最後回報的為準。
- CLI 底部沒有 CTX？確認已進入互動對話、使用者設定生效、執行檔未搬移。Claude 未取得工作區信任或受組織政策限制時可能不執行命令。不要為此停用安全限制。
- 若路徑含空白，最簡單的做法是選用不含空白的固定路徑，再複製設定。若要保留路徑，請依下方的 shell 說明處理引號。
- 解除連接：還原原本的 `statusLine` 欄位，或只移除新增的欄位，再重開 CLI。

浮窗不儲存狀態列送來的原始 JSON，只在 `%LOCALAPPDATA%\CodexUsageOverlay` 留下各服務的百分比及檔案時間。設定檔及 JSON 可能含私人資訊，請勿公開。

## English

**Account quotas do not need a status line.** CTX shows the percentage of the context window used by the last interactive CLI session to report. Desktop and web chats do not feed this display.

1. Extract the app to a permanent location you control. Start `CodexUsageOverlay.exe` and finish sign-in and first-run setup in each CLI you want to use.
2. Open the sliders button, enable the service, then click **Claude** or **Antigravity** under **Optional CTX**. This copies JSON with the executable path; it does not edit your settings.
3. Back up that CLI’s settings file. If it exists, merge just the `statusLine` field into the top-level object, separated by a comma from other fields. Do not overwrite the file or duplicate a key. For a new file, use the complete object. See the separate [examples](#json) below.
4. Restart the interactive CLI in a trusted folder. After the next normal model reply, compare `CTX …% used` on the CLI with **CTX used** in Compact and **Context** in Expanded. Allow about 3 seconds. Minimal intentionally omits CTX.

Already use a custom status line? Keep it. From the existing command, pipe a copy of the input JSON to the overlay command and retain your normal output. Antigravity’s `stack_with_default` keeps the *built-in* line, not other custom commands.

- `0%` is a reported percentage, not necessarily zero tokens. A dash or a missing field means no usable report, including after 15 minutes of inactivity. If several sessions are open, the latest report wins.
- No output? Check that the interactive CLI is running, the executable has not moved and the settings are active. Workspace trust and managed policies can restrict Claude’s status line. Do not disable security controls.
- To disconnect, restore the original `statusLine` field or remove the one you added, then restart the CLI.

The overlay saves only a percentage and the file timestamp per provider in `%LOCALAPPDATA%\CodexUsageOverlay`. Do not post your raw CLI settings or status-line JSON.

## JSON

**Example location / 範例位置**: `C:\Tools\UsageOverlay\CodexUsageOverlay.exe`. Substitute the actual trusted path. / 請換成實際路徑。

### Claude Code

Settings / 設定檔：`%USERPROFILE%\.claude\settings.json`

```json
{
  "statusLine": {
    "type": "command",
    "command": "C:/Tools/UsageOverlay/CodexUsageOverlay.exe --statusline claude"
  }
}
```

Use forward slashes. If the path contains spaces, Git Bash accepts a quoted path; PowerShell without Git Bash needs `&` before the quoted path. Escape double quotes in JSON as `\"`.

路徑用 `/`。若有空白，Git Bash 可直接執行加引號的路徑；未安裝 Git Bash 而改用 PowerShell 時，請在加引號的路徑前加 `&`。JSON 裡的雙引號要寫成 `\"`。

[Claude Code status line / 官方說明](https://code.claude.com/docs/en/statusline#windows-configuration)

### Google Antigravity CLI

Settings / 設定檔：`%USERPROFILE%\.gemini\antigravity-cli\settings.json`

```json
{
  "statusLine": {
    "type": "command",
    "command": "C:\\Tools\\UsageOverlay\\CodexUsageOverlay.exe --statusline antigravity",
    "enabled": true,
    "stack_with_default": true
  }
}
```

On Windows, Antigravity uses `cmd /c`. Escape backslashes as `\\` in JSON. Quote the executable path if it contains spaces.

Windows 版使用 `cmd /c`。JSON 中的路徑分隔符號需寫成 `\\`；包含空白的執行檔路徑需加引號。

[Antigravity CLI status line / 官方說明](https://antigravity.google/docs/cli/statusline)
