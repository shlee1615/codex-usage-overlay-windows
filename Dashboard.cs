using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace CodexUsageOverlay
{
    internal enum DisplayMode { Full, Compact, Minimal }

    internal static class Modes
    {
        public static DisplayMode Next(DisplayMode mode)
        {
            return mode == DisplayMode.Full ? DisplayMode.Compact :
                mode == DisplayMode.Compact ? DisplayMode.Minimal : DisplayMode.Full;
        }

        public static string Name(DisplayMode mode)
        {
            if (mode == DisplayMode.Full) return Fields.T("Expanded", "完整模式");
            if (mode == DisplayMode.Compact) return Fields.T("Compact", "精簡模式");
            return Fields.T("Minimal · one line", "極簡模式 · 單行");
        }
    }

    internal sealed class UsageView : Control
    {
        internal Dashboard View;
        internal float Factor = 1;
        internal int OffsetY;
        private readonly ToolTip tip;
        private readonly Dictionary<int, Font> fonts = new Dictionary<int, Font>();
        private string face;

        public UsageView(ToolTip tip)
        {
            this.tip = tip;
            DoubleBuffered = true;
            SetStyle(ControlStyles.StandardDoubleClick, true);
            BackColor = Dashboard.Background;
        }

        internal int Pixels(int value) { return (int)Math.Round(value * Factor); }

        internal Rectangle ScaleBounds(Rectangle r)
        {
            return Rectangle.FromLTRB(Pixels(r.Left), Pixels(r.Top), Pixels(r.Right), Pixels(r.Bottom));
        }

        public void Present(Dashboard view, float factor)
        {
            string family = Fields.T("Segoe UI", "Microsoft JhengHei UI");
            if (factor != Factor || family != face) ClearFonts();
            face = family;
            View = view;
            Factor = factor;
            AccessibleName = String.Join(" · ", view.Marks.Where(m => m.Text != null).Select(m => m.Text));
            Invalidate();
        }

        internal Font FontFor(Dashboard.Mark m)
        {
            int key = m.Bold ? -m.FontSize : m.FontSize;
            Font font;
            if (!fonts.TryGetValue(key, out font))
            {
                fonts[key] = font = new Font(face, m.FontSize * Factor, m.Bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);
            }
            return font;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (View == null) return;
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            bool body = false;
            foreach (Dashboard.Mark m in View.Marks)
            {
                Rectangle bounds = ScaleBounds(m.Bounds);
                if (m.Bounds.Top >= Dashboard.Header)
                {
                    if (!body)
                    {
                        body = true;
                        g.SetClip(new Rectangle(0, Pixels(Dashboard.Header), Width, Height), CombineMode.Intersect);
                    }
                    bounds.Y -= OffsetY;
                    if (bounds.Bottom <= Pixels(Dashboard.Header) || bounds.Top >= Height) continue;
                }
                if (m.Text != null)
                {
                    TextFormatFlags flags = TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding |
                        TextFormatFlags.PreserveGraphicsClipping | TextFormatFlags.SingleLine |
                        TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis;
                    TextRenderer.DrawText(g, m.Text, FontFor(m), bounds, m.Color,
                        flags | (m.Right ? TextFormatFlags.Right : TextFormatFlags.Left));
                }
                else if (bounds.Width > 0 && bounds.Height > 0)
                {
                    using (var shape = Rounded(bounds, Pixels(m.Radius)))
                    using (var brush = new SolidBrush(m.Color)) g.FillPath(brush, shape);
                }
            }
        }

        internal static GraphicsPath Rounded(Rectangle b, int radius)
        {
            var path = new GraphicsPath();
            int d = Math.Min(radius * 2, Math.Min(b.Width, b.Height));
            if (d < 2) { path.AddRectangle(b); return path; }
            path.AddArc(b.Left, b.Top, d, d, 180, 90);
            path.AddArc(b.Right - d, b.Top, d, d, 270, 90);
            path.AddArc(b.Right - d, b.Bottom - d, d, d, 0, 90);
            path.AddArc(b.Left, b.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (View == null || e.Button != MouseButtons.None) return;
            Point p = e.Location;
            if (p.Y >= Pixels(Dashboard.Header)) p.Y += OffsetY;
            var item = View.Marks.FirstOrDefault(m => m.Text != null && ScaleBounds(m.Bounds).Contains(p));
            string hint = item == null ? "" : item.Tip ?? item.Text;
            if (tip.GetToolTip(this) != hint) tip.SetToolTip(this, hint);
        }

        private void ClearFonts()
        {
            foreach (Font font in fonts.Values) font.Dispose();
            fonts.Clear();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) ClearFonts();
            base.Dispose(disposing);
        }
    }

    internal sealed class HeaderButton : Button
    {
        public string Icon;

        public HeaderButton()
        {
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            FlatAppearance.MouseOverBackColor = Dashboard.Card;
            BackColor = Dashboard.Background;
            Cursor = Cursors.Hand;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TranslateTransform(Width / 2f, Height / 2f);
            g.ScaleTransform(Width / 26f, Height / 26f);
            using (Pen pen = new Pen(Dashboard.Muted, 1.6f))
            using (Brush brush = new SolidBrush(Dashboard.Muted))
            {
                pen.StartCap = pen.EndCap = LineCap.Round;
                switch (Icon)
                {
                    case "close":
                        g.DrawLine(pen, -5, -5, 5, 5);
                        g.DrawLine(pen, -5, 5, 5, -5);
                        break;
                    case "compact":
                        g.DrawLine(pen, -6, -3, 6, -3);
                        g.DrawLine(pen, -6, 3, 6, 3);
                        break;
                    case "minimal": g.DrawLine(pen, -6, 1, 6, 1); break;
                    case "expand": g.DrawRectangle(pen, -6, -5, 12, 10); break;
                    case "refresh":
                        g.DrawArc(pen, -6, -6, 12, 12, 20, 307);
                        g.DrawLine(pen, 5, -3, 1, -3);
                        g.DrawLine(pen, 5, -3, 5, -7);
                        break;
                    default:
                        for (int i = -1; i <= 1; i++)
                        {
                            g.DrawLine(pen, -7, i * 5, 7, i * 5);
                            g.FillEllipse(brush, i == 0 ? 1 : -5, i * 5 - 2, 4, 4);
                        }
                        break;
                }
            }
        }
    }

    // Logical pixels throughout. Only the painter converts to physical pixels;
    // repeated font or DPI changes never scale an already rounded rectangle.
    internal sealed class Dashboard
    {
        public static readonly Color Background = Color.FromArgb(16, 23, 37);
        public static readonly Color Card = Color.FromArgb(26, 37, 55);
        public static readonly Color Ink = Color.FromArgb(247, 249, 252);
        public static readonly Color Muted = Color.FromArgb(179, 196, 215);
        private static readonly Color Track = Color.FromArgb(53, 69, 89);
        private static readonly Color Blue = Color.FromArgb(109, 209, 248);
        private static readonly Color Amber = Color.FromArgb(255, 198, 96);
        private static readonly Color Red = Color.FromArgb(255, 136, 148);
        public const int Header = 34;
        public const int ActionWidth = 26;
        public int Width, Height;

        internal sealed class Mark
        {
            public Rectangle Bounds;
            public Color Color;
            public string Text, Tip;
            public int FontSize, Radius;
            public bool Bold, Right;
        }

        public readonly List<Mark> Marks = new List<Mark>();

        private static Color Accent(Report r)
        {
            if (r.Provider == "Claude") return Color.FromArgb(251, 168, 132);
            if (r.Provider == "Antigravity") return Color.FromArgb(187, 167, 255);
            return Color.FromArgb(61, 219, 174);
        }

        private static Color Severity(double left, Color normal)
        {
            return left <= 10 ? Red : left <= 25 ? Amber : normal;
        }

        private static string Stamp(DateTime utc)
        {
            DateTime local = utc.ToLocalTime();
            return local.ToString(local.Date == DateTime.Today ? "HH:mm" : "M/d HH:mm", Fields.Invariant);
        }

        private static string LastSeen(Report r)
        {
            return r.Provider + " · " + r.Source + " · " + r.Utc.ToLocalTime().ToString("M/d HH:mm:ss", Fields.Invariant)
                + (r.Hint == null ? "" : "\n" + r.Hint);
        }

        private static string ContextTip(Report r)
        {
            if (r.Context == null)
                return r.Provider + Fields.T(
                    " · Waiting for a CLI status line. Use a conversation in the interactive CLI. Samples expire after 15 min.",
                    " · 等待狀態列回報。請在互動式 CLI 使用對話。超過 15 分鐘未更新的 CTX 不顯示。");
            return r.Provider + Fields.T(" · Last session ", " · 最近工作階段 ")
                + Stamp(r.Context.Utc) + " · " + r.Context.Detail;
        }

        private static string QuotaTip(Report r, Quota q)
        {
            return LastSeen(r) + "\n" + q.Label + " · " + Fields.T("Resets ", "重設 ") + q.ResetLabel;
        }

        private static string Empty(Report r)
        {
            return r.Hint ?? (r.Quotas.Count == 0 ? Fields.T("Quota not reported", "未回報額度")
                                                  : Fields.T("Waiting for new quota", "等待重設後的額度"));
        }

        private void Box(int x, int y, int w, int h, Color color, int radius)
        {
            if (w > 0 && h > 0) Marks.Add(new Mark { Bounds = new Rectangle(x, y, w, h), Color = color, Radius = radius });
        }

        private void Label(int x, int y, int w, int h, string text, Color color, int size,
            bool bold = false, bool right = false, string tip = null)
        {
            Marks.Add(new Mark { Bounds = new Rectangle(x, y, w, h), Text = text, Color = color,
                                 FontSize = size, Bold = bold, Right = right, Tip = tip });
        }

        public static Dashboard Arrange(Report[] reports, DisplayMode mode, DateTime now)
        {
            var view = new Dashboard();
            if (mode == DisplayMode.Minimal) view.Strip(reports, now);
            else if (mode == DisplayMode.Compact) view.Summary(reports, now);
            else view.Details(reports, now);
            return view;
        }

        private void Strip(Report[] reports, DateTime now)
        {
            Height = Header;
            Label(11, 0, 56, Header, Fields.T("7d left", "7d 剩餘"), Muted, 12);
            int x = 67;
            foreach (Report r in reports)
            {
                var weekly = r.ValidQuotas(now).Where(q => q.Period == "7d").ToList();
                var account = weekly.FirstOrDefault(q => q.Scope == "");
                var scope = new List<Quota>();
                if (account != null) scope.Add(account);
                else if (r.Provider == "Antigravity") scope.AddRange(weekly);
                // Scoped Claude limits (e.g. Fable) and 5h limits are not weekly totals.
                string tip = LastSeen(r);
                foreach (var q in scope)
                    tip += "\n" + q.Label + " · " + Fields.Pct(q.Left) + " · " + Fields.T("Reset ", "重設 ") + q.ResetLabel;
                if (scope.Count == 0 && r.Hint == null)
                    tip += Fields.T("\nWeekly quota unavailable.", "\n未回報週額度。");
                int name = r.Provider == "Antigravity" ? 86 : r.Provider == "Claude" ? 55 : 50;
                int start = x, back = Marks.Count;
                Box(x, 4, name, Header - 8, Card, 6);
                Label(x + 8, 0, name, Header, r.Provider, Accent(r), 13, true, false, tip);
                x += name + 11;
                if (account == null && scope.Count > 0)
                {
                    var gem = scope.FirstOrDefault(q => q.Scope == "Gemini");
                    var other = scope.FirstOrDefault(q => q.Scope == "Claude / GPT");
                    if (scope.Count == 2 && gem != null && other != null && gem.Left == other.Left)
                        x = StripValue(x, gem, "", false, tip);
                    else if (scope.Count <= 2 && scope.All(q => q.Scope == "Gemini" || q.Scope == "Claude / GPT"))
                    {
                        // No shared Google total. Never average two independent quotas.
                        tip += "\nG = Gemini · C/G = Claude / GPT";
                        x = StripValue(x, gem, "G", false, tip);
                        x = StripValue(x + 7, other, "C/G", false, tip);
                    }
                    else
                    {
                        Label(x, 0, 48, Header, Fields.T("Pools", "多組"), Muted, 13, false, true, tip);
                        x += 48;
                    }
                }
                else x = StripValue(x, account, "", r.Historical, tip);
                x += 8;
                Marks[back].Bounds.Width = x - start;
                x += 4;
            }
            Width = x + ActionWidth * 4 + 8;
        }

        private int StripValue(int x, Quota q, string prefix, bool historical, string tip)
        {
            string text = (prefix == "" ? "" : prefix + " ") +
                (q == null ? "—" : (historical ? "~" : "") + Fields.Pct(q.Left));
            int w = (text.Contains(".") ? 54 : 43) + (prefix == "" ? 0 : prefix == "G" ? 16 : 33) + (historical ? 13 : 0);
            Label(x, 0, w, Header, text, q == null ? Muted : Severity(q.Left, historical ? Amber : Ink),
                13, true, true, tip);
            return x + w;
        }

        private void Details(Report[] reports, DateTime now)
        {
            Width = 434;
            Label(18, 0, 240, Header, Fields.T("Usage overview", "用量總覽"), Ink, 16, true);
            int y = Header;
            foreach (Report r in reports)
            {
                var quotas = r.ValidQuotas(now).ToList();
                int rows = quotas.Count + (r.Context == null ? 0 : 1);
                int height = 36 + rows * 39 + (quotas.Count == 0 ? 29 : 0);
                Box(8, y, Width - 16, height, Card, 9);
                Box(19, y + 10, 4, 14, Accent(r), 2);
                Label(30, y, 130, 32, r.Provider, Ink, 16, true);
                bool waiting = r.Provider != "Codex" && r.Context == null;
                if (waiting) Label(166, y, 74, 32, "CTX —", Muted, 12, false, false, ContextTip(r));
                if (quotas.Count > 0)
                {
                    int sourceLeft = waiting ? 241 : 166;
                    Label(sourceLeft, y, Width - sourceLeft - 20, 32, r.Source + " · " + Stamp(r.Utc),
                        r.Historical ? Amber : Muted, 12, false, true, LastSeen(r));
                }
                int top = y + 32;
                if (r.Context != null)
                {
                    Metric(top, Fields.T("Context", "上下文"), r.Context.Detail, r.Context.Used, true, Blue, ContextTip(r));
                    top += 39;
                }
                foreach (Quota q in quotas)
                {
                    string reset = q.ResetUtc.HasValue ? Fields.T("Reset ", "重設 ") + q.ResetLabel
                                                       : Fields.T("No reset time", "未提供重設時間");
                    Metric(top, q.Label, reset, q.Left, false, Accent(r), QuotaTip(r, q));
                    top += 39;
                }
                if (quotas.Count == 0) Label(20, top, Width - 40, 24, Empty(r), Muted, 13);
                y += height + 7;
            }
            Height = y + 2;
        }

        private void Metric(int y, string label, string detail, double value, bool used, Color accent, string tip)
        {
            double remaining = used ? 100 - value : value;
            Label(20, y, 155, 23, label, Ink, 13, false, false, tip);
            Label(178, y, 126, 23, detail, Muted, 12, false, true, tip);
            string pct = Fields.Pct(value);
            Label(308, y, Width - 328, 23,
                used ? Fields.T(pct + " used", "已用 " + pct) : Fields.T(pct + " left", "剩餘 " + pct),
                Severity(remaining, Ink), 14, true, true, tip);
            int w = Width - 40;
            Box(20, y + 27, w, 5, Track, 3);
            Box(20, y + 27, (int)Math.Round(w * value / 100), 5, Severity(remaining, accent), 3);
        }

        private void Summary(Report[] reports, DateTime now)
        {
            const int name = 126, cell = 77, row = 24;
            var all = reports.SelectMany(r => r.ValidQuotas(now)).ToList();
            if (reports.Length == 1 && all.Count > 0 && all.All(q => q.Scope == "" && (q.Period == "5h" || q.Period == "7d")))
            {
                // Keep the original unobtrusive, single-service strip.
                Report r = reports[0];
                Label(12, 0, 65, Header, r.Provider, Accent(r), 14, true, false, LastSeen(r));
                int cursor = 79;
                if (r.Context != null)
                {
                    Label(cursor, 0, 100, Header, "CTX " + Fields.Pct(r.Context.Used),
                        Severity(100 - r.Context.Used, Blue), 13, true, false, ContextTip(r));
                    cursor += 100;
                }
                foreach (Quota q in all)
                {
                    string text = (r.Historical ? "~" : "") + q.Period + " " +
                        Fields.T(Fields.Pct(q.Left) + " left", "剩 " + Fields.Pct(q.Left));
                    Label(cursor, 0, 115, Header, text, Severity(q.Left, r.Historical ? Amber : Ink),
                        13, true, false, QuotaTip(r, q));
                    cursor += 115;
                }
                Width = cursor + 4 * ActionWidth + 10;
                Height = Header;
                return;
            }
            int next = name;
            int ctx = reports.Any(r => r.Context != null) ? next : -1;
            if (ctx >= 0) next += cell;
            var cols = new Dictionary<string, int>();
            foreach (string period in new[] { "5h", "7d" })
                if (all.Any(q => q.Period == period)) { cols[period] = next; next += cell; }
            Width = Math.Max(356, next + 4 * ActionWidth + 17);
            Label(16, 0, name - 16, Header, Fields.T("Usage", "用量"), Ink, 14, true);
            if (ctx >= 0) Label(ctx, 0, cell, Header, Fields.T("CTX used", "CTX 已用"), Blue, 12, false, true,
                Fields.T("Last session. Enable a CLI status line in Settings for Claude or Antigravity.",
                    "最近工作階段的上下文。Claude 與 Antigravity 需要另外設定 CLI 狀態列。"));
            foreach (var col in cols)
                Label(col.Value, 0, cell, Header, col.Key + Fields.T(" left", " 剩餘"), Muted, 12, false, true);
            int y = Header;
            foreach (Report r in reports)
            {
                var quotas = r.ValidQuotas(now).ToList();
                int start = y;
                int background = Marks.Count;
                Box(7, y, Width - 14, row, Card, 6);
                Label(16, y, name - 16, row, r.Provider, Accent(r), 14, true);
                if (r.Context != null)
                    Label(ctx, y, cell, row, Fields.Pct(r.Context.Used), Severity(100 - r.Context.Used, Blue),
                        14, true, true, ContextTip(r));
                else if (ctx >= 0 && quotas.Count > 0 && r.Provider != "Codex")
                    Label(ctx, y, cell, row, "—", Muted, 14, false, true, ContextTip(r));
                if (quotas.Count == 0)
                {
                    int left = r.Context == null ? name : ctx + cell + 5;
                    Label(left, y, Width - 16 - left, row, Empty(r), Muted, 12, false, true, Empty(r));
                }
                else
                {
                    string stamp = (r.Historical ? "~ " : "") + Stamp(r.Utc);
                    Label(next + 4, y, Width - next - 20, row, stamp, r.Historical ? Amber : Muted, 12, false, true, LastSeen(r));
                }
                y += row;
                foreach (var group in quotas.Where(q => cols.ContainsKey(q.Period)).GroupBy(q => q.Scope))
                {
                    int line = start;
                    if (group.Key != "")
                    {
                        line = y;
                        Label(28, line, cols.Values.Min() - 28, row, group.Key, Muted, 13);
                        y += row;
                    }
                    var occupied = new HashSet<string>();
                    foreach (Quota q in group)
                    {
                        int target = line;
                        if (!occupied.Add(q.Period)) { target = y; y += row; }
                        Label(cols[q.Period], target, cell, row, Fields.Pct(q.Left), Severity(q.Left, Ink),
                            14, true, true, QuotaTip(r, q));
                    }
                }
                foreach (Quota q in quotas.Where(q => !cols.ContainsKey(q.Period)))
                {
                    Label(28, y, Width - 180, row, q.Label, Muted, 13);
                    Label(Width - 148, y, 132, row, Fields.Pct(q.Left) + Fields.T(" left", " 剩餘"),
                        Severity(q.Left, Ink), 14, true, true, QuotaTip(r, q));
                    y += row;
                }
                Marks[background].Bounds.Height = y - start;
                y += 3;
            }
            Height = y + 5;
        }
    }
}
