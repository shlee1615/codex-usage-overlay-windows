using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

[assembly: AssemblyTitle("Codex Usage Overlay")]
[assembly: AssemblyDescription("Unofficial local Codex context and quota overlay")]
[assembly: AssemblyCompany("Codex Usage Overlay contributors")]
[assembly: AssemblyProduct("Codex Usage Overlay")]
[assembly: AssemblyVersion("1.5.0.0")]
[assembly: AssemblyFileVersion("1.5.0.0")]

namespace CodexUsageOverlay
{
    internal static class Program
    {
        private const string MutexName = "Local\\CodexUsageOverlayExe-v1";

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr FindWindow(string className, string windowName);

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr window);

        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr window, int command);

        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        [STAThread]
        private static void Main()
        {
            try { SetProcessDPIAware(); }
            catch { }
            bool createdNew;
            using (Mutex mutex = new Mutex(true, MutexName, out createdNew))
            {
                if (!createdNew)
                {
                    IntPtr existing = FindWindow(null, OverlayForm.WindowTitle);
                    if (existing != IntPtr.Zero)
                    {
                        ShowWindow(existing, 5);
                        SetForegroundWindow(existing);
                    }
                    return;
                }

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new OverlayForm());
            }
        }
    }

    internal sealed class UsageSnapshot
    {
        public double ContextPercent;
        public long ContextTokens;
        public long ContextWindow;
        public string ContextText;
        public bool PrimaryAvailable;
        public string PrimaryLabel;
        public double PrimaryRemaining;
        public string PrimaryReset;
        public bool SecondaryAvailable;
        public string SecondaryLabel;
        public double SecondaryRemaining;
        public string SecondaryReset;
        public string Plan;
        public DateTime EventTime;
        public DateTime QuotaEventTime;
        public string SessionFile;
        public string QuotaSource;
    }

    internal sealed class LiveQuotaSnapshot
    {
        public bool PrimaryAvailable;
        public string PrimaryLabel;
        public double PrimaryRemaining;
        public string PrimaryReset;
        public bool SecondaryAvailable;
        public string SecondaryLabel;
        public double SecondaryRemaining;
        public string SecondaryReset;
        public string Plan;
        public DateTime ReadTime;
    }

    internal static class LiveQuotaReader
    {
        private const int InitializeRequestId = 1;
        private static readonly object Sync = new object();
        private static readonly JavaScriptSerializer Json = new JavaScriptSerializer();
        private static readonly TimeSpan LiveDataMaxAge = TimeSpan.FromSeconds(30);
        private static Process server;
        private static StreamWriter input;
        private static bool starting;
        private static bool initialized;
        private static int nextRequestId = 2;
        private static DateTime lastRequestUtc = DateTime.MinValue;
        private static DateTime nextStartUtc = DateTime.MinValue;
        private static LiveQuotaSnapshot latest;
        private static string lastError;
        private static string protocolState = "Not started";

        public static bool TryGetLatest(out LiveQuotaSnapshot snapshot)
        {
            EnsureStarted();
            lock (Sync)
            {
                if (initialized && DateTime.UtcNow - lastRequestUtc >= TimeSpan.FromSeconds(3))
                {
                    try { SendRateLimitRequestLocked(); }
                    catch (Exception error)
                    {
                        initialized = false;
                        lastError = ShortError(error);
                        try { if (server != null && !server.HasExited) server.Kill(); }
                        catch { }
                    }
                }

                if (initialized && server != null && latest != null && DateTime.Now - latest.ReadTime <= LiveDataMaxAge)
                {
                    snapshot = latest;
                    return true;
                }
            }
            snapshot = null;
            return false;
        }

        public static string Status
        {
            get
            {
                lock (Sync)
                {
                    if (initialized && server != null && latest != null && DateTime.Now - latest.ReadTime <= LiveDataMaxAge)
                        return "Live Codex account quota";
                    if (!String.IsNullOrEmpty(lastError)) return "Live quota unavailable: " + lastError;
                    return starting ? "Connecting to live Codex quota..." : "Waiting for live Codex quota: " + protocolState;
                }
            }
        }

        private static void EnsureStarted()
        {
            lock (Sync)
            {
                if (server != null)
                {
                    try { if (!server.HasExited) return; }
                    catch { }
                    server = null;
                    input = null;
                    initialized = false;
                }
                if (starting || DateTime.UtcNow < nextStartUtc) return;
                starting = true;
            }
            ThreadPool.QueueUserWorkItem(delegate { StartServer(); });
        }

        private static void StartServer()
        {
            Process process = null;
            try
            {
                string executable = FindCodexExecutable();
                ProcessStartInfo info = new ProcessStartInfo
                {
                    FileName = executable,
                    Arguments = "app-server",
                    WorkingDirectory = Path.GetDirectoryName(executable),
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardInput = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    StandardOutputEncoding = Encoding.UTF8,
                    StandardErrorEncoding = Encoding.UTF8
                };
                process = new Process { StartInfo = info, EnableRaisingEvents = true };
                process.ErrorDataReceived += delegate { };
                if (!process.Start()) throw new InvalidOperationException("Codex app-server did not start.");
                process.BeginErrorReadLine();

                lock (Sync)
                {
                    server = process;
                    input = process.StandardInput;
                    input.AutoFlush = true;
                    initialized = false;
                    starting = false;
                    lastError = null;
                    protocolState = "Initialize request sent";
                    WriteLineLocked("{\"method\":\"initialize\",\"id\":" + InitializeRequestId + ",\"params\":{\"clientInfo\":{\"name\":\"codex-usage-overlay\",\"title\":\"Codex Usage Overlay\",\"version\":\"1.5.0\"},\"capabilities\":{\"experimentalApi\":true}}}");
                }

                Thread reader = new Thread(new ThreadStart(delegate { ReadLoop(process); }));
                reader.IsBackground = true;
                reader.Name = "Codex usage live quota reader";
                reader.Start();
            }
            catch (Exception error)
            {
                if (process != null)
                {
                    try { if (!process.HasExited) process.Kill(); }
                    catch { }
                    try { process.Dispose(); }
                    catch { }
                }
                lock (Sync)
                {
                    if (ReferenceEquals(server, process)) server = null;
                    input = null;
                    initialized = false;
                    starting = false;
                    lastError = ShortError(error);
                    nextStartUtc = DateTime.UtcNow.AddSeconds(15);
                }
            }
        }

        private static void ReadLoop(Process process)
        {
            try
            {
                string line;
                while ((line = process.StandardOutput.ReadLine()) != null)
                {
                    lock (Sync) { protocolState = "App-server output received"; }
                    if (line.IndexOf("\"id\":" + InitializeRequestId.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal) >= 0 &&
                        line.IndexOf("\"result\":", StringComparison.Ordinal) >= 0)
                    {
                        lock (Sync)
                        {
                            if (!ReferenceEquals(server, process)) continue;
                            initialized = true;
                            protocolState = "Initialized";
                            WriteLineLocked("{\"method\":\"initialized\"}");
                            SendRateLimitRequestLocked();
                        }
                        continue;
                    }

                    LiveQuotaSnapshot parsed = ParseRateLimitResponse(line);
                    if (parsed != null)
                    {
                        lock (Sync)
                        {
                            if (!ReferenceEquals(server, process)) continue;
                            latest = parsed;
                            lastError = null;
                        }
                    }
                }
            }
            catch (Exception error)
            {
                lock (Sync) { lastError = ShortError(error); }
            }
            finally
            {
                lock (Sync)
                {
                    if (ReferenceEquals(server, process))
                    {
                        server = null;
                        input = null;
                        initialized = false;
                        nextStartUtc = DateTime.UtcNow.AddSeconds(10);
                    }
                }
                try { process.Dispose(); }
                catch { }
            }
        }

        private static LiveQuotaSnapshot ParseRateLimitResponse(string line)
        {
            IDictionary<string, object> message;
            try { message = Json.DeserializeObject(line) as IDictionary<string, object>; }
            catch { return null; }
            IDictionary<string, object> result = Map(Get(message, "result"));
            if (result == null) return null;

            IDictionary<string, object> general = null;
            IDictionary<string, object> byLimitId = Map(Get(result, "rateLimitsByLimitId"));
            if (byLimitId != null) general = Map(Get(byLimitId, "codex"));
            if (general == null) general = Map(Get(result, "rateLimits"));
            if (general == null) return null;

            string limitId = StringValue(Get(general, "limitId"));
            if (!String.IsNullOrEmpty(limitId) && !String.Equals(limitId, "codex", StringComparison.OrdinalIgnoreCase))
                return null;

            IDictionary<string, object> primary = Map(Get(general, "primary"));
            IDictionary<string, object> secondary = Map(Get(general, "secondary"));
            return new LiveQuotaSnapshot
            {
                PrimaryAvailable = primary != null,
                PrimaryLabel = WindowLabel(primary, "Primary quota"),
                PrimaryRemaining = Remaining(primary),
                PrimaryReset = ResetTime(primary),
                SecondaryAvailable = secondary != null,
                SecondaryLabel = WindowLabel(secondary, "Additional quota"),
                SecondaryRemaining = Remaining(secondary),
                SecondaryReset = ResetTime(secondary),
                Plan = Get(general, "planType") == null ? "UNKNOWN" : StringValue(Get(general, "planType")).ToUpperInvariant(),
                ReadTime = DateTime.Now
            };
        }

        private static string FindCodexExecutable()
        {
            string configured = Environment.GetEnvironmentVariable("CODEX_USAGE_OVERLAY_CODEX_EXE");
            if (!String.IsNullOrEmpty(configured) && File.Exists(configured)) return Path.GetFullPath(configured);

            string bin = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OpenAI", "Codex", "bin");
            List<string> candidates = new List<string>();
            if (Directory.Exists(bin))
            {
                try { candidates.AddRange(Directory.GetFiles(bin, "codex.exe", SearchOption.AllDirectories)); }
                catch { }
            }
            candidates.Sort(delegate(string left, string right)
            {
                try { return File.GetLastWriteTimeUtc(right).CompareTo(File.GetLastWriteTimeUtc(left)); }
                catch { return 0; }
            });
            foreach (string candidate in candidates)
            {
                if (File.Exists(candidate)) return candidate;
            }

            string path = Environment.GetEnvironmentVariable("PATH") ?? String.Empty;
            foreach (string directory in path.Split(Path.PathSeparator))
            {
                if (String.IsNullOrWhiteSpace(directory)) continue;
                try
                {
                    string candidate = Path.Combine(directory.Trim(), "codex.exe");
                    if (File.Exists(candidate)) return candidate;
                }
                catch { }
            }
            throw new FileNotFoundException("Codex executable was not found.");
        }

        private static void SendRateLimitRequestLocked()
        {
            int id = nextRequestId++;
            WriteLineLocked("{\"method\":\"account/rateLimits/read\",\"id\":" + id.ToString(CultureInfo.InvariantCulture) + ",\"params\":null}");
            lastRequestUtc = DateTime.UtcNow;
        }

        private static void WriteLineLocked(string value)
        {
            if (input == null) throw new InvalidOperationException("Codex app-server input is unavailable.");
            input.WriteLine(value);
        }

        public static void Shutdown()
        {
            Process process;
            lock (Sync)
            {
                process = server;
                server = null;
                initialized = false;
                try { if (input != null) input.Close(); }
                catch { }
                input = null;
            }
            if (process == null) return;
            try
            {
                if (!process.WaitForExit(750)) process.Kill();
            }
            catch { }
            try { process.Dispose(); }
            catch { }
        }

        private static IDictionary<string, object> Map(object value) { return value as IDictionary<string, object>; }
        private static object Get(IDictionary<string, object> map, string key)
        {
            object value;
            return map != null && map.TryGetValue(key, out value) ? value : null;
        }
        private static string StringValue(object value) { return value == null ? null : Convert.ToString(value, CultureInfo.InvariantCulture); }
        private static double DoubleValue(object value) { double result; return value != null && Double.TryParse(StringValue(value), NumberStyles.Any, CultureInfo.InvariantCulture, out result) ? result : 0.0; }
        private static double Remaining(IDictionary<string, object> window) { return Math.Max(0.0, Math.Min(100.0, 100.0 - DoubleValue(Get(window, "usedPercent")))); }
        private static string WindowLabel(IDictionary<string, object> window, string fallback) { return UsageReader.WindowLabelForMinutes(Get(window, "windowDurationMins"), fallback); }
        private static string ResetTime(IDictionary<string, object> window) { return UsageReader.ResetTimeForSeconds(Get(window, "resetsAt")); }
        private static string ShortError(Exception error)
        {
            string text = error == null ? "unknown error" : error.Message;
            if (String.IsNullOrWhiteSpace(text)) text = error == null ? "unknown error" : error.GetType().Name;
            return text.Length <= 180 ? text : text.Substring(0, 180);
        }
    }

    internal static class UsageReader
    {
        private const int RecentSessionScanLimit = 24;
        private static readonly JavaScriptSerializer Json = new JavaScriptSerializer();
        private static readonly Dictionary<string, CachedSessionEvents> EventCache = new Dictionary<string, CachedSessionEvents>(StringComparer.OrdinalIgnoreCase);

        private sealed class CachedSessionEvents
        {
            public DateTime WriteTimeUtc;
            public long Length;
            public IDictionary<string, object> LastTokenEvent;
            public IDictionary<string, object> LastGeneralQuotaEvent;
        }

        public static UsageSnapshot ReadLatest()
        {
            string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex", "sessions");
            UsageSnapshot result = ReadLatestFromRoot(root);
            LiveQuotaSnapshot live;
            if (LiveQuotaReader.TryGetLatest(out live)) ApplyLiveQuota(result, live);
            return result;
        }

        private static void ApplyLiveQuota(UsageSnapshot result, LiveQuotaSnapshot live)
        {
            result.PrimaryAvailable = live.PrimaryAvailable;
            result.PrimaryLabel = live.PrimaryLabel;
            result.PrimaryRemaining = live.PrimaryRemaining;
            result.PrimaryReset = live.PrimaryReset;
            result.SecondaryAvailable = live.SecondaryAvailable;
            result.SecondaryLabel = live.SecondaryLabel;
            result.SecondaryRemaining = live.SecondaryRemaining;
            result.SecondaryReset = live.SecondaryReset;
            result.Plan = live.Plan;
            result.QuotaEventTime = live.ReadTime;
            result.QuotaSource = "Live Codex";
        }

        private static UsageSnapshot ReadLatestFromRoot(string root)
        {
            if (!Directory.Exists(root)) throw new InvalidOperationException("No Codex session folder found.");

            List<KeyValuePair<string, DateTime>> files = new List<KeyValuePair<string, DateTime>>();
            foreach (string file in Directory.EnumerateFiles(root, "*.jsonl", SearchOption.AllDirectories))
            {
                DateTime write;
                try { write = File.GetLastWriteTimeUtc(file); }
                catch { continue; }
                files.Add(new KeyValuePair<string, DateTime>(file, write));
            }
            files.Sort(delegate(KeyValuePair<string, DateTime> left, KeyValuePair<string, DateTime> right)
            {
                return right.Value.CompareTo(left.Value);
            });
            if (files.Count == 0) throw new InvalidOperationException("No Codex session file found.");

            IDictionary<string, object> contextEvent = null;
            DateTimeOffset contextEventTime = DateTimeOffset.MinValue;
            string contextFile = null;
            IDictionary<string, object> quotaEvent = null;
            DateTimeOffset quotaEventTime = DateTimeOffset.MinValue;

            int recentCount = Math.Min(RecentSessionScanLimit, files.Count);
            for (int index = 0; index < recentCount; index++)
            {
                KeyValuePair<string, DateTime> file = files[index];
                CachedSessionEvents events = ReadCachedSessionEvents(file.Key, file.Value);
                DateTimeOffset candidateTime;
                if (events.LastTokenEvent != null)
                {
                    candidateTime = EventTimestamp(events.LastTokenEvent, file.Value);
                    if (contextEvent == null || candidateTime > contextEventTime)
                    {
                        contextEvent = events.LastTokenEvent;
                        contextEventTime = candidateTime;
                        contextFile = file.Key;
                    }
                }
                if (events.LastGeneralQuotaEvent != null)
                {
                    candidateTime = EventTimestamp(events.LastGeneralQuotaEvent, file.Value);
                    if (quotaEvent == null || candidateTime > quotaEventTime)
                    {
                        quotaEvent = events.LastGeneralQuotaEvent;
                        quotaEventTime = candidateTime;
                    }
                }
            }

            if (contextEvent == null || quotaEvent == null)
            {
                for (int index = recentCount; index < files.Count; index++)
                {
                    KeyValuePair<string, DateTime> file = files[index];
                    CachedSessionEvents events = ReadCachedSessionEvents(file.Key, file.Value);
                    if (contextEvent == null && events.LastTokenEvent != null)
                    {
                        contextEvent = events.LastTokenEvent;
                        contextEventTime = EventTimestamp(contextEvent, file.Value);
                        contextFile = file.Key;
                    }
                    if (quotaEvent == null && events.LastGeneralQuotaEvent != null)
                    {
                        quotaEvent = events.LastGeneralQuotaEvent;
                        quotaEventTime = EventTimestamp(quotaEvent, file.Value);
                    }
                    if (contextEvent != null && quotaEvent != null) break;
                }
            }
            if (contextEvent == null) throw new InvalidOperationException("No token_count event found in Codex sessions.");
            if (quotaEvent == null)
            {
                quotaEvent = contextEvent;
                quotaEventTime = contextEventTime;
            }

            IDictionary<string, object> contextPayload = Map(Get(contextEvent, "payload"));
            IDictionary<string, object> info = Map(Get(contextPayload, "info"));
            IDictionary<string, object> last = Map(Get(info, "last_token_usage"));
            long window = Long(Get(info, "model_context_window"));
            long contextTokens = last == null ? 0L : Long(Get(last, "total_tokens"));
            double contextPercent = window > 0 ? Clamp(100.0 * contextTokens / window) : 0.0;

            IDictionary<string, object> quotaPayload = Map(Get(quotaEvent, "payload"));
            IDictionary<string, object> rate = Map(Get(quotaPayload, "rate_limits"));
            IDictionary<string, object> primary = rate == null ? null : Map(Get(rate, "primary"));
            IDictionary<string, object> secondary = rate == null ? null : Map(Get(rate, "secondary"));

            DateTime eventTime = contextEventTime == DateTimeOffset.MinValue ? DateTime.Now : contextEventTime.ToLocalTime().DateTime;
            DateTime quotaTime = quotaEventTime == DateTimeOffset.MinValue ? eventTime : quotaEventTime.ToLocalTime().DateTime;

            return new UsageSnapshot
            {
                ContextPercent = Math.Round(contextPercent, 1),
                ContextTokens = contextTokens,
                ContextWindow = window,
                ContextText = FormatTokens(contextTokens) + " / " + FormatTokens(window),
                PrimaryAvailable = primary != null,
                PrimaryLabel = WindowLabel(primary == null ? null : Get(primary, "window_minutes"), "Primary quota"),
                PrimaryRemaining = Clamp(100.0 - (primary == null ? 0.0 : Double(Get(primary, "used_percent")))),
                PrimaryReset = ResetTime(primary == null ? null : Get(primary, "resets_at")),
                SecondaryAvailable = secondary != null,
                SecondaryLabel = WindowLabel(secondary == null ? null : Get(secondary, "window_minutes"), "Additional quota"),
                SecondaryRemaining = Clamp(100.0 - (secondary == null ? 0.0 : Double(Get(secondary, "used_percent")))),
                SecondaryReset = ResetTime(secondary == null ? null : Get(secondary, "resets_at")),
                Plan = rate == null || Get(rate, "plan_type") == null ? "UNKNOWN" : Convert.ToString(Get(rate, "plan_type"), CultureInfo.InvariantCulture).ToUpperInvariant(),
                EventTime = eventTime,
                QuotaEventTime = quotaTime,
                SessionFile = Path.GetFileName(contextFile),
                QuotaSource = "Session fallback"
            };
        }

        private static CachedSessionEvents ReadCachedSessionEvents(string path, DateTime writeTimeUtc)
        {
            long length;
            try { length = new FileInfo(path).Length; }
            catch { length = -1L; }

            CachedSessionEvents cached;
            if (EventCache.TryGetValue(path, out cached) && cached.WriteTimeUtc == writeTimeUtc && cached.Length == length)
                return cached;

            cached = ReadSessionEvents(path);
            cached.WriteTimeUtc = writeTimeUtc;
            cached.Length = length;
            EventCache[path] = cached;
            return cached;
        }

        private static CachedSessionEvents ReadSessionEvents(string path)
        {
            CachedSessionEvents result = new CachedSessionEvents();
            string text;
            using (FileStream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                int count = (int)Math.Min(stream.Length, 4L * 1024L * 1024L);
                if (count <= 0) return result;
                stream.Seek(-count, SeekOrigin.End);
                byte[] bytes = new byte[count];
                int offset = 0;
                while (offset < count)
                {
                    int read = stream.Read(bytes, offset, count - offset);
                    if (read <= 0) break;
                    offset += read;
                }
                text = Encoding.UTF8.GetString(bytes, 0, offset);
            }

            string[] lines = text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            for (int index = lines.Length - 1; index >= 0; index--)
            {
                string line = lines[index];
                if (line.IndexOf("\"token_count\"", StringComparison.Ordinal) < 0) continue;
                try
                {
                    IDictionary<string, object> item = Json.DeserializeObject(line) as IDictionary<string, object>;
                    IDictionary<string, object> payload = item == null ? null : Map(Get(item, "payload"));
                    if (StringValue(Get(item, "type")) != "event_msg" || StringValue(Get(payload, "type")) != "token_count") continue;
                    if (result.LastTokenEvent == null) result.LastTokenEvent = item;
                    if (result.LastGeneralQuotaEvent == null && IsGeneralQuotaEvent(item)) result.LastGeneralQuotaEvent = item;
                    if (result.LastTokenEvent != null && result.LastGeneralQuotaEvent != null) break;
                }
                catch { }
            }
            return result;
        }

        private static DateTimeOffset EventTimestamp(IDictionary<string, object> tokenEvent, DateTime fallbackUtc)
        {
            object timestamp = Get(tokenEvent, "timestamp");
            DateTimeOffset parsed;
            if (timestamp != null && DateTimeOffset.TryParse(Convert.ToString(timestamp, CultureInfo.InvariantCulture), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out parsed))
                return parsed.ToUniversalTime();
            return new DateTimeOffset(DateTime.SpecifyKind(fallbackUtc, DateTimeKind.Utc));
        }

        private static bool IsGeneralQuotaEvent(IDictionary<string, object> tokenEvent)
        {
            IDictionary<string, object> payload = Map(Get(tokenEvent, "payload"));
            IDictionary<string, object> rate = Map(Get(payload, "rate_limits"));
            string limitId = StringValue(Get(rate, "limit_id"));
            return String.Equals(limitId, "codex", StringComparison.OrdinalIgnoreCase);
        }

        private static IDictionary<string, object> Map(object value) { return value as IDictionary<string, object>; }
        private static object Get(IDictionary<string, object> map, string key)
        {
            object value;
            return map != null && map.TryGetValue(key, out value) ? value : null;
        }
        private static string StringValue(object value) { return value == null ? null : Convert.ToString(value, CultureInfo.InvariantCulture); }
        private static long Long(object value) { long result; return value != null && long.TryParse(StringValue(value), NumberStyles.Any, CultureInfo.InvariantCulture, out result) ? result : 0L; }
        private static double Double(object value) { double result; return value != null && double.TryParse(StringValue(value), NumberStyles.Any, CultureInfo.InvariantCulture, out result) ? result : 0.0; }
        private static double Clamp(double value) { return Math.Max(0.0, Math.Min(100.0, value)); }

        private static string FormatTokens(long value)
        {
            if (value >= 1000000) return (value / 1000000.0).ToString("0.0", CultureInfo.InvariantCulture) + "M";
            if (value >= 1000) return (value / 1000.0).ToString("0.0", CultureInfo.InvariantCulture) + "K";
            return value.ToString(CultureInfo.InvariantCulture);
        }

        private static string WindowLabel(object value, string fallback)
        {
            if (value == null) return fallback;
            int minutes;
            if (!int.TryParse(StringValue(value), out minutes)) return fallback;
            if (minutes == 300) return "5-hour quota";
            if (minutes == 10080) return "7-day quota";
            if (minutes % 1440 == 0) return (minutes / 1440) + "-day quota";
            if (minutes % 60 == 0) return (minutes / 60) + "-hour quota";
            return minutes + "-minute quota";
        }

        private static string ResetTime(object value)
        {
            long seconds = Long(value);
            if (seconds <= 0) return "--";
            try
            {
                DateTime local = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(seconds).ToLocalTime();
                return local.ToString("M/d HH:mm", CultureInfo.CurrentCulture);
            }
            catch { return "--"; }
        }

        internal static string WindowLabelForMinutes(object value, string fallback) { return WindowLabel(value, fallback); }
        internal static string ResetTimeForSeconds(object value) { return ResetTime(value); }
    }

    internal sealed class UsageBar : Control
    {
        private double value;
        public double Value { get { return value; } set { this.value = Math.Max(0, Math.Min(100, value)); Invalidate(); } }
        public Color BarColor { get; set; }

        public UsageBar()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
            Height = 8;
            BackColor = Color.FromArgb(38, 55, 71);
            BarColor = Color.FromArgb(56, 189, 248);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle bounds = new Rectangle(0, 0, Math.Max(1, Width - 1), Math.Max(1, Height - 1));
            using (GraphicsPath background = Rounded(bounds, Height / 2))
            using (SolidBrush brush = new SolidBrush(BackColor)) e.Graphics.FillPath(brush, background);
            int fillWidth = (int)Math.Round(bounds.Width * Value / 100.0);
            if (fillWidth > 0)
            {
                Rectangle fill = new Rectangle(0, 0, Math.Max(1, fillWidth), bounds.Height);
                using (GraphicsPath path = Rounded(fill, Height / 2))
                using (SolidBrush brush = new SolidBrush(BarColor)) e.Graphics.FillPath(brush, path);
            }
        }

        private static GraphicsPath Rounded(Rectangle rectangle, int radius)
        {
            int diameter = Math.Max(2, radius * 2);
            GraphicsPath path = new GraphicsPath();
            path.AddArc(rectangle.Left, rectangle.Top, diameter, diameter, 180, 90);
            path.AddArc(rectangle.Right - diameter, rectangle.Top, diameter, diameter, 270, 90);
            path.AddArc(rectangle.Right - diameter, rectangle.Bottom - diameter, diameter, diameter, 0, 90);
            path.AddArc(rectangle.Left, rectangle.Bottom - diameter, diameter, diameter, 90, 90);
            path.CloseFigure();
            return path;
        }
    }

    internal sealed class SettingsButton : Button
    {
        public SettingsButton()
        {
            Text = String.Empty;
            AccessibleName = "Settings";
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;

            float scale = Math.Max(0.75f, Math.Min(Width, Height) / 28f);
            float left = 6f * scale;
            float right = Width - 6f * scale;
            float centerY = Height / 2f;
            float spacing = 5f * scale;
            float knobRadius = 1.8f * scale;
            float[] positions = { 0.32f, 0.70f, 0.48f };

            using (Pen pen = new Pen(ForeColor, Math.Max(1.4f, 1.6f * scale)))
            using (SolidBrush brush = new SolidBrush(ForeColor))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                for (int index = 0; index < 3; index++)
                {
                    float y = centerY + (index - 1) * spacing;
                    float knobX = left + (right - left) * positions[index];
                    e.Graphics.DrawLine(pen, left, y, right, y);
                    e.Graphics.FillEllipse(brush, knobX - knobRadius, y - knobRadius, knobRadius * 2f, knobRadius * 2f);
                }
            }
        }
    }

    internal sealed class SettingsForm : Form
    {
        private readonly NumericUpDown fontScale;
        private readonly Label scaleValue;

        public event Action<int> FontScaleChanged;
        public int FontScalePercent { get { return Decimal.ToInt32(fontScale.Value); } }

        public SettingsForm(int currentScale)
        {
            Text = "Codex Usage Overlay Settings";
            AccessibleName = Text;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(360, 218);
            BackColor = Color.FromArgb(17, 24, 39);
            ForeColor = Color.FromArgb(248, 250, 252);
            Font = new Font("Segoe UI", 9);
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;

            Label heading = new Label
            {
                Text = "Appearance",
                Location = new Point(20, 18),
                Size = new Size(320, 25),
                ForeColor = Color.FromArgb(248, 250, 252),
                Font = new Font("Segoe UI", 11, FontStyle.Bold)
            };
            Label description = new Label
            {
                Text = "Font and interface size",
                Location = new Point(20, 52),
                Size = new Size(180, 22),
                ForeColor = Color.FromArgb(203, 213, 225)
            };
            fontScale = new NumericUpDown
            {
                Location = new Point(210, 49),
                Size = new Size(86, 26),
                Minimum = OverlayForm.FontScaleMinimum,
                Maximum = OverlayForm.FontScaleMaximum,
                Increment = 5,
                Value = Math.Max(OverlayForm.FontScaleMinimum, Math.Min(OverlayForm.FontScaleMaximum, currentScale)),
                TextAlign = HorizontalAlignment.Right,
                BackColor = Color.FromArgb(30, 41, 59),
                ForeColor = Color.FromArgb(248, 250, 252),
                BorderStyle = BorderStyle.FixedSingle
            };
            scaleValue = new Label
            {
                Text = "%",
                Location = new Point(300, 52),
                Size = new Size(30, 22),
                ForeColor = Color.FromArgb(203, 213, 225)
            };
            Label hint = new Label
            {
                Text = "Changes are previewed immediately. Range: 75%–160%.",
                Location = new Point(20, 85),
                Size = new Size(320, 40),
                ForeColor = Color.FromArgb(100, 116, 139)
            };

            Button save = MakeDialogButton("Save", 176, true);
            Button cancel = MakeDialogButton("Cancel", 265, false);
            save.DialogResult = DialogResult.OK;
            cancel.DialogResult = DialogResult.Cancel;
            AcceptButton = save;
            CancelButton = cancel;

            fontScale.ValueChanged += delegate
            {
                Action<int> handler = FontScaleChanged;
                if (handler != null) handler(FontScalePercent);
            };

            Controls.AddRange(new Control[] { heading, description, fontScale, scaleValue, hint, save, cancel });
        }

        private Button MakeDialogButton(string text, int x, bool primary)
        {
            Button button = new Button
            {
                Text = text,
                Location = new Point(x, 165),
                Size = new Size(76, 32),
                FlatStyle = FlatStyle.Flat,
                Cursor = Cursors.Hand,
                BackColor = primary ? Color.FromArgb(14, 165, 233) : Color.FromArgb(30, 41, 59),
                ForeColor = Color.FromArgb(248, 250, 252)
            };
            button.FlatAppearance.BorderSize = 0;
            return button;
        }
    }

    internal sealed class OverlayForm : Form
    {
        public const string WindowTitle = "Codex Usage Overlay";
        public const int FontScaleMinimum = 75;
        public const int FontScaleMaximum = 160;
        private const int ExpandedWidth = 340;
        private const int ExpandedHeight = 290;
        private const int CompactWidth = 560;
        private const int CompactHeight = 44;
        private readonly Color shell = Color.FromArgb(17, 24, 39);
        private readonly Color white = Color.FromArgb(248, 250, 252);
        private readonly Color muted = Color.FromArgb(100, 116, 139);
        private readonly Color labelColor = Color.FromArgb(203, 213, 225);
        private readonly System.Windows.Forms.Timer refreshTimer;
        private readonly ToolTip toolTip;
        private readonly Panel expanded;
        private readonly Panel compact;
        private readonly Label statusDot;
        private readonly Label compactStatusDot;
        private readonly Label contextValue;
        private readonly Label contextTokens;
        private readonly Label primaryLabel;
        private readonly Label primaryValue;
        private readonly Label primaryReset;
        private readonly Label secondaryLabel;
        private readonly Label secondaryValue;
        private readonly Label secondaryReset;
        private readonly Label planText;
        private readonly Label updatedText;
        private readonly Label compactContext;
        private readonly Label compactPrimary;
        private readonly Label compactSecondary;
        private readonly Button compactRestore;
        private readonly Button compactClose;
        private readonly UsageBar contextBar;
        private readonly UsageBar primaryBar;
        private readonly UsageBar secondaryBar;
        private readonly NotifyIcon tray;
        private readonly Dictionary<Control, Rectangle> baseBounds = new Dictionary<Control, Rectangle>();
        private readonly Dictionary<Control, float> baseFontSizes = new Dictionary<Control, float>();
        private bool compactMode;
        private bool exiting;
        private int fontScalePercent = 100;
        private Size expandedBaseClientSize;
        private Size compactBaseClientSize;
        private float layoutDpiX = 1f;
        private float layoutDpiY = 1f;
        private Point dragOrigin;

        public OverlayForm()
        {
            Text = WindowTitle;
            AccessibleName = WindowTitle;
            FormBorderStyle = FormBorderStyle.None;
            BackColor = shell;
            ForeColor = white;
            TopMost = true;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(ExpandedWidth, ExpandedHeight);
            Padding = new Padding(0);
            Opacity = 0.97;

            toolTip = new ToolTip();
            expanded = new Panel { Dock = DockStyle.Fill, BackColor = shell };
            compact = new Panel { Dock = DockStyle.Fill, BackColor = shell, Visible = false };
            Controls.Add(expanded);
            Controls.Add(compact);

            statusDot = MakeLabel("●", 16, 13, 16, 20, Color.FromArgb(16, 185, 129), 12, FontStyle.Regular, ContentAlignment.MiddleCenter);
            Label title = MakeLabel("Codex Usage", 36, 12, 190, 22, white, 10, FontStyle.Bold, ContentAlignment.MiddleLeft);
            Button settings = MakeSettingsButton(242, 7, "Settings");
            Button minimize = MakeButton("—", 274, 7, "Compact view");
            Button close = MakeButton("×", 306, 7, "Close overlay");
            settings.Click += delegate { ShowSettings(); };
            minimize.Click += delegate { SetCompact(true); };
            close.Click += delegate { ExitApplication(); };
            expanded.Controls.AddRange(new Control[] { statusDot, title, settings, minimize, close });

            contextValue = MakeLabel("--", 190, 48, 132, 22, white, 8.5f, FontStyle.Bold, ContentAlignment.MiddleRight);
            contextTokens = MakeLabel("-- / --", 190, 87, 132, 16, muted, 7.5f, FontStyle.Regular, ContentAlignment.MiddleRight);
            primaryLabel = MakeLabel("5-hour quota", 17, 112, 170, 22, labelColor, 8.5f, FontStyle.Regular, ContentAlignment.MiddleLeft);
            primaryValue = MakeLabel("--", 190, 112, 132, 22, white, 8.5f, FontStyle.Bold, ContentAlignment.MiddleRight);
            primaryReset = MakeLabel("Resets: --", 170, 151, 152, 16, muted, 7.5f, FontStyle.Regular, ContentAlignment.MiddleRight);
            secondaryLabel = MakeLabel("7-day quota", 17, 176, 190, 22, labelColor, 8.5f, FontStyle.Regular, ContentAlignment.MiddleLeft);
            secondaryValue = MakeLabel("--", 190, 176, 132, 22, white, 8.5f, FontStyle.Bold, ContentAlignment.MiddleRight);
            secondaryReset = MakeLabel("Resets: --", 170, 215, 152, 16, muted, 7.5f, FontStyle.Regular, ContentAlignment.MiddleRight);
            planText = MakeLabel("PLAN --", 17, 260, 140, 18, muted, 7.5f, FontStyle.Regular, ContentAlignment.MiddleLeft);
            updatedText = MakeLabel("Waiting for data...", 145, 260, 177, 18, muted, 7.5f, FontStyle.Regular, ContentAlignment.MiddleRight);
            Label contextLabel = MakeLabel("Current context", 17, 48, 170, 22, labelColor, 8.5f, FontStyle.Regular, ContentAlignment.MiddleLeft);
            contextBar = MakeBar(17, 76, Color.FromArgb(56, 189, 248));
            primaryBar = MakeBar(17, 140, Color.FromArgb(16, 185, 129));
            secondaryBar = MakeBar(17, 204, Color.FromArgb(167, 139, 250));
            expanded.Controls.AddRange(new Control[] { contextLabel, contextValue, contextBar, contextTokens, primaryLabel, primaryValue, primaryBar, primaryReset, secondaryLabel, secondaryValue, secondaryBar, secondaryReset, planText, updatedText });

            compactStatusDot = MakeLabel("●", 11, 9, 18, 24, Color.FromArgb(16, 185, 129), 12, FontStyle.Regular, ContentAlignment.MiddleCenter);
            Label compactTitle = MakeLabel("CODEX", 34, 10, 58, 23, muted, 8, FontStyle.Bold, ContentAlignment.MiddleLeft);
            compactContext = MakeLabel("CTX --", 95, 10, 135, 23, white, 8, FontStyle.Bold, ContentAlignment.MiddleCenter);
            compactPrimary = MakeLabel("5H --", 238, 10, 125, 23, white, 8, FontStyle.Bold, ContentAlignment.MiddleCenter);
            compactSecondary = MakeLabel("7D --", 370, 10, 125, 23, white, 8, FontStyle.Bold, ContentAlignment.MiddleCenter);
            compactRestore = MakeButton("□", 499, 5, "Expanded view");
            compactClose = MakeButton("×", 530, 5, "Close overlay");
            compactRestore.Click += delegate { SetCompact(false); };
            compactClose.Click += delegate { ExitApplication(); };
            compact.Controls.AddRange(new Control[] { compactStatusDot, compactTitle, compactContext, compactPrimary, compactSecondary, compactRestore, compactClose });

            AttachDrag(expanded);
            AttachDrag(compact);
            AttachDrag(title);
            AttachDrag(compactTitle);

            ContextMenuStrip menu = BuildMenu();
            expanded.ContextMenuStrip = menu;
            compact.ContextMenuStrip = menu;

            tray = new NotifyIcon();
            tray.Icon = SystemIcons.Application;
            tray.Text = WindowTitle;
            tray.Visible = true;
            tray.ContextMenuStrip = BuildMenu();
            tray.DoubleClick += delegate { BringHere(); };

            refreshTimer = new System.Windows.Forms.Timer();
            refreshTimer.Interval = 3000;
            refreshTimer.Tick += delegate { RefreshUsage(); };

            Load += delegate
            {
                CaptureBaseLayout();
                LoadPosition();
                RefreshUsage();
                refreshTimer.Start();
            };
            FormClosing += delegate(object sender, FormClosingEventArgs args)
            {
                if (!exiting) exiting = true;
                refreshTimer.Stop();
                SavePosition();
                tray.Visible = false;
                LiveQuotaReader.Shutdown();
            };
            SizeChanged += delegate { ApplyRoundedRegion(); };
        }

        protected override CreateParams CreateParams
        {
            get
            {
                const int DropShadow = 0x00020000;
                CreateParams parameters = base.CreateParams;
                parameters.ClassStyle |= DropShadow;
                return parameters;
            }
        }

        private Label MakeLabel(string text, int x, int y, int width, int height, Color color, float size, FontStyle style, ContentAlignment align)
        {
            Label label = new Label { Text = text, Location = new Point(x, y), Size = new Size(width, height), ForeColor = color, BackColor = Color.Transparent, Font = new Font("Segoe UI", size, style), TextAlign = align };
            RegisterScalable(label);
            return label;
        }

        private Button MakeButton(string text, int x, int y, string tip)
        {
            Button button = new Button { Text = text, Location = new Point(x, y), Size = new Size(28, 28), FlatStyle = FlatStyle.Flat, ForeColor = Color.FromArgb(148, 163, 184), BackColor = shell, Font = new Font("Segoe UI", 12), TabStop = false, Cursor = Cursors.Hand };
            button.FlatAppearance.BorderSize = 0;
            button.FlatAppearance.MouseOverBackColor = Color.FromArgb(30, 41, 59);
            toolTip.SetToolTip(button, tip);
            RegisterScalable(button);
            return button;
        }

        private Button MakeSettingsButton(int x, int y, string tip)
        {
            SettingsButton button = new SettingsButton
            {
                Location = new Point(x, y),
                Size = new Size(28, 28),
                FlatStyle = FlatStyle.Flat,
                ForeColor = Color.FromArgb(148, 163, 184),
                BackColor = shell,
                TabStop = false,
                Cursor = Cursors.Hand
            };
            button.FlatAppearance.BorderSize = 0;
            button.FlatAppearance.MouseOverBackColor = Color.FromArgb(30, 41, 59);
            toolTip.SetToolTip(button, tip);
            RegisterScalable(button);
            return button;
        }

        private UsageBar MakeBar(int x, int y, Color color)
        {
            UsageBar bar = new UsageBar { Location = new Point(x, y), Size = new Size(305, 8), BarColor = color };
            RegisterScalable(bar);
            return bar;
        }

        private ContextMenuStrip BuildMenu()
        {
            ContextMenuStrip menu = new ContextMenuStrip();
            menu.Items.Add("Show overlay", null, delegate { BringHere(); });
            menu.Items.Add("Refresh now", null, delegate { RefreshUsage(); });
            menu.Items.Add("Compact / expanded", null, delegate { SetCompact(!compactMode); });
            menu.Items.Add("Settings...", null, delegate { ShowSettings(); });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Exit", null, delegate { ExitApplication(); });
            return menu;
        }

        private void AttachDrag(Control control)
        {
            control.MouseDown += delegate(object sender, MouseEventArgs args)
            {
                if (args.Button == MouseButtons.Left)
                    dragOrigin = new Point(Cursor.Position.X - Left, Cursor.Position.Y - Top);
            };
            control.MouseMove += delegate(object sender, MouseEventArgs args)
            {
                if (args.Button == MouseButtons.Left)
                {
                    Location = new Point(Cursor.Position.X - dragOrigin.X, Cursor.Position.Y - dragOrigin.Y);
                }
            };
        }

        private void SetCompact(bool value)
        {
            int right = Right;
            compactMode = value;
            expanded.Visible = !value;
            compact.Visible = value;
            Size baseSize = value ? compactBaseClientSize : expandedBaseClientSize;
            if (baseSize.Width <= 0 || baseSize.Height <= 0)
                baseSize = value ? new Size(CompactWidth, CompactHeight) : new Size(ExpandedWidth, ExpandedHeight);
            ClientSize = ScaleSize(baseSize, fontScalePercent / 100f);
            Left = right - Width;
            ClampToScreen();
            ApplyRoundedRegion();
        }

        private void RegisterScalable(Control control)
        {
            baseBounds[control] = control.Bounds;
            if (control is Label || (control is Button && !String.IsNullOrEmpty(control.Text)))
                baseFontSizes[control] = control.Font.Size;
        }

        private void CaptureBaseLayout()
        {
            expandedBaseClientSize = ClientSize;
            layoutDpiX = ExpandedWidth <= 0 ? 1f : expandedBaseClientSize.Width / (float)ExpandedWidth;
            layoutDpiY = ExpandedHeight <= 0 ? 1f : expandedBaseClientSize.Height / (float)ExpandedHeight;
            compactBaseClientSize = new Size(
                Math.Max(1, (int)Math.Round(CompactWidth * layoutDpiX)),
                Math.Max(1, (int)Math.Round(CompactHeight * layoutDpiY)));

            List<Control> controls = new List<Control>(baseBounds.Keys);
            foreach (Control control in controls)
            {
                baseBounds[control] = control.Bounds;
                baseFontSizes[control] = control.Font.Size;
            }
        }

        private void ApplyFontScale(int percent)
        {
            percent = Math.Max(FontScaleMinimum, Math.Min(FontScaleMaximum, percent));
            int right = Right;
            float factor = percent / 100f;
            fontScalePercent = percent;

            foreach (KeyValuePair<Control, Rectangle> item in baseBounds)
            {
                Control control = item.Key;
                Rectangle bounds = item.Value;
                control.Bounds = new Rectangle(
                    (int)Math.Round(bounds.X * factor),
                    (int)Math.Round(bounds.Y * factor),
                    Math.Max(1, (int)Math.Round(bounds.Width * factor)),
                    Math.Max(1, (int)Math.Round(bounds.Height * factor)));

                float baseSize;
                if (baseFontSizes.TryGetValue(control, out baseSize))
                {
                    Font oldFont = control.Font;
                    control.Font = new Font(oldFont.FontFamily, Math.Max(6f, baseSize * factor), oldFont.Style, GraphicsUnit.Point);
                }
            }

            Size baseSizeForMode = compactMode ? compactBaseClientSize : expandedBaseClientSize;
            ClientSize = ScaleSize(baseSizeForMode, factor);
            Left = right - Width;
            ClampToScreen();
            ApplyRoundedRegion();
        }

        private static Size ScaleSize(Size value, float factor)
        {
            return new Size(
                Math.Max(1, (int)Math.Round(value.Width * factor)),
                Math.Max(1, (int)Math.Round(value.Height * factor)));
        }

        private void ApplyCompactQuotaLayout(bool primaryAvailable, bool secondaryAvailable)
        {
            int right = Right;
            int slot = 0;
            compactPrimary.Visible = primaryAvailable;
            compactSecondary.Visible = secondaryAvailable;

            if (primaryAvailable)
            {
                SetCompactLogicalBounds(compactPrimary, new Rectangle(238 + slot * 132, 10, 125, 23));
                slot++;
            }
            if (secondaryAvailable)
            {
                SetCompactLogicalBounds(compactSecondary, new Rectangle(238 + slot * 132, 10, 125, 23));
                slot++;
            }

            int restoreX = 235 + slot * 132;
            SetCompactLogicalBounds(compactRestore, new Rectangle(restoreX, 5, 28, 28));
            SetCompactLogicalBounds(compactClose, new Rectangle(restoreX + 31, 5, 28, 28));
            compactBaseClientSize = new Size(
                Math.Max(1, (int)Math.Round((296 + slot * 132) * layoutDpiX)),
                Math.Max(1, (int)Math.Round(CompactHeight * layoutDpiY)));

            if (compactMode)
            {
                ClientSize = ScaleSize(compactBaseClientSize, fontScalePercent / 100f);
                Left = right - Width;
                ClampToScreen();
                ApplyRoundedRegion();
            }
        }

        private void SetCompactLogicalBounds(Control control, Rectangle logicalBounds)
        {
            Rectangle dpiBounds = new Rectangle(
                (int)Math.Round(logicalBounds.X * layoutDpiX),
                (int)Math.Round(logicalBounds.Y * layoutDpiY),
                Math.Max(1, (int)Math.Round(logicalBounds.Width * layoutDpiX)),
                Math.Max(1, (int)Math.Round(logicalBounds.Height * layoutDpiY)));
            baseBounds[control] = dpiBounds;
            float factor = fontScalePercent / 100f;
            control.Bounds = new Rectangle(
                (int)Math.Round(dpiBounds.X * factor),
                (int)Math.Round(dpiBounds.Y * factor),
                Math.Max(1, (int)Math.Round(dpiBounds.Width * factor)),
                Math.Max(1, (int)Math.Round(dpiBounds.Height * factor)));
        }

        private void ShowSettings()
        {
            int originalScale = fontScalePercent;
            using (SettingsForm dialog = new SettingsForm(fontScalePercent))
            {
                dialog.FontScaleChanged += delegate(int value) { ApplyFontScale(value); };
                if (dialog.ShowDialog(this) == DialogResult.OK)
                {
                    ApplyFontScale(dialog.FontScalePercent);
                    SavePosition();
                }
                else
                {
                    ApplyFontScale(originalScale);
                }
            }
        }

        private void BringHere()
        {
            Show();
            ClampToScreen();
            TopMost = true;
            Activate();
        }

        private void ExitApplication()
        {
            exiting = true;
            Close();
        }

        private void RefreshUsage()
        {
            try
            {
                UsageSnapshot data = UsageReader.ReadLatest();
                contextValue.Text = data.ContextPercent.ToString("0.0", CultureInfo.InvariantCulture) + "% used";
                contextTokens.Text = data.ContextText;
                contextBar.Value = data.ContextPercent;
                contextBar.BarColor = UsedColor(data.ContextPercent, Color.FromArgb(56, 189, 248));
                UpdateQuotaRow(primaryLabel, primaryValue, primaryBar, primaryReset, data.PrimaryAvailable, data.PrimaryLabel, data.PrimaryRemaining, data.PrimaryReset, Color.FromArgb(16, 185, 129), "Quota not reported");
                UpdateQuotaRow(secondaryLabel, secondaryValue, secondaryBar, secondaryReset, data.SecondaryAvailable, data.SecondaryLabel, data.SecondaryRemaining, data.SecondaryReset, Color.FromArgb(167, 139, 250), "No additional quota reported");
                planText.Text = "PLAN " + data.Plan;
                bool liveQuota = String.Equals(data.QuotaSource, "Live Codex", StringComparison.Ordinal);
                updatedText.Text = (liveQuota ? "Live " : "Session ") + data.QuotaEventTime.ToString("HH:mm:ss");
                compactContext.Text = "CTX " + data.ContextPercent.ToString("0.0", CultureInfo.InvariantCulture) + "% used";
                compactPrimary.Text = data.PrimaryAvailable ? ShortLabel(data.PrimaryLabel) + " " + data.PrimaryRemaining.ToString("0.0", CultureInfo.InvariantCulture) + "% left" : String.Empty;
                compactSecondary.Text = data.SecondaryAvailable ? ShortLabel(data.SecondaryLabel) + " " + data.SecondaryRemaining.ToString("0.0", CultureInfo.InvariantCulture) + "% left" : String.Empty;
                ApplyCompactQuotaLayout(data.PrimaryAvailable, data.SecondaryAvailable);
                statusDot.ForeColor = compactStatusDot.ForeColor = liveQuota ? Color.FromArgb(16, 185, 129) : Color.FromArgb(245, 158, 11);
                toolTip.SetToolTip(expanded,
                    "Context source: " + data.SessionFile + Environment.NewLine +
                    "Quota source: " + data.QuotaSource + Environment.NewLine +
                    "Quota time: " + data.QuotaEventTime.ToString("M/d HH:mm:ss") + Environment.NewLine +
                    LiveQuotaReader.Status);
            }
            catch (Exception error)
            {
                updatedText.Text = "Waiting for Codex data...";
                statusDot.ForeColor = compactStatusDot.ForeColor = Color.FromArgb(245, 158, 11);
                toolTip.SetToolTip(expanded, error.Message);
            }
        }

        private void UpdateQuotaRow(Label name, Label value, UsageBar bar, Label reset, bool available, string label, double remaining, string resetText, Color normalColor, string unavailableText)
        {
            if (available)
            {
                name.Text = label;
                name.ForeColor = labelColor;
                value.Text = remaining.ToString("0.0", CultureInfo.InvariantCulture) + "% left";
                reset.Text = "Resets: " + resetText;
                bar.Visible = true;
                bar.Value = remaining;
                bar.BarColor = RemainingColor(remaining, normalColor);
                toolTip.SetToolTip(name, String.Empty);
            }
            else
            {
                name.Text = unavailableText;
                name.ForeColor = muted;
                value.Text = String.Empty;
                reset.Text = String.Empty;
                bar.Visible = false;
                toolTip.SetToolTip(name, "Codex did not report this quota window in the current quota source.");
            }
        }

        private static string ShortLabel(string label)
        {
            if (label.StartsWith("5-hour", StringComparison.OrdinalIgnoreCase)) return "5H";
            if (label.StartsWith("7-day", StringComparison.OrdinalIgnoreCase)) return "7D";
            return "Q";
        }

        private static Color UsedColor(double value, Color normal)
        {
            if (value >= 90) return Color.FromArgb(239, 68, 68);
            if (value >= 75) return Color.FromArgb(245, 158, 11);
            return normal;
        }

        private static Color RemainingColor(double value, Color normal)
        {
            if (value <= 10) return Color.FromArgb(239, 68, 68);
            if (value <= 25) return Color.FromArgb(245, 158, 11);
            return normal;
        }

        private string ConfigPath
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex", "usage-overlay-exe.json"); }
        }

        private void LoadPosition()
        {
            bool loaded = false;
            try
            {
                if (File.Exists(ConfigPath))
                {
                    IDictionary<string, object> config = new JavaScriptSerializer().DeserializeObject(File.ReadAllText(ConfigPath, Encoding.UTF8)) as IDictionary<string, object>;
                    if (config != null)
                    {
                        object left, top, compactValue, fontScaleValue;
                        if (config.TryGetValue("fontScalePercent", out fontScaleValue))
                            ApplyFontScale(Convert.ToInt32(fontScaleValue));
                        if (config.TryGetValue("compact", out compactValue)) SetCompact(Convert.ToBoolean(compactValue));
                        if (config.TryGetValue("left", out left) && config.TryGetValue("top", out top))
                        {
                            Location = new Point(Convert.ToInt32(left), Convert.ToInt32(top));
                            loaded = true;
                        }
                    }
                }
            }
            catch { }
            if (!loaded)
            {
                Rectangle area = Screen.PrimaryScreen.WorkingArea;
                Location = new Point(area.Right - Width - 18, area.Bottom - Height - 18);
            }
            ClampToScreen();
        }

        private void SavePosition()
        {
            try
            {
                Dictionary<string, object> config = new Dictionary<string, object>();
                config["left"] = Left;
                config["top"] = Top;
                config["compact"] = compactMode;
                config["fontScalePercent"] = fontScalePercent;
                File.WriteAllText(ConfigPath, new JavaScriptSerializer().Serialize(config), new UTF8Encoding(false));
            }
            catch { }
        }

        private void ClampToScreen()
        {
            Rectangle area = Screen.FromRectangle(Bounds).WorkingArea;
            int left = Math.Max(area.Left, Math.Min(area.Right - Width, Left));
            int top = Math.Max(area.Top, Math.Min(area.Bottom - Height, Top));
            Location = new Point(left, top);
        }

        private void ApplyRoundedRegion()
        {
            if (Width <= 0 || Height <= 0) return;
            int radius = compactMode ? 18 : 15;
            Rectangle rectangle = new Rectangle(0, 0, Width, Height);
            int diameter = radius * 2;
            GraphicsPath path = new GraphicsPath();
            path.AddArc(rectangle.Left, rectangle.Top, diameter, diameter, 180, 90);
            path.AddArc(rectangle.Right - diameter - 1, rectangle.Top, diameter, diameter, 270, 90);
            path.AddArc(rectangle.Right - diameter - 1, rectangle.Bottom - diameter - 1, diameter, diameter, 0, 90);
            path.AddArc(rectangle.Left, rectangle.Bottom - diameter - 1, diameter, diameter, 90, 90);
            path.CloseFigure();
            Region old = Region;
            Region = new Region(path);
            path.Dispose();
            if (old != null) old.Dispose();
        }
    }
}
