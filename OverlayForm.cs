using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace CodexUsageOverlay
{
    internal sealed class Preferences
    {
        // Keep the v1.5 preference keys and mutex so existing shortcuts still work.
        public int? left, top, right;
        public bool compact, minimal;
        public string language = "auto";
        public int transparencyPercent;
        public const int MaxTransparency = 75;
        internal DisplayMode Mode
        {
            get { return minimal ? DisplayMode.Minimal : compact ? DisplayMode.Compact : DisplayMode.Full; }
            set { minimal = value == DisplayMode.Minimal; compact = value != DisplayMode.Full; }
        }

        public static double OpacityFor(int percent)
        {
            return (100 - Math.Min(MaxTransparency, Math.Max(0, percent))) / 100.0;
        }
        public int fontScalePercent = 100;
        public bool codex = true, claude = true, antigravity = true;
        public string claudeExe = "", agyExe = "";

        private static string FilePath
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex", "usage-overlay-exe.json"); }
        }

        public static Preferences Load()
        {
            try
            {
                var cfg = new JavaScriptSerializer().Deserialize<Preferences>(File.ReadAllText(FilePath, Encoding.UTF8));
                cfg.fontScalePercent = Math.Min(160, Math.Max(75, cfg.fontScalePercent));
                cfg.transparencyPercent = Math.Min(MaxTransparency, Math.Max(0, cfg.transparencyPercent));
                if (cfg.language != "en" && cfg.language != "zh-TW") cfg.language = "auto";
                if (!cfg.codex && !cfg.claude && !cfg.antigravity) cfg.codex = true;
                return cfg;
            }
            catch { return new Preferences(); }
        }

        public void Save()
        {
            string tmp = FilePath + ".tmp";
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
            File.WriteAllText(tmp, new JavaScriptSerializer().Serialize(this), new UTF8Encoding(false));
            if (File.Exists(FilePath)) File.Replace(tmp, FilePath, null);
            else File.Move(tmp, FilePath);
        }
    }

    internal sealed class OverlayForm : Form
    {
        public const string WindowTitle = "Codex Usage Overlay";
        private readonly UsageView view;
        private readonly VScrollBar scroll = new VScrollBar();
        private readonly ToolTip tips = new ToolTip();
        private readonly Timer timer = new Timer { Interval = 500 };
        private readonly NotifyIcon tray = new NotifyIcon();
        private readonly HeaderButton[] buttons;
        private readonly List<Source> sources = new List<Source>();
        private Preferences config;
        private Point dragStart;
        private int scale, lastDpi;
        private Rectangle lastArea;
        private bool moving;

        [DllImport("user32.dll")]
        private static extern uint GetDpiForWindow(IntPtr hwnd);

        public OverlayForm()
        {
            Text = AccessibleName = WindowTitle;
            FormBorderStyle = FormBorderStyle.None;
            BackColor = Dashboard.Background;
            TopMost = true;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None;
            KeyPreview = true;
            KeyDown += delegate(object o, KeyEventArgs e) { if (e.KeyCode == Keys.F5) Tick(true); };
            view = new UsageView(tips);
            Controls.Add(view);
            Controls.Add(scroll);
            scroll.ValueChanged += delegate { view.OffsetY = scroll.Value; view.Invalidate(); };
            MouseWheel += delegate(object o, MouseEventArgs e) {
                if (scroll.Visible) scroll.Value = Math.Max(0, Math.Min(scroll.Maximum - scroll.LargeChange + 1,
                    scroll.Value - Math.Sign(e.Delta) * scroll.SmallChange));
            };
            buttons = new[] {
                Button("refresh", delegate { Tick(true); }),
                Button("settings", Settings),
                Button("compact", ToggleMode),
                Button("close", Close)
            };
            view.MouseDown += delegate(object o, MouseEventArgs e) {
                if (e.Button == MouseButtons.Left) { dragStart = e.Location; moving = true; }
            };
            view.MouseMove += delegate(object o, MouseEventArgs e) {
                if (moving && e.Button == MouseButtons.Left)
                    Location = new Point(Cursor.Position.X - dragStart.X, Cursor.Position.Y - dragStart.Y);
            };
            view.MouseUp += delegate { if (moving) { moving = false; Arrange(); Save(); } };
            view.MouseCaptureChanged += delegate { if (!view.Capture) moving = false; };
            view.DoubleClick += delegate { ToggleMode(); };
            ContextMenuStrip = tray.ContextMenuStrip = new ContextMenuStrip();
            ContextMenuStrip.Opening += delegate { PopulateMenu(); };
            PopulateMenu();
            tray.Text = WindowTitle;
            tray.Icon = SystemIcons.Application;
            tray.DoubleClick += delegate { ShowHere(); };
            Load += delegate {
                config = Preferences.Load();
                if (config.left.HasValue && config.top.HasValue)
                    Location = new Point(config.left.Value, config.top.Value);
                else Location = new Point(Screen.PrimaryScreen.WorkingArea.Right - Width - 18, Screen.PrimaryScreen.WorkingArea.Top + 18);
                scale = config.fontScalePercent;
                ApplyPreferences();
                ConfigureSources();
                Arrange();
                if (config.right.HasValue) Left = config.right.Value - Width;
                else if (config.left.HasValue) Left = config.left.Value;
                Arrange();
                tray.Visible = true;
                Tick(false);
                timer.Start();
            };
            timer.Tick += delegate { Tick(false); };
            FormClosing += delegate {
                timer.Stop();
                foreach (Source source in sources) source.Dispose();
                Save();
                tray.Visible = false;
                LiveQuotaReader.Shutdown();
            };
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                timer.Dispose();
                tray.Dispose();
                tips.Dispose();
                if (ContextMenuStrip != null) ContextMenuStrip.Dispose();
            }
            base.Dispose(disposing);
        }

        private HeaderButton Button(string icon, Action action)
        {
            var button = new HeaderButton { Icon = icon };
            button.Click += delegate { action(); };
            Controls.Add(button);
            button.BringToFront();
            return button;
        }

        private void Describe(int index, string label)
        {
            buttons[index].AccessibleName = label;
            tips.SetToolTip(buttons[index], label);
        }

        private void ApplyPreferences()
        {
            Fields.Language = config.language;
            Opacity = Preferences.OpacityFor(config.transparencyPercent);
            Describe(0, Fields.T("Refresh now (F5)", "重新整理 (F5)"));
            Describe(1, Fields.T("Settings", "設定"));
            Describe(3, Fields.T("Exit", "關閉"));
        }

        private void PopulateMenu()
        {
            var items = ContextMenuStrip.Items;
            var old = items.Cast<ToolStripItem>().ToArray();
            items.Clear();
            foreach (var item in old) item.Dispose();
            items.Add(Fields.T("Show overlay", "顯示浮窗"), null, delegate { ShowHere(); });
            items.Add(Fields.T("Refresh now (F5)", "重新整理 (F5)"), null, delegate { Tick(true); });
            items.Add(new ToolStripSeparator());
            foreach (DisplayMode mode in Enum.GetValues(typeof(DisplayMode)))
            {
                DisplayMode target = mode;
                items.Add(new ToolStripMenuItem(Modes.Name(target), null, delegate { SwitchMode(target); })
                    { Checked = config != null && config.Mode == target });
            }
            items.Add(new ToolStripSeparator());
            items.Add(Fields.T("Settings", "設定"), null, delegate { Settings(); });
            items.Add(Fields.T("Exit", "關閉"), null, delegate { Close(); });
        }

        private void ConfigureSources()
        {
            var old = sources.ToList();
            sources.Clear();
            if (config.codex) Use(old, "Codex", "");
            if (config.claude) Use(old, "Claude", config.claudeExe);
            if (config.antigravity) Use(old, "Antigravity", config.agyExe);
            foreach (Source source in old)
            {
                source.Dispose();
                if (source.Name == "Codex") LiveQuotaReader.Shutdown();
            }
        }

        private void Use(List<Source> old, string name, string path)
        {
            var match = old.FirstOrDefault(s => s.Name == name && s.Exe == path);
            if (match != null) old.Remove(match);
            sources.Add(match ?? new Source(name, path));
        }

        internal int WindowDpi()
        {
            try { return Math.Max(96, (int)GetDpiForWindow(Handle)); }
            catch (EntryPointNotFoundException) { using (var g = CreateGraphics()) return (int)g.DpiX; }
        }

        private void Tick(bool refresh)
        {
            if (moving) return;
            DateTime now = DateTime.UtcNow;
            bool changed = false;
            foreach (Source source in sources) changed |= source.Tick(now, refresh);
            if (changed || lastDpi != WindowDpi() || lastArea != Screen.FromRectangle(Bounds).WorkingArea) Arrange();
        }

        private void Arrange()
        {
            lastDpi = WindowDpi();
            lastArea = Screen.FromRectangle(Bounds).WorkingArea;
            Present(sources.Select(s => s.Latest).ToArray(), config.Mode, lastDpi * scale / 9600f, lastArea);
        }

        internal void Present(Report[] reports, DisplayMode mode, float factor, Rectangle area)
        {
            Dashboard layout = Dashboard.Arrange(reports, mode, DateTime.UtcNow);
            int gutter = SystemInformation.VerticalScrollBarWidth;
            factor = Math.Min(factor, (area.Width - gutter) / (float)layout.Width);
            view.Present(layout, factor);
            int total = view.Pixels(layout.Height);
            int height = Math.Min(total, area.Height - 12);
            int width = view.Pixels(layout.Width) + (total > height ? gutter : 0);
            int left = Math.Max(area.Left, Math.Min(area.Right, Right) - width);
            int top = Math.Max(area.Top, Math.Min(area.Bottom - height, Top));
            SuspendLayout();
            bool resized = Width != width || Height != height;
            Bounds = new Rectangle(left, top, width, height);
            if (resized || Region == null)
            {
                Region old = Region;
                using (var shape = UsageView.Rounded(ClientRectangle, view.Pixels(12))) Region = new Region(shape);
                if (old != null) old.Dispose();
            }
            int header = view.Pixels(Dashboard.Header);
            view.Bounds = new Rectangle(0, 0, view.Pixels(layout.Width), height);
            scroll.Visible = total > height;
            if (total > height)
            {
                scroll.Bounds = new Rectangle(view.Width, header, gutter, height - header - view.Pixels(12));
                scroll.Maximum = total - header - 1;
                scroll.LargeChange = height - header;
                scroll.SmallChange = view.Pixels(48);
                scroll.Value = Math.Min(scroll.Value, total - height);
            }
            else scroll.Value = 0;
            DisplayMode next = Modes.Next(mode);
            string action = Modes.Name(next);
            if (buttons[2].AccessibleName != action)
            {
                buttons[2].Icon = next == DisplayMode.Full ? "expand" : next == DisplayMode.Minimal ? "minimal" : "compact";
                Describe(2, action);
                buttons[2].Invalidate();
            }
            for (int i = 0; i < buttons.Length; i++)
                buttons[i].Bounds = view.ScaleBounds(new Rectangle(layout.Width - 8 - (buttons.Length - i) * Dashboard.ActionWidth,
                    4, Dashboard.ActionWidth, 26));
            ResumeLayout();
        }

        private void ShowHere() { Show(); Arrange(); Activate(); }

        private void ToggleMode() { SwitchMode(Modes.Next(config.Mode)); }

        private void SwitchMode(DisplayMode mode)
        {
            config.Mode = mode;
            scroll.Value = 0;
            Arrange();
            Save();
        }

        private void Settings()
        {
            Point anchor = new Point(Right, Top);
            using (var dialog = new SettingsForm(config))
            {
                dialog.ShowInTaskbar = ShowInTaskbar;
                var area = Screen.FromControl(this).WorkingArea;
                dialog.Fit(WindowDpi() * Math.Max(100, scale) / 9600f, area);
                // Keep the live preview visible when there is room beside or below the overlay.
                int left = Math.Max(area.Left, Right - dialog.Width);
                int top = Math.Max(area.Top, Math.Min(Top, area.Bottom - dialog.Height));
                dialog.StartPosition = FormStartPosition.Manual;
                if (Bottom + 12 + dialog.Height <= area.Bottom) dialog.Location = new Point(left, Bottom + 12);
                else if (Left - dialog.Width - 12 >= area.Left) dialog.Location = new Point(Left - dialog.Width - 12, top);
                else if (Right + dialog.Width + 12 <= area.Right) dialog.Location = new Point(Right + 12, top);
                else if (Top - dialog.Height - 12 >= area.Top) dialog.Location = new Point(left, Top - dialog.Height - 12);
                else dialog.StartPosition = FormStartPosition.CenterParent;
                dialog.Preview += value => { scale = value; Arrange(); };
                dialog.PreviewTransparency += value => Opacity = Preferences.OpacityFor(value);
                DisplayMode mode = config.Mode;
                bool save = dialog.ShowDialog(this) == DialogResult.OK;
                scale = config.fontScalePercent;
                ApplyPreferences();
                if (mode != config.Mode) scroll.Value = 0;
                if (save) ConfigureSources();
                Location = new Point(anchor.X - Width, anchor.Y);
                Arrange();
                if (save) { Save(); Tick(false); }
            }
        }

        private void Save()
        {
            config.left = Left;
            config.right = Right;
            config.top = Top;
            try { config.Save(); }
            catch { tray.ShowBalloonTip(3000, WindowTitle, Fields.T("Can't save settings.", "無法儲存設定。"), ToolTipIcon.Warning); }
        }
    }

    internal sealed class SettingsForm : Form
    {
        public event Action<int> Preview;
        public event Action<int> PreviewTransparency;
        private const int PanelWidth = 452, PanelHeight = 469;
        private readonly NumericUpDown scale, transparency;
        private readonly TrackBar slider;
        private readonly ComboBox language, mode;
        private static readonly string[] Languages = { "auto", "zh-TW", "en" };
        private readonly CheckBox codex, claude, agy;
        private readonly TextBox claudePath, agyPath;
        private readonly Dictionary<Control, Rectangle> cells = new Dictionary<Control, Rectangle>();
        private Font face;
        private float factor;

        public SettingsForm(Preferences cfg)
        {
            SuspendLayout();
            AutoScaleMode = AutoScaleMode.None;
            Text = Fields.T("Usage overlay settings", "用量浮窗設定");
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(PanelWidth, PanelHeight);
            BackColor = Dashboard.Background;
            ForeColor = Dashboard.Ink;
            MaximizeBox = MinimizeBox = ShowInTaskbar = false;
            language = Choice(20, Fields.T("Language", "語言 / Language"), new[] {
                Fields.T("System default", "跟隨 Windows"), "繁體中文", "English"
            }, Math.Max(0, Array.IndexOf(Languages, cfg.language)));
            mode = Choice(234, Fields.T("Display mode", "顯示模式"),
                Enum.GetValues(typeof(DisplayMode)).Cast<DisplayMode>().Select(Modes.Name).ToArray(), (int)cfg.Mode);
            Caption(76, Fields.T("Text & interface · 75–160%", "字型與介面大小 · 75–160%"), 20, 300);
            scale = new NumericUpDown {
                Bounds = new Rectangle(335, 76, 96, 26), Minimum = 75, Maximum = 160,
                AccessibleName = Fields.T("Scale (%)", "字型與介面大小 (%)"),
                Increment = 5, Value = cfg.fontScalePercent, TextAlign = HorizontalAlignment.Center
            };
            scale.ValueChanged += delegate { if (Preview != null) Preview((int)scale.Value); };
            AddCell(scale);
            Caption(110, Fields.T("Transparency · 0–75%", "透明度 · 0–75%"), 20, 151);
            slider = new TrackBar { AutoSize = false, Bounds = new Rectangle(176, 108, 150, 30),
                AccessibleName = Fields.T("Transparency slider", "透明度滑桿"),
                Maximum = Preferences.MaxTransparency, SmallChange = 1, LargeChange = 5,
                TickStyle = TickStyle.None, Value = cfg.transparencyPercent };
            transparency = new NumericUpDown {
                Bounds = new Rectangle(335, 110, 96, 26), Maximum = Preferences.MaxTransparency,
                AccessibleName = Fields.T("Transparency (%)", "透明度 (%)"),
                Increment = 5, Value = cfg.transparencyPercent, TextAlign = HorizontalAlignment.Center
            };
            AddCell(slider);
            AddCell(transparency);
            slider.ValueChanged += delegate { transparency.Value = slider.Value; };
            transparency.ValueChanged += delegate {
                slider.Value = (int)transparency.Value;
                if (PreviewTransparency != null) PreviewTransparency(slider.Value);
            };
            Caption(150, Fields.T("Services to show and query", "要顯示並查詢的服務"));
            codex = Toggle("Codex", 20, cfg.codex);
            claude = Toggle("Claude", 140, cfg.claude);
            agy = Toggle("Antigravity", 262, cfg.antigravity);
            Caption(213, Fields.T("CLI locations · leave blank to auto-detect", "命令列程式位置 · 留空自動偵測"));
            claudePath = PathField("Claude", cfg.claudeExe, 246);
            agyPath = PathField("Antigravity", cfg.agyExe, 283);
            Caption(325, Fields.T("Codex every 3s. Other quotas every 3 min or F5.",
                "Codex 每 3 秒更新，其他額度每 3 分鐘查詢，也可按 F5。"));
            Caption(350, Fields.T("Optional CTX · copy a CLI statusLine setting", "選用 CTX · 複製命令列狀態列設定"));
            foreach (string service in new[] { "Claude", "Antigravity" })
            {
                string provider = service;
                var copy = MakeButton(provider, service == "Claude" ? 20 : 146, 379, 116);
                copy.Click += delegate { CopyContextSetting(provider); };
            }
            Button save = MakeButton(Fields.T("Save", "儲存"), 246, 422, 88);
            save.BackColor = Color.FromArgb(3, 106, 150);
            Button cancel = MakeButton(Fields.T("Cancel", "取消"), 344, 422, 88);
            save.Click += delegate
            {
                if (!codex.Checked && !claude.Checked && !agy.Checked)
                {
                    MessageBox.Show(this, Fields.T("Select at least one service.", "請至少選一個服務。"));
                    return;
                }
                if ((claude.Checked && !Valid(claudePath, "Claude")) ||
                    (agy.Checked && !Valid(agyPath, "Antigravity"))) return;
                cfg.codex = codex.Checked;
                cfg.claude = claude.Checked;
                cfg.antigravity = agy.Checked;
                cfg.claudeExe = claudePath.Text.Trim();
                cfg.agyExe = agyPath.Text.Trim();
                cfg.fontScalePercent = (int)scale.Value;
                cfg.language = Languages[language.SelectedIndex];
                cfg.Mode = (DisplayMode)mode.SelectedIndex;
                cfg.transparencyPercent = (int)transparency.Value;
                DialogResult = DialogResult.OK;
            };
            cancel.DialogResult = DialogResult.Cancel;
            AcceptButton = save;
            CancelButton = cancel;
            ResumeLayout(true);
            ApplyScale(1f);
            // A native Label may restore its previous size when its handle is
            // first created on another monitor. Reapply logical bounds once.
            Shown += delegate { ApplyScale(factor); };
        }

        private void AddCell(Control control)
        {
            cells.Add(control, control.Bounds);
            Controls.Add(control);
        }

        internal void Fit(float requested, Rectangle area)
        {
            ApplyScale(Math.Min(requested, Math.Min((area.Width - 32f) / PanelWidth, (area.Height - 76f) / PanelHeight)));
        }

        private int Px(int value) { return (int)Math.Round(value * factor); }

        private void ApplyScale(float value)
        {
            SuspendLayout();
            Font previous = null;
            // WinForms ignores an equal replacement font. Keep its original
            // instance alive when merely reapplying bounds after Shown.
            if (face == null || factor != value)
            {
                previous = face;
                Font = face = new Font(Fields.T("Segoe UI", "Microsoft JhengHei UI"), 14f * value, GraphicsUnit.Pixel);
            }
            factor = value;
            ClientSize = new Size(Px(PanelWidth), Px(PanelHeight));
            foreach (var cell in cells)
            {
                Rectangle b = cell.Value;
                cell.Key.Bounds = Rectangle.FromLTRB(Px(b.Left), Px(b.Top), Px(b.Right), Px(b.Bottom));
                if (cell.Key is Label) cell.Key.SendToBack();
            }
            ResumeLayout(true);
            if (previous != null) previous.Dispose();
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing && face != null) { face.Dispose(); face = null; }
        }

        private void Caption(int y, string title, int x = 20, int w = 412)
        {
            AddCell(new Label { Text = title, Bounds = new Rectangle(x, y, w, 25),
                UseMnemonic = false, TextAlign = ContentAlignment.MiddleLeft, ForeColor = Dashboard.Muted });
        }

        private ComboBox Choice(int x, string title, string[] entries, int selected)
        {
            Caption(9, title, x, 197);
            var box = new ComboBox { AccessibleName = title, Bounds = new Rectangle(x, 36, 197, 25),
                DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat };
            box.Items.AddRange(entries);
            box.SelectedIndex = selected;
            AddCell(box);
            return box;
        }

        private CheckBox Toggle(string title, int x, bool value)
        {
            var check = new CheckBox { Text = title, Checked = value, Bounds = new Rectangle(x, 179, 117, 26) };
            AddCell(check);
            return check;
        }

        private Button MakeButton(string text, int x, int y, int width)
        {
            var button = new Button { Text = text, Bounds = new Rectangle(x, y, width, 31),
                FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand, BackColor = Dashboard.Card };
            button.FlatAppearance.BorderSize = 0;
            AddCell(button);
            return button;
        }

        private TextBox PathField(string provider, string value, int y)
        {
            string file = Cli.FileName(provider);
            AddCell(new Label { Text = file, Bounds = new Rectangle(18, y + 3, 90, 26) });
            var input = new TextBox { Text = value ?? "", Bounds = new Rectangle(110, y + 3, 268, 25),
                AccessibleName = file, BackColor = Dashboard.Card, ForeColor = Dashboard.Ink, BorderStyle = BorderStyle.FixedSingle };
            AddCell(input);
            var browse = MakeButton("…", 386, y, 46);
            browse.AccessibleName = Fields.T("Locate ", "選擇 ") + file;
            browse.Click += delegate {
                using (var dialog = new OpenFileDialog { Filter = file + "|" + file, RestoreDirectory = true })
                    if (dialog.ShowDialog(this) == DialogResult.OK) input.Text = dialog.FileName;
            };
            return input;
        }

        private bool Valid(TextBox input, string provider)
        {
            if (String.IsNullOrWhiteSpace(input.Text) || Cli.ValidPath(input.Text.Trim(), provider)) return true;
            MessageBox.Show(this, Fields.T("Select a local ", "請選擇本機的 ") + Cli.FileName(provider));
            return false;
        }

        private void CopyContextSetting(string provider)
        {
            // agy uses cmd.exe. Claude uses Git Bash or, if absent, PowerShell.
            // Simple unquoted paths work in all three shells (quotes alone in
            // PowerShell produce a string instead of executing the command).
            string exe = provider == "Claude" ? Application.ExecutablePath.Replace('\\', '/') : Application.ExecutablePath;
            if (!System.Text.RegularExpressions.Regex.IsMatch(exe, @"^[\w:\\/.-]+$"))
                exe = "\"" + exe + "\"";
            var block = new Dictionary<string, object> {
                { "type", "command" }, { "command", exe + " --statusline " + provider.ToLowerInvariant() }
            };
            if (provider == "Antigravity") { block["enabled"] = true; block["stack_with_default"] = true; }
            string settings = provider == "Claude" ? "~/.claude/settings.json" : "~/.gemini/antigravity-cli/settings.json";
            try { Clipboard.SetText(new JavaScriptSerializer().Serialize(new { statusLine = block })); }
            catch { MessageBox.Show(this, Fields.T("Clipboard busy. Try again.", "剪貼簿忙碌中，請重試。")); return; }
            MessageBox.Show(this, settings + "\n\n" + Fields.T(
                "Copied. Merge the statusLine field into these CLI settings and restart the CLI. Preserve any existing custom status line. Account quotas do not need this step.",
                "已複製。將 statusLine 欄位合併到這份 CLI 設定後，重開 CLI。若已有自訂狀態列，請保留原設定。只看帳號額度可略過此步驟。"));
        }
    }
}
