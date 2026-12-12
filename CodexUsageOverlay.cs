using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

[assembly: AssemblyTitle("Codex Usage Overlay")]
[assembly: AssemblyDescription("Windows usage overlay for Codex, Claude and Antigravity")]
[assembly: AssemblyCompany("Codex Usage Overlay contributors")]
[assembly: AssemblyProduct("Codex Usage Overlay")]
[assembly: AssemblyVersion("1.7.3.0")]
[assembly: AssemblyFileVersion("1.7.3.0")]

namespace CodexUsageOverlay
{
    internal static class Program
    {
        private const string MutexName = "Local\\CodexUsageOverlayExe-v1";

        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        [STAThread]
        private static void Main(string[] args)
        {
            if (args.Length == 2 && args[0] == "--statusline")
            {
                ContextBridge.Run(args[1]);
                return;
            }
            try { SetProcessDPIAware(); }
            catch { }
            if (args.Length == 1 && args[0] == "--diagnose")
            {
                Console.WriteLine(WindowRecovery.Diagnostics());
                return;
            }
            // Create both events before electing a UI process. A launch while
            // the old instance is closing can take over the released mutex.
            using (var recall = new EventWaitHandle(false, EventResetMode.AutoReset, MutexName + "-Recall"))
            using (var shown = new EventWaitHandle(false, EventResetMode.ManualReset, MutexName + "-Shown"))
            using (var mutex = new Mutex(false, MutexName))
            {
                try
                {
                    if (!mutex.WaitOne(0))
                    {
                        shown.Reset();
                        WindowRecovery.AllowActivation();
                        recall.Set();
                        int result = WaitHandle.WaitAny(new WaitHandle[] { mutex, shown }, 5000);
                        if (result == 1) return;
                        if (result == WaitHandle.WaitTimeout)
                        {
                            Environment.ExitCode = 1;
                            MessageBox.Show(Fields.T(
                                "The running overlay did not confirm a visible window. Close Codex Usage Overlay from the taskbar or Task Manager, then run it again.",
                                "執行中的浮窗未能確認視窗已顯示。請從工作列或工作管理員關閉 Codex Usage Overlay，再重新執行。"),
                                OverlayForm.WindowTitle, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                            return;
                        }
                    }
                }
                catch (AbandonedMutexException) { } // We now own the previous instance's mutex.

                try
                {
                    Application.EnableVisualStyles();
                    Application.SetCompatibleTextRenderingDefault(false);
                    using (var window = new OverlayForm(recall, shown))
                    {
                        window.ShowInTaskbar = Array.IndexOf(args, "--tray-only") < 0;
                        Application.Run(window);
                    }
                }
                finally { mutex.ReleaseMutex(); }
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
        public DateTime? PrimaryReset;
        public bool SecondaryAvailable;
        public string SecondaryLabel;
        public double SecondaryRemaining;
        public DateTime? SecondaryReset;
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
        public DateTime? PrimaryReset;
        public bool SecondaryAvailable;
        public string SecondaryLabel;
        public double SecondaryRemaining;
        public DateTime? SecondaryReset;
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
        private static int generation;
        private static bool initialized;
        private static int nextRequestId = 2;
        private static DateTime lastRequestUtc = DateTime.MinValue;
        private static DateTime nextStartUtc = DateTime.MinValue;
        private static LiveQuotaSnapshot latest;
        private static string lastError;
        private static string protocolState = "Not started";

        public static bool TryGetLatest(CancellationToken token, out LiveQuotaSnapshot snapshot)
        {
            lock (Sync)
            {
                token.ThrowIfCancellationRequested();
                EnsureStarted();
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
                int current = generation;
                ThreadPool.QueueUserWorkItem(delegate { StartServer(current); });
            }
        }

        private static void StartServer(int current)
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
                    if (generation != current) throw new OperationCanceledException();
                    server = process;
                    input = process.StandardInput;
                    input.AutoFlush = true;
                    initialized = false;
                    starting = false;
                    lastError = null;
                    protocolState = "Initialize request sent";
                    WriteLineLocked("{\"method\":\"initialize\",\"id\":" + InitializeRequestId + ",\"params\":{\"clientInfo\":{\"name\":\"codex-usage-overlay\",\"title\":\"Codex Usage Overlay\",\"version\":\"" + Application.ProductVersion + "\"},\"capabilities\":{\"experimentalApi\":true}}}");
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
                    if (generation != current) return;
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
                    if (!initialized && IsInitializeResponse(line))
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
                        latest = null;
                        nextStartUtc = DateTime.UtcNow.AddSeconds(10);
                    }
                }
                try { process.Dispose(); }
                catch { }
            }
        }

        internal static bool IsInitializeResponse(string line)
        {
            try
            {
                var message = Map(Json.DeserializeObject(line));
                return Object.Equals(Get(message, "id"), InitializeRequestId) && Get(message, "result") != null;
            }
            catch { return false; }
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
                PrimaryAvailable = Fields.Percent(Get(primary, "usedPercent")).HasValue,
                PrimaryLabel = WindowLabel(primary, "Primary quota"),
                PrimaryRemaining = Remaining(primary),
                PrimaryReset = ResetTime(primary),
                SecondaryAvailable = Fields.Percent(Get(secondary, "usedPercent")).HasValue,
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
                generation++;
                starting = false;
                latest = null;
                nextStartUtc = DateTime.MinValue;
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
        private static DateTime? ResetTime(IDictionary<string, object> window) { return Fields.Reset(Get(window, "resetsAt")); }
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

        public static UsageSnapshot ReadLatest(CancellationToken token)
        {
            string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex", "sessions");
            LiveQuotaSnapshot live;
            LiveQuotaReader.TryGetLatest(token, out live);
            UsageSnapshot result;
            try { lock (EventCache) result = ReadLatestFromRoot(root); }
            catch { result = new UsageSnapshot(); }
            if (live != null) ApplyLiveQuota(result, live);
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
            if (contextEvent == null && quotaEvent == null) throw new InvalidOperationException("No usage in Codex sessions.");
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
                ContextWindow = Get(last, "total_tokens") == null ? 0 : window,
                ContextText = FormatTokens(contextTokens) + " / " + FormatTokens(window),
                PrimaryAvailable = Fields.Percent(Get(primary, "used_percent")).HasValue,
                PrimaryLabel = WindowLabel(primary == null ? null : Get(primary, "window_minutes"), "Primary quota"),
                PrimaryRemaining = Clamp(100.0 - (primary == null ? 0.0 : Double(Get(primary, "used_percent")))),
                PrimaryReset = Fields.Reset(Get(primary, "resets_at")),
                SecondaryAvailable = Fields.Percent(Get(secondary, "used_percent")).HasValue,
                SecondaryLabel = WindowLabel(secondary == null ? null : Get(secondary, "window_minutes"), "Additional quota"),
                SecondaryRemaining = Clamp(100.0 - (secondary == null ? 0.0 : Double(Get(secondary, "used_percent")))),
                SecondaryReset = Fields.Reset(Get(secondary, "resets_at")),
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

            try { cached = ReadSessionEvents(path); }
            catch (IOException) { return new CachedSessionEvents(); }
            catch (UnauthorizedAccessException) { return new CachedSessionEvents(); }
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
                    if (result.LastTokenEvent == null &&
                        Long(Fields.At(payload, "info", "model_context_window")) > 0 &&
                        Fields.At(payload, "info", "last_token_usage", "total_tokens") != null)
                        result.LastTokenEvent = item;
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

        internal static string WindowLabelForMinutes(object value, string fallback) { return WindowLabel(value, fallback); }
    }

}
