// Hallow NAS 1.1 - the Hallow NAS agent: a small Node server (agent\ in this repo) in Docker on the NAS that Hallow NAS for Android
// talks to, and that this app uses for the Docker page and the agent's alerts.
//   - its files come INSIDE HallowNAS.exe (build.ps1 embeds agent\ as resources): installing / updating it is the same SSH flow as a
//     Hallow service (incoming -> backup -> move in -> docker compose up -d --build -> /healthz, Roll back), checked by the allow-list;
//     .env is never copied, moved or overwritten, data (paired phones, alerts) stays
//   - the admin token: made here (32 random bytes), written to <agent folder>/config/admin-token on the NAS, kept on this PC only
//     encrypted for this Windows account (DPAPI). It is never sent: each admin request is signed with an HMAC-SHA256 of
//     "METHOD\nPATH\nX-Time\nsha256(body)" (X-Time + X-Admin-Sig), and only on the home network (the agent refuses it through the tunnel)
//   - the admin API: /api/status, /api/devices (list / remove), /api/pair-code, /api/protected, /api/containers/<name>/<action>, logs
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace HallowNAS
{
    [DataContract] public class AgentHost { [DataMember(Name = "uptime")] public double? Uptime; [DataMember(Name = "cpu")] public double? Cpu; [DataMember(Name = "mem")] public double? Mem; [DataMember(Name = "temp")] public double? Temp; }
    [DataContract] public class AgentVolume { [DataMember(Name = "name")] public string Name; [DataMember(Name = "usedBytes")] public long? UsedBytes; [DataMember(Name = "totalBytes")] public long? TotalBytes; [DataMember(Name = "fullAt")] public string FullAt; [DataMember(Name = "growthBytesPerDay")] public double? GrowthBytesPerDay; }
    [DataContract] public class AgentDrive { [DataMember(Name = "name")] public string Name; [DataMember(Name = "model")] public string Model; [DataMember(Name = "temp")] public int? Temp; [DataMember(Name = "health")] public string Health; }
    [DataContract] public class AgentContainer
    {
        [DataMember(Name = "name")] public string Name; [DataMember(Name = "image")] public string Image; [DataMember(Name = "state")] public string State;
        [DataMember(Name = "health")] public string Health; [DataMember(Name = "startedAt")] public string StartedAt; [DataMember(Name = "hallow")] public bool Hallow;
        [DataMember(Name = "updateAvailable")] public bool? UpdateAvailable; [DataMember(Name = "status")] public string Status; [DataMember(Name = "exitCode")] public int? ExitCode;
        [DataMember(Name = "protected")] public bool Protected; [DataMember(Name = "self")] public bool Self; [DataMember(Name = "canRollback")] public bool CanRollback;
        public bool Running { get { return State == "running"; } }
    }
    [DataContract] public class AgentSvc { [DataMember(Name = "id")] public string Id; [DataMember(Name = "version")] public string Version; [DataMember(Name = "latest")] public string Latest; [DataMember(Name = "healthy")] public bool Healthy; }
    [DataContract] public class AgentBackup { [DataMember(Name = "kind")] public string Kind; [DataMember(Name = "lastWrite")] public string LastWrite; [DataMember(Name = "sizeBytes")] public long? SizeBytes; }
    [DataContract] public class AgentAlert { [DataMember(Name = "id")] public string Id; [DataMember(Name = "level")] public string Level; [DataMember(Name = "kind")] public string Kind; [DataMember(Name = "text")] public string Text; [DataMember(Name = "since")] public string Since;
        [DataMember(Name = "key")] public long? Key; [DataMember(Name = "ack")] public AgentAck Ack; [DataMember(Name = "muted")] public bool Muted; }   // 1.2 reads key / ack / muted (agent 1.1)
    [DataContract] public class AgentAck { [DataMember(Name = "at")] public string At; [DataMember(Name = "by")] public string By; }
    [DataContract] public class AgentStatus
    {
        [DataMember(Name = "agent")] public string Agent; [DataMember(Name = "version")] public string Version; [DataMember(Name = "actions")] public bool Actions;
        [DataMember(Name = "features")] public string[] Features; [DataMember(Name = "fullPercent")] public int? FullPercent;   // agent 1.1
        public bool Has(string f) { return Features != null && Features.Contains(f); }
        [DataMember(Name = "host")] public AgentHost Host; [DataMember(Name = "volumes")] public AgentVolume[] Volumes; [DataMember(Name = "drives")] public AgentDrive[] Drives;
        [DataMember(Name = "containers")] public AgentContainer[] Containers; [DataMember(Name = "services")] public AgentSvc[] Services; [DataMember(Name = "backups")] public AgentBackup[] Backups;
        [DataMember(Name = "alerts")] public AgentAlert[] Alerts; [DataMember(Name = "dockerError")] public string DockerError;
    }
    [DataContract] public class AgentDevice { [DataMember(Name = "id")] public string Id; [DataMember(Name = "name")] public string Name; [DataMember(Name = "pairedAt")] public string PairedAt; [DataMember(Name = "lastSeen")] public string LastSeen; }
    [DataContract] public class AgentDevices { [DataMember(Name = "devices")] public AgentDevice[] Devices; }
    [DataContract] public class AgentPairCode { [DataMember(Name = "code")] public string Code; [DataMember(Name = "expiresAt")] public string ExpiresAt; [DataMember(Name = "ttlSeconds")] public int TtlSeconds; }
    [DataContract] public class AgentProtected { [DataMember(Name = "protected")] public string[] All; [DataMember(Name = "fixed")] public string[] Fixed; [DataMember(Name = "user")] public string[] User; }
    [DataContract] public class AgentReply
    {
        [DataMember(Name = "ok")] public bool Ok; [DataMember(Name = "error")] public string Error; [DataMember(Name = "message")] public string Message;
        [DataMember(Name = "updated")] public bool? Updated; [DataMember(Name = "updateAvailable")] public bool? UpdateAvailable; [DataMember(Name = "reason")] public string Reason;
    }

    // a pairing code to show (from the agent's admin API, or read from its log over SSH)
    public class PairingView { public string Code, Error; public DateTime Expires; public bool FromLog; }

    // what one look at the agent found
    public partial class AgentReading
    {
        public bool Reachable; public string Version, Error;     // its /healthz on the home network
        public bool HasKey, KeyOk; public string KeyProblem;      // the admin key this PC holds
        public AgentStatus Status; public List<AgentDevice> Devices = new List<AgentDevice>(); public AgentProtected Protected;
        public bool Installed { get { return Reachable; } }
        public bool Behind { get { var v = Parse.Ver(Version); return v != null && v < Parse.Ver(Agent.Version); } }
    }

    public static class Agent
    {
        public const string Version = "1.1", Key = "agent", Container = "hallow-nas-agent", DefaultDir = "/volume1/docker/hallow-nas-agent";
        public const int Port = 8095;

        // ================================================================ the agent's files (inside this exe)
        public static List<string> Files() { return Assembly.GetExecutingAssembly().GetManifestResourceNames().Where(n => n.StartsWith("agent/")).OrderBy(n => n, StringComparer.Ordinal).ToList(); }
        // writes them into <dir>\agent and returns that folder
        public static string Extract(string dir)
        {
            var root = Path.Combine(dir, "agent"); var full = Path.GetFullPath(root) + "\\";
            foreach (var n in Files())
            {
                var rel = n.Substring(6);
                if (!Regex.IsMatch(rel, @"^[A-Za-z0-9._-]+(/[A-Za-z0-9._-]+)*$") || rel.Split('/').Any(s => s == "..")) continue;
                var f = Path.GetFullPath(Path.Combine(root, rel.Replace('/', '\\')));
                if (!f.StartsWith(full, StringComparison.OrdinalIgnoreCase)) continue;
                Directory.CreateDirectory(Path.GetDirectoryName(f));
                using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(n)) using (var o = File.Create(f)) s.CopyTo(o);
            }
            return root;
        }

        // ================================================================ the admin token
        public static string NewToken() { var b = new byte[32]; using (var r = RandomNumberGenerator.Create()) r.GetBytes(b); return BitConverter.ToString(b).Replace("-", "").ToLowerInvariant(); }
        static readonly byte[] Entropy = Encoding.UTF8.GetBytes("Hallow NAS agent admin token");
        public static string Protect(string token)
        {
            if (string.IsNullOrEmpty(token)) return "";
            return Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(token), Entropy, DataProtectionScope.CurrentUser));
        }
        public static string Unprotect(string stored)
        {
            if (string.IsNullOrEmpty(stored)) return null;
            try { return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(stored), Entropy, DataProtectionScope.CurrentUser)); } catch { return null; }
        }

        // ================================================================ signing (the same text a phone signs; HMAC-SHA256 for the PC)
        public static string Sha256Hex(byte[] b) { using (var s = SHA256.Create()) return BitConverter.ToString(s.ComputeHash(b ?? new byte[0])).Replace("-", "").ToLowerInvariant(); }
        public static string Canonical(string method, string path, long time, byte[] body) { return method.ToUpperInvariant() + "\n" + path + "\n" + time + "\n" + Sha256Hex(body); }
        public static string Sign(string token, string message) { using (var h = new HMACSHA256(Encoding.UTF8.GetBytes(token))) return BitConverter.ToString(h.ComputeHash(Encoding.UTF8.GetBytes(message))).Replace("-", "").ToLowerInvariant(); }
        public static Func<long> Clock = () => (long)(DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds;
        static long lastTime; static readonly object timeLock = new object();
        // never the same X-Time twice (two identical requests in the same millisecond would look like a replay)
        public static long Time() { lock (timeLock) { var t = Clock(); if (t <= lastTime) t = lastTime + 1; lastTime = t; return t; } }

        public static T FromJson<T>(string json) where T : class
        {
            if (string.IsNullOrEmpty(json)) return null;
            try { using (var ms = new MemoryStream(Encoding.UTF8.GetBytes(json))) return (T)new DataContractJsonSerializer(typeof(T)).ReadObject(ms); } catch { return null; }
        }
        public static string Url(NasSettings s)
        {
            var h = (s.Host ?? "").Trim(); if (h.Length == 0) return null;
            if (h.Contains(":")) h = "[" + h + "]";
            return "http://" + h + ":" + s.AgentPort;
        }

        // "pairing code 12345678 (valid 10 minutes, until 2026-12-01T14:15:00.000Z)" - the newest one in the agent's log
        public static PairingView CodeFromLog(string log, DateTime nowUtc)
        {
            var ms = Regex.Matches(log ?? "", @"pairing code (\d{8}) \(valid 10 minutes, until ([0-9TZ:.\-]+)\)");
            if (ms.Count == 0) return new PairingView { Error = "The agent's log has no pairing code. Restart the agent (docker restart " + Container + ") for a new one." };
            var m = ms[ms.Count - 1]; DateTime until;
            if (!DateTime.TryParse(m.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out until)) until = nowUtc;
            if (until <= nowUtc) return new PairingView { Error = "The last pairing code in the agent's log has expired. Restart the agent (docker restart " + Container + ") for a new one." };
            return new PairingView { Code = m.Groups[1].Value, Expires = until, FromLog = true };
        }
        public static string Spaced(string code) { return code != null && code.Length == 8 ? code.Substring(0, 4) + " " + code.Substring(4) : code; }

        // ================================================================ installing / updating it (the same SSH steps as a service)
        public static UpdatePlan Prepare(Job j, SshClient ssh, ServiceDef d, Version from, string pcToken, bool newKey)
        {
            var p = new UpdatePlan { Def = d, Release = new ReleaseInfo { Tag = "agent " + Version, Service = Parse.Ver(Version) }, From = from, Stamp = Jobs.Stamp(), IsAgent = true };
            var s1 = j.Add("Unpack the Hallow NAS agent " + Version + " that comes with Hallow NAS");
            var s2 = j.Add("Read the agent's folder on the NAS");
            j.Begin(s1);
            List<string> names;
            try
            {
                p.LocalDir = Extract(Updater.FreshDir("agent"));
                names = Directory.GetFileSystemEntries(p.LocalDir).Select(Path.GetFileName).Where(n => !Jobs.Skip(n)).OrderBy(n => n, StringComparer.Ordinal).ToList();
            }
            catch (Exception e) { p.Error = "The agent's files couldn't be unpacked: " + Crash.NoPaths(e.Message); j.Fail(s1, p.Error); return p; }
            if (!names.Contains("docker-compose.yml") || !names.Contains("server.js")) { p.Error = "This Hallow NAS doesn't carry the agent's files."; j.Fail(s1, p.Error); return p; }
            j.Ok(s1, string.Join(", ", names));
            j.Begin(s2);
            if (!Allow.ValidRoot(d.NasDir)) { p.Error = "The agent's folder on the NAS isn't set (Settings > Phone access) - a full path at least three folders deep."; j.Fail(s2, p.Error); return p; }
            var r = ssh.Exec(Allow.Ls(d.NasDir), 30000);
            List<string> have;
            if (r.Ok) have = Jobs.LsNames(r.Out);
            else if (r.All.Contains("No such file or directory")) { have = new List<string>(); p.Fresh = true; }
            else { p.Error = Jobs.Why(r, ssh); j.Fail(s2, p.Error); return p; }
            if (!have.Contains("docker-compose.yml") && have.Any(n => n != Allow.Ns && n != "data" && n != "config"))
            { p.Error = d.NasDir + " has other files and no docker-compose.yml - it doesn't look like the agent's folder. Pick a new folder in Settings > Phone access."; j.Fail(s2, p.Error); return p; }
            if (have.Contains("config")) { var rc = ssh.Exec(Allow.Ls(d.NasDir + "/config"), 30000); p.NasHasToken = rc.Ok && Jobs.LsNames(rc.Out).Contains("admin-token"); }
            if (newKey || !p.NasHasToken || string.IsNullOrEmpty(pcToken))
            {
                p.NewToken = NewToken();
                var cd = Path.Combine(p.LocalDir, "config"); Directory.CreateDirectory(cd);
                File.WriteAllText(Path.Combine(cd, "admin-token"), p.NewToken + "\n", new UTF8Encoding(false));
                names.Add("config"); names = names.OrderBy(n => n, StringComparer.Ordinal).ToList();
            }
            p.Names = names;
            p.Replace = names.Where(have.Contains).ToList(); p.Add = names.Where(n => !have.Contains(n)).ToList();
            p.KeepOnNas = have.Where(n => !names.Contains(n) && n != Allow.Ns).ToList(); p.NasHasEnv = have.Contains(".env");
            j.Ok(s2, p.Fresh ? "the folder isn't there yet - it will be made" : Fmt.Count(have.Count, "item") + " there" + (p.NasHasEnv ? ", including .env (kept)" : ""));
            return p;
        }
        public static string PlanText(UpdatePlan p)
        {
            var d = p.Def; var sb = new StringBuilder();
            bool install = p.Fresh || p.From == null && p.Replace.Count == 0;
            sb.Append(install ? "Installs the Hallow NAS agent " + Version + " on the NAS.\n\n" : "Updates the Hallow NAS agent " + Parse.Show(p.From) + " → " + Version + ".\n\n");
            sb.Append("In " + d.NasDir + " on the NAS:\n");
            if (p.Fresh) sb.Append("•  Makes the folder\n");
            var files = p.Names.Where(n => n != "config").ToList();
            var rep = p.Replace.Where(n => n != "config").ToList(); var add = p.Add.Where(n => n != "config").ToList();
            if (rep.Count > 0) sb.Append("•  Replaces: " + string.Join(", ", rep) + "\n");
            if (add.Count > 0) sb.Append("•  Adds: " + string.Join(", ", add) + "\n");
            if (p.NewToken != null) sb.Append("•  Writes config/admin-token: a new admin key that only this PC keeps" + (p.NasHasToken ? " (the old one stops working)" : "") + "\n");
            var keep = new List<string>();
            keep.Add(p.NasHasEnv ? ".env" : "no .env yet - the agent runs with its defaults: read-only, no container actions (.env.example shows the settings)");
            keep.AddRange(p.KeepOnNas.Where(n => n != ".env").Select(n => n == "data" ? "data (paired phones, alerts)" : n == "config" ? "config (the admin key)" : n));
            sb.Append("•  Leaves as they are: " + string.Join(", ", keep) + "\n");
            if (p.Replace.Count > 0) sb.Append("•  Keeps the current files in " + Allow.Ns + "/backup-" + p.Stamp + " for Roll back\n");
            sb.Append("•  Then runs docker compose up -d --build and checks /healthz on port " + d.Port + "\n\n");
            sb.Append("The agent lists your Docker containers through the Docker socket (read-only until you set ALLOW_ACTIONS=true in its .env) and reads the NAS's /proc and /sys for its health. Nothing is deleted.");
            return sb.ToString();
        }
    }

    // the agent's API, signed with the admin token (home network only)
    public class AgentClient
    {
        readonly IHttp http; readonly string baseUrl, token;
        public AgentClient(IHttp h, string url, string adminToken) { http = h; baseUrl = url; token = adminToken; }
        public bool Ready { get { return baseUrl != null && !string.IsNullOrEmpty(token); } }
        public string Raw(string method, string path, string json, out int status)
        {
            status = 0; if (!Ready) return null;
            var body = json == null ? new byte[0] : Encoding.UTF8.GetBytes(json);
            var t = Agent.Time();
            var h = new Dictionary<string, string> { { "X-Time", t.ToString(System.Globalization.CultureInfo.InvariantCulture) }, { "X-Admin-Sig", Agent.Sign(token, Agent.Canonical(method, path, t, body)) } };
            return http.Send(method, baseUrl + path, h, body, method == "GET" && path.StartsWith("/api/status") ? 30000 : 15 * 60000, out status);
        }
        public T Call<T>(string method, string path, string json, out int status, out string error) where T : class
        {
            var text = Raw(method, path, json, out status); error = null;
            if (status == 200) { var o = Agent.FromJson<T>(text); if (o == null) error = "The agent gave an answer Hallow NAS couldn't read."; return o; }
            var r = Agent.FromJson<AgentReply>(text);
            error = r != null && !string.IsNullOrEmpty(r.Message) ? r.Message : status == 401 ? "The agent didn't accept this PC's admin key." : status <= 0 ? "The agent didn't answer." : "The agent answered " + status + ".";
            return null;
        }
    }
}
