using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

namespace AiLimits
{
    // Limits of one service. Percent -1 = unknown; resets and Ts are unix seconds (0 = unknown).
    public class Usage
    {
        public int H5 = -1, W = -1;
        public long H5r, Wr, Ts;
        public string Src = "";
    }

    // Reads Claude + Antigravity limits WITHOUT spending tokens and publishes them to the paired
    // ntfy topic (protocol 2, same as the Node agent: "2;pub;cTs;c5;c5r;c7;c7r;aTs;a5;a5r;a7;a7r").
    public class Agent
    {
        public static readonly string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".ai-limits-garmin");
        static readonly string CfgFile = Path.Combine(Dir, "config.json");
        static readonly string StateFile = Path.Combine(Dir, "state.json");
        static readonly string StatusLineFile = Path.Combine(Dir, "claude-statusline.json");
        static readonly string CycleLock = Path.Combine(Dir, "cycle.lock");

        const long PubMinGap = 6 * 60;      // ntfy.sh free tier: <= 240 messages/day
        const long PubHeartbeat = 30 * 60;  // republish so the watch sees the data is alive
        const long MaxAge = 8 * 86400;      // older source data is not published
        const long H5 = 5 * 3600;

        static readonly JavaScriptSerializer Json = new JavaScriptSerializer { MaxJsonLength = 4 * 1024 * 1024 };

        public string Topic = "";
        public string Server = "https://ntfy.sh";
        public int IntervalMin = 5;
        public bool Enabled = true;

        public Usage Claude, Ag;
        public string ClaudeErr, AgErr, PublishErr;
        public long LastPub, ClaudeNext;
        string _lastCore = "";
        Dictionary<string, object> _agEndpoint;

        public event Action<string> Log;
        void L(string s) => Log?.Invoke(DateTime.Now.ToString("HH:mm:ss") + "  " + s);

        public static long Now => DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        static Agent()
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            // Antigravity's local server uses a self-signed certificate: relaxed ONLY for 127.0.0.1.
            ServicePointManager.ServerCertificateValidationCallback = (sender, cert, chain, errors) =>
                errors == System.Net.Security.SslPolicyErrors.None ||
                (sender is HttpWebRequest r && r.RequestUri.Host == "127.0.0.1");
        }

        // ---------------- config / state ----------------

        public void Load()
        {
            Directory.CreateDirectory(Dir);
            var c = ReadJson(CfgFile);
            if (c != null)
            {
                Topic = Str(c, "topic") ?? "";
                Server = Str(c, "server") ?? Server;
                if (c.ContainsKey("intervalMin")) IntervalMin = Math.Max(1, Math.Min(60, (int)Num(c["intervalMin"])));
                if (c.ContainsKey("enabled")) Enabled = c["enabled"] is bool b && b;
            }
            if (Topic.Length < 8) NewCode();
            var s = ReadJson(StateFile);
            if (s != null)
            {
                Claude = ToUsage(Get(s, "claude"));
                Ag = ToUsage(Get(s, "ag"));
                LastPub = (long)Num(Get(s, "lastPub"));
                _lastCore = Str(s, "lastCore") ?? "";
            }
        }

        public void Save()
        {
            var c = ReadJson(CfgFile) ?? new Dictionary<string, object>();
            c["topic"] = Topic; c["server"] = Server; c["intervalMin"] = IntervalMin; c["enabled"] = Enabled;
            WriteJson(CfgFile, c);
        }

        void SaveState()
        {
            var s = ReadJson(StateFile) ?? new Dictionary<string, object>();
            s["claude"] = FromUsage(Claude); s["ag"] = FromUsage(Ag);
            s["claudeErr"] = ClaudeErr; s["agErr"] = AgErr;
            s["lastPub"] = LastPub; s["lastCore"] = _lastCore;
            WriteJson(StateFile, s);
        }

        // ~82 random bits: the ntfy topic is unguessable and doubles as the pairing code.
        public void NewCode()
        {
            const string abc = "abcdefghijkmnpqrstuvwxyz23456789";
            var b = new byte[16];
            using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(b);
            Topic = "ail" + new string(b.Select(x => abc[x % abc.Length]).ToArray());
            _lastCore = ""; LastPub = 0;
            Save();
        }

        // ---------------- cycle ----------------

        int _busy;
        public bool Busy => _busy != 0;

        public void Cycle(bool force)
        {
            if (Interlocked.Exchange(ref _busy, 1) == 1) return;
            FileStream lockFile = null;
            try
            {
                lockFile = TakeLock();
                try { ReadClaude(force); } catch (Exception e) { ClaudeErr = e.Message; L("Claude: " + e.Message); }
                try { ReadAntigravity(); } catch (Exception e) { AgErr = e.Message; L("Antigravity: " + e.Message); }
                var sl = ToUsage(ReadJson(StatusLineFile));
                if (sl != null && sl.Ts > (Claude?.Ts ?? 0)) { Claude = sl; ClaudeErr = null; }
                try { if (Publish(force)) { PublishErr = null; L("Wysłano: " + Core()); } }
                catch (Exception e) { PublishErr = e.Message; L("Wysyłanie nieudane: " + e.Message); }
                SaveState();
            }
            finally
            {
                if (lockFile != null) { lockFile.Dispose(); try { File.Delete(CycleLock); } catch { } }
                Interlocked.Exchange(ref _busy, 0);
            }
        }

        // Shared with the Node agent ("once"), so two cycles never run at the same time.
        FileStream TakeLock()
        {
            for (int i = 0; i < 60; i++)
            {
                try { return new FileStream(CycleLock, FileMode.CreateNew, FileAccess.Write, FileShare.None); }
                catch (IOException)
                {
                    try { if (DateTime.UtcNow - File.GetLastWriteTimeUtc(CycleLock) > TimeSpan.FromMinutes(3)) File.Delete(CycleLock); } catch { }
                    Thread.Sleep(1000);
                }
            }
            return null;
        }

        // ---------------- Claude ----------------

        Dictionary<string, object> ClaudeCreds()
        {
            var dir = Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR");
            if (string.IsNullOrEmpty(dir)) dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude");
            return Get(ReadJson(Path.Combine(dir, ".credentials.json")), "claudeAiOauth") as Dictionary<string, object>;
        }

        static bool Expired(Dictionary<string, object> c) =>
            c == null || Str(c, "accessToken") == null ||
            (c.ContainsKey("expiresAt") && Num(c["expiresAt"]) < DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + 60000);

        void ReadClaude(bool force)
        {
            long t = Now;
            if (!force && t < ClaudeNext) return;
            ClaudeNext = t + Math.Max(5, IntervalMin) * 60;   // gentle: at most every 5 min
            var cr = ClaudeCreds();
            string usageText = null;
            if (Expired(cr))
            {
                // Never refresh the token ourselves: Claude Code's own local /usage command
                // (0 turns, 0 tokens) refreshes its login the official way.
                usageText = ClaudeUsageCommand();
                cr = ClaudeCreds();
            }
            if (Expired(cr))
            {
                var p = ParseUsageText(usageText);
                if (p != null) { Claude = p; ClaudeErr = null; }
                else ClaudeErr = cr == null ? "brak logowania Claude Code" : "token wygasł, nie znaleziono polecenia claude";
                return;
            }
            var req = (HttpWebRequest)WebRequest.Create("https://api.anthropic.com/api/oauth/usage");
            req.Headers["Authorization"] = "Bearer " + Str(cr, "accessToken");
            req.Headers["anthropic-beta"] = "oauth-2025-04-20";
            req.UserAgent = "ai-limits-garmin/1.0";
            req.Accept = "application/json";
            var (code, body) = Send(req, null, 10000);
            if (code == 429) { ClaudeNext = t + 30 * 60; ClaudeErr = "limit zapytań, ponowię za 30 min"; return; }
            if (code != 200) { ClaudeErr = "HTTP " + code; return; }
            var j = Json.Deserialize<Dictionary<string, object>>(body);
            var fh = Get(j, "five_hour") as Dictionary<string, object>;
            var sd = Get(j, "seven_day") as Dictionary<string, object>;
            Claude = new Usage
            {
                H5 = Pct(Get(fh, "utilization")), H5r = Epoch(Get(fh, "resets_at")),
                W = Pct(Get(sd, "utilization")), Wr = Epoch(Get(sd, "resets_at")),
                Ts = t, Src = "api"
            };
            ClaudeErr = null;
        }

        string ClaudeUsageCommand()
        {
            try
            {
                var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), "/d /s /c claude -p /usage --output-format json")
                { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8 };
                foreach (var k in psi.EnvironmentVariables.Keys.Cast<string>().ToList())
                    if (Regex.IsMatch(k, "^CLAUDE_?CODE|^CLAUDECODE$|^ANTHROPIC_BASE_URL$", RegexOptions.IgnoreCase)) psi.EnvironmentVariables.Remove(k);
                using (var p = Process.Start(psi))
                {
                    var outTask = p.StandardOutput.ReadToEndAsync();
                    p.StandardError.ReadToEndAsync();
                    if (!p.WaitForExit(60000)) { try { p.Kill(); } catch { } return null; }
                    var o = outTask.Result;
                    int i = o.IndexOf('{');
                    if (i < 0) return null;
                    var j = Json.Deserialize<Dictionary<string, object>>(o.Substring(i));
                    // Safety net: must be the local command, never a model turn.
                    if (Str(j, "local_command") == "usage" && Num(Get(j, "num_turns")) == 0) return Str(j, "result") ?? "";
                }
            }
            catch { }
            return null;
        }

        static Usage ParseUsageText(string s)
        {
            if (s == null) return null;
            var h = Regex.Match(s, @"Current session:\s*(\d+)%", RegexOptions.IgnoreCase);
            var w = Regex.Match(s, @"Current week \(all models\):\s*(\d+)%", RegexOptions.IgnoreCase);
            if (!h.Success && !w.Success) return null;
            return new Usage { H5 = h.Success ? int.Parse(h.Groups[1].Value) : -1, W = w.Success ? int.Parse(w.Groups[1].Value) : -1, Ts = Now, Src = "cli" };
        }

        // ---------------- Antigravity ----------------

        void ReadAntigravity()
        {
            var r = _agEndpoint != null ? AgQuery(_agEndpoint) : null;
            if (r == null)
            {
                _agEndpoint = null;
                var eps = HubEndpoints();
                if (eps.Count == 0) eps = LegacyEndpoints();
                foreach (var ep in eps) { r = AgQuery(ep); if (r != null) { _agEndpoint = ep; break; } }
            }
            if (r == null) { AgErr = "Antigravity nie jest uruchomione"; return; }
            long t = Now;
            var u = new Usage { Ts = t };
            void Take(bool weekly, object rem, object reset)
            {
                int used = Pct((1 - (rem == null ? 0 : Num(rem))) * 100);
                long rs = Epoch(reset);
                if (weekly) { if (used > u.W) { u.W = used; u.Wr = rs; } }
                else if (used > u.H5) { u.H5 = used; u.H5r = rs; }
            }
            if (r.TryGetValue("q", out var q))
            {
                // groups[].buckets[] {window: "5h" | "weekly", remainingFraction, resetTime}
                foreach (var g in List(Get(Get(q, "response"), "groups")))
                    foreach (var b in List(Get(g, "buckets")))
                        Take(Str(b as Dictionary<string, object>, "window") == "weekly", Get(b, "remainingFraction"), Get(b, "resetTime"));
            }
            else
            {
                foreach (var c in List(Get(Get(r["s"], "cascadeModelConfigData"), "clientModelConfigs")))
                {
                    var qi = Get(c, "quotaInfo");
                    if (qi == null) continue;
                    Take(Epoch(Get(qi, "resetTime")) - t > H5 + 1800, Get(qi, "remainingFraction"), Get(qi, "resetTime"));
                }
            }
            Ag = u; AgErr = null;
        }

        // Antigravity >= 2.34 writes ~/.gemini/antigravity/daemon/hub_<port>.json {pid, httpPort, httpsPort, csrfToken}.
        static List<Dictionary<string, object>> HubEndpoints()
        {
            var res = new List<Dictionary<string, object>>();
            var d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".gemini", "antigravity", "daemon");
            if (!Directory.Exists(d)) return res;
            foreach (var f in new DirectoryInfo(d).GetFiles("hub_*.json").OrderByDescending(x => x.LastWriteTimeUtc))
            {
                var j = ReadJson(f.FullName);
                var csrf = Str(j, "csrfToken");
                if (csrf == null || !Alive((int)Num(Get(j, "pid")))) continue;
                if (Num(Get(j, "httpPort")) > 0) res.Add(new Dictionary<string, object> { ["port"] = (int)Num(j["httpPort"]), ["proto"] = "http", ["csrf"] = csrf });
                if (Num(Get(j, "httpsPort")) > 0) res.Add(new Dictionary<string, object> { ["port"] = (int)Num(j["httpsPort"]), ["proto"] = "https", ["csrf"] = csrf });
            }
            return res;
        }

        // Older Antigravity: CSRF token on the language server command line.
        static List<Dictionary<string, object>> LegacyEndpoints()
        {
            var res = new List<Dictionary<string, object>>();
            try
            {
                using (var s = new ManagementObjectSearcher("SELECT ProcessId, CommandLine FROM Win32_Process WHERE Name LIKE 'language_server%'"))
                    foreach (ManagementObject p in s.Get())
                    {
                        var cmd = p["CommandLine"] as string;
                        if (cmd == null || cmd.IndexOf("antigravity", StringComparison.OrdinalIgnoreCase) < 0) continue;
                        var m = Regex.Match(cmd, @"--csrf_token[= ]+""?([\w-]+)");
                        if (!m.Success) continue;
                        foreach (var port in ListeningPorts(Convert.ToInt32(p["ProcessId"])))
                            foreach (var proto in new[] { "https", "http" })
                                res.Add(new Dictionary<string, object> { ["port"] = port, ["proto"] = proto, ["csrf"] = m.Groups[1].Value });
                    }
            }
            catch { }
            return res;
        }

        static IEnumerable<int> ListeningPorts(int pid)
        {
            var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "netstat.exe"), "-ano -p TCP") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
            string o;
            using (var p = Process.Start(psi)) { o = p.StandardOutput.ReadToEnd(); p.WaitForExit(10000); }
            foreach (var line in o.Split('\n'))
            {
                var f = line.Trim().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                if (f.Length >= 5 && f[3].StartsWith("LISTEN", StringComparison.OrdinalIgnoreCase) && f[4] == pid.ToString()
                    && int.TryParse(f[1].Substring(f[1].LastIndexOf(':') + 1), out var port)) yield return port;
            }
        }

        Dictionary<string, object> AgQuery(Dictionary<string, object> ep)
        {
            var q = AgCall(ep, "RetrieveUserQuotaSummary");
            if (Get(q, "response") != null) return new Dictionary<string, object> { ["q"] = q };
            var s = AgCall(ep, "GetUserStatus");
            var us = Get(s, "userStatus");
            return us != null ? new Dictionary<string, object> { ["s"] = us } : null;
        }

        static Dictionary<string, object> AgCall(Dictionary<string, object> ep, string method)
        {
            try
            {
                var req = (HttpWebRequest)WebRequest.Create($"{ep["proto"]}://127.0.0.1:{ep["port"]}/exa.language_server_pb.LanguageServerService/{method}");
                req.Method = "POST";
                req.ContentType = "application/json";
                req.Headers["Connect-Protocol-Version"] = "1";
                req.Headers["X-Codeium-Csrf-Token"] = (string)ep["csrf"];
                var (code, body) = Send(req, "{\"metadata\":{\"ideName\":\"antigravity\",\"extensionName\":\"antigravity\",\"locale\":\"en\"}}", 4000);
                return code == 200 ? Json.Deserialize<Dictionary<string, object>>(body) : null;
            }
            catch { return null; }
        }

        static bool Alive(int pid)
        {
            if (pid <= 0) return false;
            try { using (var p = Process.GetProcessById(pid)) return !p.HasExited; } catch { return false; }
        }

        // ---------------- publish ----------------

        Usage Fresh(Usage u) => u != null && Now - u.Ts < MaxAge ? u : new Usage();

        string Core()
        {
            var c = Fresh(Claude); var a = Fresh(Ag);
            return string.Join(";", c.H5, c.H5r, c.W, c.Wr, a.H5, a.H5r, a.W, a.Wr);
        }

        bool Publish(bool force)
        {
            if (Claude == null && Ag == null) return false;
            long t = Now;
            string core = Core();
            bool changed = core != _lastCore;
            long since = t - LastPub;
            long gap = Math.Max(PubMinGap, IntervalMin * 60L);
            if (!force && !(changed && since >= gap) && since < PubHeartbeat) return false;
            var c = Fresh(Claude); var a = Fresh(Ag);
            var body = string.Join(";", 2, t, c.Ts, c.H5, c.H5r, c.W, c.Wr, a.Ts, a.H5, a.H5r, a.W, a.Wr);
            var req = (HttpWebRequest)WebRequest.Create(Server.TrimEnd('/') + "/" + Topic);
            req.Method = "POST";
            req.ContentType = "text/plain";
            req.Headers["Cache"] = "yes";
            req.Headers["Firebase"] = "no";
            var (code, resp) = Send(req, body, 10000);
            if (code != 200) throw new Exception("ntfy HTTP " + code + " " + (resp.Length > 100 ? resp.Substring(0, 100) : resp));
            _lastCore = core; LastPub = t;
            return true;
        }

        // ---------------- old Node agent ----------------

        // Stops the Node agent from the first version (if installed) so only one agent publishes.
        public string RetireNodeAgent()
        {
            var msgs = new List<string>();
            var vbs = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), "ai-limits-garmin.vbs");
            if (File.Exists(vbs)) { try { File.Delete(vbs); msgs.Add("usunięto autostart starego agenta Node"); } catch { } }
            var pidFile = Path.Combine(Dir, "agent.pid");
            if (int.TryParse(ReadText(pidFile).Trim(), out int pid) && pid > 0)
            {
                try
                {
                    using (var s = new ManagementObjectSearcher($"SELECT CommandLine FROM Win32_Process WHERE ProcessId = {pid}"))
                        foreach (ManagementObject p in s.Get())
                            if ((p["CommandLine"] as string ?? "").Contains("ai-limits.mjs"))
                            {
                                using (var proc = Process.GetProcessById(pid)) proc.Kill();
                                msgs.Add("zatrzymano starego agenta Node");
                            }
                }
                catch { }
                try { File.Delete(pidFile); } catch { }
            }
            return msgs.Count > 0 ? string.Join(", ", msgs) : null;
        }

        // ---------------- helpers ----------------

        static (int, string) Send(HttpWebRequest req, string body, int timeoutMs)
        {
            req.Timeout = timeoutMs;
            req.ReadWriteTimeout = timeoutMs;
            if (body != null)
            {
                var b = Encoding.UTF8.GetBytes(body);
                req.ContentLength = b.Length;
                using (var s = req.GetRequestStream()) s.Write(b, 0, b.Length);
            }
            HttpWebResponse resp;
            try { resp = (HttpWebResponse)req.GetResponse(); }
            catch (WebException e) when (e.Response is HttpWebResponse er) { resp = er; }
            using (resp)
            using (var rs = resp.GetResponseStream())
            {
                var buf = new MemoryStream();
                var chunk = new byte[16384];
                int n;
                while ((n = rs.Read(chunk, 0, chunk.Length)) > 0)
                {
                    buf.Write(chunk, 0, n);
                    if (buf.Length > 2_000_000) throw new Exception("odpowiedź zbyt duża");
                }
                return ((int)resp.StatusCode, Encoding.UTF8.GetString(buf.ToArray()));
            }
        }

        static string ReadText(string f) { try { return File.ReadAllText(f); } catch { return ""; } }

        static Dictionary<string, object> ReadJson(string f)
        {
            try { return Json.Deserialize<Dictionary<string, object>>(File.ReadAllText(f)); } catch { return null; }
        }

        // Atomic write: readers never see a half-written file.
        static void WriteJson(string f, Dictionary<string, object> v)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(f));
            var tmp = f + "." + Process.GetCurrentProcess().Id + ".tmp";
            File.WriteAllText(tmp, Json.Serialize(v));
            if (File.Exists(f)) File.Replace(tmp, f, null); else File.Move(tmp, f);
        }

        static object Get(object d, string k) => d is Dictionary<string, object> m && m.TryGetValue(k, out var v) ? v : null;
        static string Str(Dictionary<string, object> d, string k) => Get(d, k) as string;
        static IEnumerable<object> List(object o) => o as System.Collections.ArrayList != null ? ((System.Collections.ArrayList)o).Cast<object>() : (o as object[] ?? new object[0]);

        static double Num(object o)
        {
            if (o == null) return 0;
            try { return Convert.ToDouble(o, System.Globalization.CultureInfo.InvariantCulture); } catch { return 0; }
        }

        static int Pct(object o)
        {
            if (o == null) return -1;
            double v = Num(o);
            return double.IsNaN(v) ? -1 : (int)Math.Round(Math.Max(0, Math.Min(100, v)));
        }

        static long Epoch(object o)
        {
            if (o == null) return 0;
            if (o is string s) return DateTimeOffset.TryParse(s, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal, out var d) ? d.ToUnixTimeSeconds() : 0;
            double v = Num(o);
            return (long)(v > 1e12 ? v / 1000 : v);
        }

        static Usage ToUsage(object o)
        {
            if (!(o is Dictionary<string, object> d)) return null;
            return new Usage
            {
                H5 = (int)Num(Get(d, "h5") ?? -1), H5r = (long)Num(Get(d, "h5r")),
                W = (int)Num(Get(d, "w") ?? -1), Wr = (long)Num(Get(d, "wr")),
                Ts = (long)Num(Get(d, "ts")), Src = Get(d, "src") as string ?? ""
            };
        }

        static Dictionary<string, object> FromUsage(Usage u) => u == null ? null : new Dictionary<string, object>
        { ["h5"] = u.H5, ["h5r"] = u.H5r, ["w"] = u.W, ["wr"] = u.Wr, ["ts"] = u.Ts, ["src"] = u.Src };
    }
}
