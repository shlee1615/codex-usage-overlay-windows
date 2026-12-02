using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace CodexUsageOverlay
{
    internal static class Fields
    {
        public static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

        public static object At(object value, params string[] path)
        {
            foreach (string key in path)
            {
                var map = value as IDictionary<string, object>;
                if (map == null || !map.TryGetValue(key, out value)) return null;
            }
            return value;
        }

        public static double? Percent(object value)
        {
            double n;
            if (Double.TryParse(Convert.ToString(value, Invariant), NumberStyles.Float, Invariant, out n)
                && n >= 0 && n <= 100) return n;
            return null;
        }

        // CLI reports may use Unix seconds, ISO timestamps, null, or the Unix epoch sentinel.
        public static DateTime? Reset(object value)
        {
            string text = Convert.ToString(value, Invariant);
            long seconds;
            DateTimeOffset date;
            if (Int64.TryParse(text, out seconds) && seconds > 0 && seconds < 253402300799L)
                date = new DateTimeOffset(1970, 1, 1, 0, 0, 0, TimeSpan.Zero).AddSeconds(seconds);
            else if (text.Length < 16 || !DateTimeOffset.TryParse(text, Invariant, DateTimeStyles.AssumeUniversal, out date))
                return null;
            return date.Year < 2000 ? (DateTime?)null : date.UtcDateTime;
        }

        public static string Pct(double percent)
        {
            return percent.ToString("0.#", Invariant) + "%";
        }

        public static string Label(string name)
        {
            return new string((name ?? "").Where(c => !Char.IsControl(c)).Take(120).ToArray()).Trim();
        }

        public static volatile string Language = "auto";

        public static string T(string en, string zh)
        {
            string lang = Language;
            if (lang == "en") return en;
            if (lang == "zh-TW") return zh;
            return CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "zh" ? zh : en;
        }
    }

    internal static class Cli
    {
        public static string WorkDir
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CodexUsageOverlay"); }
        }

        public static string FileName(string provider)
        {
            return provider == "Claude" ? "claude.exe" : "agy.exe";
        }

        public static bool ValidPath(string path, string provider)
        {
            return !String.IsNullOrEmpty(path) && Regex.IsMatch(path, @"^[A-Za-z]:[\\/]")
                && path.IndexOfAny(Path.GetInvalidPathChars()) < 0
                && String.Equals(Path.GetFileName(path), FileName(provider), StringComparison.OrdinalIgnoreCase)
                && File.Exists(path);
        }

        public static string Find(string provider, string custom)
        {
            if (!String.IsNullOrWhiteSpace(custom))
                return ValidPath(custom, provider) ? custom : null;
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var dirs = new List<string>();
            if (provider == "Claude")
            {
                dirs.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "bin"));
                dirs.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    @"npm\node_modules\@anthropic-ai\claude-code\bin"));
            }
            else dirs.Add(Path.Combine(local, @"agy\bin"));
            dirs.AddRange((Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator));
            foreach (string dir in dirs)
            {
                string candidate;
                try { candidate = Path.Combine(dir.Trim().Trim('"'), FileName(provider)); }
                catch (ArgumentException) { continue; }
                if (ValidPath(candidate, provider)) return candidate;
            }
            return null;
        }

        public static Report Query(string provider, string custom, CancellationToken token)
        {
            bool claude = provider == "Claude";
            string exe = Find(provider, custom);
            if (exe == null)
                return new Report(provider).WithHint("Select " + FileName(provider) + " in Settings.",
                    "請在設定中指定 " + FileName(provider) + "。");
            Directory.CreateDirectory(WorkDir);
            // Gate the query on versions known to handle /usage locally.
            string version = Run(exe, "--version", token).Trim();
            Version v;
            Version minimum = claude ? new Version(2, 1, 273) : new Version(1, 4, 8);
            if (!Version.TryParse(Regex.Match(version, @"\b\d+\.\d+\.\d+\b").Value, out v) || v < minimum)
                return new Report(provider).WithHint("Update CLI to " + minimum + "+", "請更新 CLI 至 " + minimum + "+");
            string data = Run(exe, claude
                ? "--safe-mode --no-session-persistence --strict-mcp-config --tools \"\" --output-format stream-json --verbose -p /usage"
                : "--print /usage --print-timeout 20s", token);
            Report report = claude ? Report.Claude(data) : Report.Antigravity(data);
            if (report.Quotas.Count == 0)
                report.WithHint("No quota reported. Check CLI sign-in and /usage.", "未回報額度，請確認 CLI 登入狀態與 /usage。");
            return report;
        }

        private static string Run(string exe, string args, CancellationToken token)
        {
            var info = new ProcessStartInfo(exe, args) {
                UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = WorkDir,
                RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8
            };
            info.EnvironmentVariables["AGY_CLI_DISABLE_AUTO_UPDATE"] = "true";
            info.EnvironmentVariables["DISABLE_AUTOUPDATER"] = "1";
            info.EnvironmentVariables["NO_COLOR"] = "1";
            using (var proc = new Process { StartInfo = info })
            {
                var output = new StringBuilder();
                var done = new TaskCompletionSource<bool>();
                proc.OutputDataReceived += delegate(object sender, DataReceivedEventArgs e)
                {
                    if (e.Data == null) done.TrySetResult(true);
                    else if (output.Length + e.Data.Length <= 1024 * 1024)
                        output.AppendLine(e.Data);
                    else done.TrySetResult(false);
                };
                proc.ErrorDataReceived += delegate { }; // Never show raw CLI output or identity fields.
                token.ThrowIfCancellationRequested();
                proc.Start();
                Action stop = delegate { try { if (!proc.HasExited) proc.Kill(); } catch { } };
                using (token.Register(stop))
                {
                    try
                    {
                        proc.StandardInput.Close();
                        proc.BeginOutputReadLine();
                        proc.BeginErrorReadLine();
                        if (!proc.WaitForExit(30000) || !done.Task.Wait(2000)) throw new TimeoutException();
                        if (proc.ExitCode != 0 || !done.Task.Result) throw new InvalidOperationException();
                        return output.ToString();
                    }
                    finally { stop(); }
                }
            }
        }
    }

    // Optional stdin adapter for both official CLI status lines. Only a
    // numeric percentage is persisted. No CLI configuration is changed.
    internal static class ContextBridge
    {
        internal static double? Parse(string line)
        {
            object context = Fields.At(new JavaScriptSerializer().DeserializeObject(line), "context_window");
            double? used = Fields.Percent(Fields.At(context, "used_percentage"));
            object current = Fields.At(context, "current_usage");
            if (!used.HasValue || current == null || Convert.ToInt64(Fields.At(context, "context_window_size")) <= 0)
                return null;
            foreach (string key in new[] { "input_tokens", "output_tokens", "cache_creation_input_tokens", "cache_read_input_tokens" })
                if (Convert.ToInt64(Fields.At(current, key)) > 0) return used;
            return null; // Empty/compacted session, not a measured percentage.
        }

        public static void Run(string provider)
        {
            provider = provider.ToLowerInvariant();
            if (provider != "claude" && provider != "antigravity") return;
            try
            {
                string input;
                using (var reader = new StreamReader(Console.OpenStandardInput(), Encoding.UTF8))
                    input = reader.ReadToEnd();
                double? used = Parse(input);
                Console.WriteLine("CTX " + (used.HasValue ? Fields.Pct(used.Value) + " used" : "--"));
                WriteSample(Path.Combine(Cli.WorkDir, provider + ".ctx"), used);
            }
            catch { } // A failed status line must not interrupt the CLI.
        }

        internal static void WriteSample(string file, double? used)
        {
            string dir = Path.GetDirectoryName(file);
            Directory.CreateDirectory(dir);
            string tmp = Path.Combine(dir, Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                File.WriteAllText(tmp, used.HasValue ? used.Value.ToString("R", Fields.Invariant) : "");
                if (File.Exists(file)) File.Replace(tmp, file, null);
                else File.Move(tmp, file);
            }
            finally { File.Delete(tmp); }
        }

        public static ContextSample Read(string provider, DateTime now)
        {
            return ReadSample(Path.Combine(Cli.WorkDir, provider.ToLowerInvariant() + ".ctx"), now);
        }

        internal static ContextSample ReadSample(string path, DateTime now)
        {
            try
            {
                var file = new FileInfo(path);
                if (!file.Exists || file.Length > 32) return null;
                DateTime seen = file.LastWriteTimeUtc;
                if (seen > now || now - seen >= TimeSpan.FromMinutes(15)) return null;
                double? value = Fields.Percent(File.ReadAllText(file.FullName));
                if (value.HasValue) return new ContextSample {
                    Used = value.Value, Utc = seen,
                    Detail = "CLI · " + seen.ToLocalTime().ToString("HH:mm", Fields.Invariant)
                };
            }
            catch { }
            return null;
        }
    }

    // Each source has a separate worker and clock. A failed or slow CLI
    // cannot block the UI or another account. A failed query clears the row.
    internal sealed class Source : IDisposable
    {
        public readonly string Name;
        public readonly string Exe;
        private readonly CancellationTokenSource cancel = new CancellationTokenSource();
        private Task<Report> pending;
        private DateTime next, nextContext;
        public Report Latest { get; private set; }

        public Source(string name, string path)
        {
            Name = name;
            Exe = path;
            Latest = new Report(name).WithHint("Checking…", "查詢中…");
        }

        public bool Tick(DateTime now, bool refresh)
        {
            bool codex = Name == "Codex";
            bool updated = false;
            if (pending != null && pending.IsCompleted)
            {
                Latest = pending.Result;
                pending = null;
                updated = true;
                if (!codex)
                {
                    next = Latest.Utc.AddMinutes(Latest.Quotas.Count == 0 ? 15 : 3);
                    foreach (Quota q in Latest.ValidQuotas(now))
                        if (q.ResetUtc < next && q.ResetUtc > now.AddSeconds(1)) next = q.ResetUtc.Value;
                }
            }
            if (!codex && (updated || now >= nextContext))
            {
                Latest.Context = ContextBridge.Read(Name, now);
                nextContext = now.AddSeconds(3);
                updated = true;
            }
            if ((refresh || now >= next) && pending == null)
            {
                next = now.AddSeconds(3);
                if (!codex && now - Latest.Utc > TimeSpan.FromMinutes(5))
                {
                    Latest = new Report(Name) { Context = Latest.Context }.WithHint("Checking…", "查詢中…");
                    updated = true;
                }
                pending = Task.Factory.StartNew(delegate {
                    try
                    {
                        return codex ? Report.FromCodex(UsageReader.ReadLatest(cancel.Token)) : Cli.Query(Name, Exe, cancel.Token);
                    }
                    catch (TimeoutException)
                    {
                        return new Report(Name).WithHint("Timed out. Refresh to retry.", "查詢逾時，可按重新整理。");
                    }
                    catch
                    {
                        return new Report(Name).WithHint("Check CLI sign-in, then refresh.", "查詢失敗，請確認登入後重新整理。");
                    }
                });
            }
            return updated;
        }

        public void Dispose()
        {
            cancel.Cancel();
            if (pending == null) cancel.Dispose();
            else pending.ContinueWith(t => cancel.Dispose());
        }
    }

    internal sealed class Quota
    {
        public string Period, Scope;
        public double Left;
        public DateTime? ResetUtc;

        public Quota(string period, string scope, double left, DateTime? reset)
        {
            Period = period;
            Scope = scope;
            Left = left;
            ResetUtc = reset;
        }

        public string Label { get { return Scope == "" ? Period : Period + " · " + Scope; } }
        public string ResetLabel
        {
            get { return ResetUtc.HasValue ? ResetUtc.Value.ToLocalTime().ToString("M/d HH:mm", Fields.Invariant)
                                           : Fields.T("Not reported", "未提供"); }
        }
    }

    internal sealed class ContextSample
    {
        public double Used;
        public string Detail;
        public DateTime Utc;
    }

    internal sealed class Report
    {
        public readonly string Provider;
        public readonly List<Quota> Quotas = new List<Quota>();
        public ContextSample Context;
        private string plan, hintEn, hintZh;
        public string Hint { get { return Fields.T(hintEn, hintZh); } }
        public string Source
        {
            get { return Provider != "Codex" ? "/usage" : plan +
                (Historical ? Fields.T("Session", "紀錄") : Fields.T("Live", "即時")); }
        }
        public DateTime Utc = DateTime.UtcNow;
        public bool Historical;

        public Report(string provider) { Provider = provider; }

        public Report WithHint(string en, string zh)
        {
            hintEn = en;
            hintZh = zh;
            return this;
        }

        public IEnumerable<Quota> ValidQuotas(DateTime now)
        {
            return Quotas.Where(q => q.ResetUtc == null || q.ResetUtc > now);
        }

        public static Report FromCodex(UsageSnapshot data)
        {
            bool live = data.QuotaSource == "Live Codex";
            var report = new Report("Codex") {
                Historical = !live,
                plan = String.IsNullOrEmpty(data.Plan) || data.Plan == "UNKNOWN" ? "" : data.Plan + " · ",
                Utc = data.QuotaEventTime.ToUniversalTime()
            };
            if (data.ContextWindow > 0)
                report.Context = new ContextSample { Used = data.ContextPercent, Detail = data.ContextText, Utc = data.EventTime.ToUniversalTime() };
            if (data.PrimaryAvailable)
                report.Quotas.Add(new Quota(Period(data.PrimaryLabel), "", data.PrimaryRemaining, data.PrimaryReset));
            if (data.SecondaryAvailable)
                report.Quotas.Add(new Quota(Period(data.SecondaryLabel), "", data.SecondaryRemaining, data.SecondaryReset));
            if (!live) report.WithHint("Live quota unavailable. Check Codex sign-in.", "未取得即時額度，請確認 Codex 登入狀態。");
            return report;
        }

        private static string Period(string codexLabel)
        {
            if (codexLabel == "5-hour quota") return "5h";
            if (codexLabel == "7-day quota") return "7d";
            return codexLabel;
        }

        // Only the built-in /usage report is relevant. Its "session" is the
        // one-off query itself, never the user's active conversation.
        public static Report Claude(string output)
        {
            var report = new Report("Claude");
            var json = new JavaScriptSerializer();
            foreach (string line in output.Split('\n'))
            {
                if (!line.Contains("\"usage_report\"")) continue;
                object record;
                try { record = json.DeserializeObject(line); }
                catch (ArgumentException) { continue; }
                if ((string)Fields.At(record, "type") != "assistant") continue;
                var limits = Fields.At(record, "usage_report", "rate_limits", "limits") as object[];
                if (limits == null) continue;
                foreach (object limit in limits)
                {
                    double? used = Fields.Percent(Fields.At(limit, "percent"));
                    string kind = Fields.Label(Fields.At(limit, "kind") as string);
                    if (!used.HasValue || kind == "") continue;
                    string model = Fields.Label(Fields.At(limit, "scope", "model", "display_name") as string);
                    string surface = Fields.Label(Fields.At(limit, "scope", "surface", "display_name") as string);
                    string scope = model == "" ? surface : surface == "" ? model : model + " / " + surface;
                    if (kind == "weekly_scoped" && scope == "") scope = Fields.T("Scoped", "專屬");
                    string period = kind == "session" ? "5h" : kind == "weekly_all" || kind == "weekly_scoped" ? "7d" : kind;
                    report.Quotas.Add(new Quota(period, scope, 100 - used.Value, Fields.Reset(Fields.At(limit, "resets_at"))));
                }
                break;
            }
            return report;
        }

        // agy --print /usage returns TSV with *remaining* percentages. Never
        // attribute "Claude and GPT models" in this report to Anthropic.
        public static Report Antigravity(string output)
        {
            var report = new Report("Antigravity");
            foreach (string line in output.Split('\n'))
            {
                string[] cols = line.Trim().Split('\t');
                if (cols.Length < 3) continue;
                string scope = Fields.Label(cols[0]);
                string label = Fields.Label(cols[1]);
                string amount = cols[2].Trim();
                if (scope == "" || !label.EndsWith(" Remaining", StringComparison.OrdinalIgnoreCase)
                    || !amount.EndsWith("%", StringComparison.Ordinal)) continue;
                double? left = Fields.Percent(amount.Substring(0, amount.Length - 1));
                if (!left.HasValue) continue;
                if (String.Equals(scope, "Gemini Models", StringComparison.OrdinalIgnoreCase)) scope = "Gemini";
                else if (String.Equals(scope, "Claude and GPT models", StringComparison.OrdinalIgnoreCase)) scope = "Claude / GPT";
                string period = label.Substring(0, label.Length - " Remaining".Length);
                if (String.Equals(period, "Weekly Limit", StringComparison.OrdinalIgnoreCase)) period = "7d";
                else if (String.Equals(period, "Five Hour Limit", StringComparison.OrdinalIgnoreCase)) period = "5h";
                report.Quotas.Add(new Quota(period, scope, left.Value, Fields.Reset(cols.Length > 3 ? cols[3].Trim() : "")));
            }
            return report;
        }
    }
}
