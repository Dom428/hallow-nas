// Hallow NAS 1.1 tests: the Hallow NAS agent from the PC side. Same strict rules as NasTests.cs: the made-up NAS of the ssh / scp
// stand-ins, and a stand-in agent on 127.0.0.1 in this process (FakeAgent below) that checks every admin signature with the token
// the install wrote into the made-up NAS - so a request only works when the PC kept the same key it put there. No real NAS, no real
// agent, no network.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace HallowNAS.Tests
{
    // the agent's admin API, made up: /healthz once "docker compose" ran in its folder, the rest signed with the NAS's config/admin-token
    public class FakeAgent : IDisposable
    {
        readonly TcpListener l; public int Port; volatile bool stop;
        public string TokenFile, Deployed;   // the made-up NAS's admin-token; the file the ssh stand-in writes after compose
        public readonly List<string> Seen = new List<string>(), Bodies = new List<string>();
        public readonly List<string[]> Devices = new List<string[]> { new[] { "d01", "Made-up Pixel" }, new[] { "d02", "Made-up Tablet" } };
        public List<string> UserProtected = new List<string>();
        public bool ActionsOn = true, PairCodeFails;
        readonly HashSet<string> used = new HashSet<string>();
        public int BadSignatures;
        public FakeAgent()
        {
            l = new TcpListener(IPAddress.Loopback, 0); l.Start(); Port = ((IPEndPoint)l.LocalEndpoint).Port;
            new Thread(() => { while (!stop) { TcpClient c; try { c = l.AcceptTcpClient(); } catch { return; } new Thread(() => Serve(c)) { IsBackground = true }.Start(); } }) { IsBackground = true }.Start();
        }
        void Serve(TcpClient c)
        {
            try
            {
                using (c) using (var s = c.GetStream())
                {
                    var head = new StringBuilder(); int b; var last4 = "";
                    while ((b = s.ReadByte()) >= 0) { head.Append((char)b); last4 = (last4 + (char)b); if (last4.Length > 4) last4 = last4.Substring(1); if (last4 == "\r\n\r\n") break; }
                    var lines = head.ToString().Split(new[] { "\r\n" }, StringSplitOptions.None);
                    var first = lines[0].Split(' '); var method = first[0]; var path = first.Length > 1 ? first[1] : "/";
                    var hd = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var x in lines.Skip(1)) { var i = x.IndexOf(':'); if (i > 0) hd[x.Substring(0, i).Trim()] = x.Substring(i + 1).Trim(); }
                    int len = hd.ContainsKey("Content-Length") ? int.Parse(hd["Content-Length"]) : 0;
                    var body = new byte[len]; int got = 0; while (got < len) { var n = s.Read(body, got, len - got); if (n <= 0) break; got += n; }
                    var res = Handle(method, path, hd, body);
                    var bytes = Encoding.UTF8.GetBytes(res.Item2);
                    var h = Encoding.ASCII.GetBytes("HTTP/1.1 " + res.Item1 + " X\r\nContent-Length: " + bytes.Length + "\r\nConnection: close\r\nContent-Type: " + (res.Item2.StartsWith("{") ? "application/json" : "text/plain") + "\r\n\r\n");
                    s.Write(h, 0, h.Length); s.Write(bytes, 0, bytes.Length); s.Flush();
                }
            }
            catch { }
        }
        Tuple<int, string> Handle(string method, string path, Dictionary<string, string> hd, byte[] body)
        {
            if (path == "/healthz") return File.Exists(Deployed) ? Tuple.Create(200, "{\"ok\":true,\"app\":\"Hallow NAS agent\",\"version\":\"" + File.ReadAllText(Deployed).Trim().Replace(".0.0", ".0") + "\"}") : Tuple.Create(404, "not installed");
            // the signature, exactly as the real agent checks it (lib/auth.js)
            string time, sig; hd.TryGetValue("X-Time", out time); hd.TryGetValue("X-Admin-Sig", out sig);
            var token = File.Exists(TokenFile) ? File.ReadAllText(TokenFile).Trim() : null;
            long t = 0; var msg = time != null && long.TryParse(time, out t) ? Agent.Canonical(method, path, t, body) : null;
            lock (Seen)
            {
                if (token == null || msg == null || sig == null || Agent.Sign(token, msg) != sig || Math.Abs(t - Agent.Clock()) > 60000) { BadSignatures++; return Tuple.Create(401, "{\"error\":\"bad-signature\",\"message\":\"The admin signature doesn't match.\"}"); }
                if (!used.Add(msg)) return Tuple.Create(401, "{\"error\":\"replay\"}");
                Seen.Add(method + " " + path); Bodies.Add(Encoding.UTF8.GetString(body));
            }
            Match m;
            if (path == "/api/status") return Tuple.Create(200, "{\"agent\":\"Hallow NAS agent\",\"version\":\"1.0\",\"actions\":" + (ActionsOn ? "true" : "false") + ",\"host\":{\"uptime\":100,\"cpu\":12,\"mem\":40,\"temp\":null}," +
                "\"volumes\":[{\"name\":\"volume1\",\"usedBytes\":95,\"totalBytes\":100}],\"drives\":[],\"containers\":[" +
                "{\"name\":\"hallow-nas-agent\",\"image\":\"hallow-nas-agent:local\",\"state\":\"running\",\"health\":\"healthy\",\"startedAt\":null,\"hallow\":true,\"updateAvailable\":null,\"protected\":true,\"self\":true,\"canRollback\":false}," +
                "{\"name\":\"media\",\"image\":\"example/media:1\",\"state\":\"running\",\"health\":\"unhealthy\",\"startedAt\":\"2026-11-20T10:00:00Z\",\"hallow\":false,\"updateAvailable\":true,\"protected\":false,\"self\":false,\"canRollback\":true,\"extra\":{\"ignored\":1}}," +
                "{\"name\":\"cloudflared\",\"image\":\"cloudflare/cloudflared:latest\",\"state\":\"running\",\"health\":null,\"startedAt\":null,\"hallow\":false,\"updateAvailable\":false,\"protected\":true,\"self\":false,\"canRollback\":false}]," +
                "\"services\":[],\"backups\":[],\"alerts\":[{\"id\":\"container:media:unhealthy\",\"level\":\"warning\",\"kind\":\"container\",\"text\":\"media is unhealthy.\",\"since\":\"2026-12-01T10:00:00Z\"}," +
                "{\"id\":\"update:media\",\"level\":\"info\",\"kind\":\"update\",\"text\":\"A newer example/media:1 image is available for media.\",\"since\":\"2026-12-01T10:00:00Z\"}," +
                "{\"id\":\"volume:volume1\",\"level\":\"warning\",\"kind\":\"volume\",\"text\":\"volume1 is 95% full.\",\"since\":\"2026-12-01T10:00:00Z\"}]}");
            if (path == "/api/devices" && method == "GET") lock (Devices) return Tuple.Create(200, "{\"devices\":[" + string.Join(",", Devices.Select(d => "{\"id\":\"" + d[0] + "\",\"name\":\"" + d[1] + "\",\"pairedAt\":\"2026-11-28T10:00:00Z\",\"lastSeen\":null}")) + "]}");
            if ((m = Regex.Match(path, "^/api/devices/([A-Za-z0-9]+)$")).Success && method == "DELETE") lock (Devices) { var n = Devices.RemoveAll(d => d[0] == m.Groups[1].Value); return n > 0 ? Tuple.Create(200, "{\"ok\":true}") : Tuple.Create(404, "{\"error\":\"not-found\"}"); }
            if (path == "/api/pair-code" && method == "POST") return PairCodeFails ? Tuple.Create(500, "{\"error\":\"internal\"}") : Tuple.Create(200, "{\"code\":\"12345678\",\"expiresAt\":\"" + DateTime.UtcNow.AddMinutes(10).ToString("yyyy-MM-ddTHH:mm:ss.fffZ") + "\",\"ttlSeconds\":600}");
            if (path == "/api/protected")
            {
                if (method == "PUT") UserProtected = Regex.Matches(Encoding.UTF8.GetString(body), "\"([^\"]+)\"").Cast<Match>().Select(x => x.Groups[1].Value).Where(x => x != "names").ToList();
                return Tuple.Create(200, "{\"protected\":[\"hallow-nas-agent\",\"cloudflared\"" + string.Concat(UserProtected.Select(x => ",\"" + x + "\"")) + "],\"fixed\":[\"hallow-nas-agent\",\"cloudflared\"],\"user\":[" + string.Join(",", UserProtected.Select(x => "\"" + x + "\"")) + "]}");
            }
            if ((m = Regex.Match(path, @"^/api/containers/([^/]+)/logs\?tail=(\d+)$")).Success) return Tuple.Create(200, "made-up log line 1\nmade-up log line 2\n");
            if ((m = Regex.Match(path, "^/api/containers/([^/]+)/(start|stop|restart|check-update|update|rollback)$")).Success && method == "POST")
            {
                if (m.Groups[2].Value == "check-update") return Tuple.Create(200, "{\"ok\":true,\"updateAvailable\":true}");
                if (!ActionsOn) return Tuple.Create(403, "{\"error\":\"read-only\",\"message\":\"Container actions are off: the agent runs read-only.\"}");
                return Tuple.Create(200, "{\"ok\":true,\"updated\":true}");
            }
            return Tuple.Create(404, "{\"error\":\"not-found\"}");
        }
        public void Dispose() { stop = true; try { l.Stop(); } catch { } }
    }

    public static partial class Run
    {
        static FakeAgent FA;   // made in StandIns(), so every test's settings point at it (never at a real port 8095 on this PC)
        const string AgentDir = "/volume1/docker/hallow-nas-agent";
        static NasSettings AgentSettings() { return TestSettings(); }

        static void AgentTests()
        {
            try { AgentUnits(); AgentInstall(); AgentApi(); }
            finally { Ask.Answer = null; }
        }

        static void AgentUnits()
        {
            var t = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
            Ok(Agent.Sign(t, Agent.Canonical("POST", "/api/pair-code", 1764597600000, new byte[0])) == "0a0fa999efac8916700c62933e6d7735008974e1b33ac2a697cb59b9ce2b57e1"
                && Agent.Sign(t, Agent.Canonical("PUT", "/api/protected", 1764597600000, Encoding.UTF8.GetBytes("{\"names\":[\"media\"]}"))) == "1f16605427a1574d9b6a0c562866d742af4fb89fb2881d4e122219d39432f107",
                "admin signature: the same HMAC-SHA256 vectors as the agent's own tests (agent\\test\\auth.test.mjs)");
            long a = Agent.Time(), b = Agent.Time(); Ok(b > a, "X-Time never repeats (two quick requests can't look like a replay)");
            var tok = Agent.NewToken(); var prot = Agent.Protect(tok);
            Ok(Regex.IsMatch(tok, "^[0-9a-f]{64}$") && !prot.Contains(tok) && Agent.Unprotect(prot) == tok && Agent.Unprotect("garbage") == null, "the admin token: 32 random bytes, kept only DPAPI-encrypted for this Windows account");
            // the agent's files inside the exe = the repo's agent folder (without its tests)
            var repo = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(typeof(Run).Assembly.Location), @"..\agent"));
            var want = Directory.Exists(repo) ? Directory.GetFiles(repo, "*", SearchOption.AllDirectories).Select(f => f.Substring(repo.Length + 1).Replace('\\', '/')).Where(f => !Regex.IsMatch(f, "^(test|data|config|node_modules)/")).OrderBy(f => f, StringComparer.Ordinal).ToList() : new List<string>();
            var have = Agent.Files().Select(n => n.Substring(6)).ToList();
            var x = Agent.Extract(Updater.FreshDir("agent-test"));
            Ok(want.Count >= 8 && have.SequenceEqual(want) && want.All(f => File.ReadAllBytes(Path.Combine(x, f.Replace('/', '\\'))).SequenceEqual(File.ReadAllBytes(Path.Combine(repo, f.Replace('/', '\\'))))) && !have.Any(f => f.StartsWith("test/")),
                "the agent's files come inside the exe, byte for byte the repo's agent folder (no tests)" + (have.SequenceEqual(want) ? "" : ": " + string.Join(",", have) + " vs " + string.Join(",", want)));
            var server = File.ReadAllText(Path.Combine(x, "server.js"));
            Ok(server.Contains("export const VERSION = '" + Agent.Version + "';") && File.ReadAllText(Path.Combine(x, "package.json")).Contains("\"version\": \"" + Agent.Version + ".0\""), "the agent's version (" + Agent.Version + ") matches its server.js and package.json");
            var compose = File.ReadAllText(Path.Combine(x, "docker-compose.yml"));
            Ok(compose.Contains("/var/run/docker.sock:/var/run/docker.sock:ro") && compose.Contains("ALLOW_ACTIONS: \"${ALLOW_ACTIONS:-false}\"") && compose.Contains("\"8095:8095\"") && compose.Contains("container_name: hallow-nas-agent") && compose.Contains("read_only: true"), "its compose file: socket read-only, actions off by default, port 8095, read-only container");
            // settings: an older file gets the agent's defaults
            var path = Path.Combine(Dir, "settings.json");
            File.WriteAllText(path, "{\"Host\":\"nas.test\"}"); var s = NasSettings.Load(); File.Delete(path);
            Ok(s.AgentEnabled && s.AgentDir == AgentDir && s.AgentPort == 8095 && s.AgentKey == "" && s.AlertContainers, "an older settings file loads with the agent's safe defaults");
            // the allow-list: the agent's folder is one more service folder, nothing else
            var c = Allow.Context(AgentSettings()); var I = AgentDir + "/.hallow-nas/incoming-20261201-101010";
            var good = new[] { Allow.Ls(AgentDir), Allow.Ls(AgentDir + "/config"), Allow.Mkdir(I), Allow.Compose(AgentDir, false), Allow.Logs(Agent.Container, 200, false), Allow.Mv(new[] { I + "/server.js", I + "/config" }, AgentDir + "/") + " && " + Allow.Rmdir(I) };
            Ok(good.All(g => Allow.Check(g, c) == null) && Allow.CheckUpload(I + "/", c) == null, "the agent's install / update commands are on the allow-list");
            Ok(Allow.Check("mv -- '" + AgentDir + "/.env' '" + AgentDir + "/.hallow-nas/backup-1/'", c) != null && Allow.Check("mv -- '" + AgentDir + "/data' '" + AgentDir + "/.hallow-nas/backup-1/'", c) != null && Allow.Check("mv -- '" + I + "/x' '" + AgentDir + "/.env'", c) != null
                && Allow.Check("docker restart -- 'media'", c) != null && Allow.Check("docker logs --tail 60 -- 'media' 2>&1", c) != null, "...but never its .env or data, and no other container's commands over SSH");
            var off = AgentSettings(); off.AgentEnabled = false;
            Ok(Allow.Check(Allow.Ls(AgentDir), Allow.Context(off)) != null, "with Phone access off, the agent's folder isn't allowed either");
            var lg = "x\nHallow NAS agent: pairing code 11112222 (valid 10 minutes, until 2026-12-01T10:10:00.000Z)\nHallow NAS agent: pairing code 33334444 (valid 10 minutes, until 2026-12-01T10:20:00.000Z) - type it\n";
            var pv = Agent.CodeFromLog(lg, new DateTime(2026, 12, 1, 10, 15, 0, DateTimeKind.Utc));
            Ok(pv.Code == "33334444" && pv.FromLog && Agent.CodeFromLog(lg, new DateTime(2026, 12, 1, 10, 25, 0, DateTimeKind.Utc)).Error.Contains("expired") && Agent.CodeFromLog("nothing", DateTime.UtcNow).Error != null, "the pairing code from the agent's log: the newest one, unless it has expired");
            Ok(Controller.ParseNames("dns, media;  bad!name\nmedia") .SequenceEqual(new[] { "dns", "media" }), "the protected list: container names only");
        }

        static void AgentInstall()
        {
            var s = AgentSettings();
            var c = new Controller(new RealRunner(), new RealHttp(), new FakeGames(), s, false); c.Ssh.TrustOverride = true;
            var t = 0; Jobs.Now = () => new DateTime(2026, 12, 1, 12, 0, 0).AddSeconds(t++); c.Now = Jobs.Now;
            c.Apply(c.Read(true));
            Ok(c.R.Agent != null && !c.R.Agent.Reachable && !c.R.Agent.HasKey, "before the install: the agent doesn't answer and this PC has no admin key");
            // Not now: nothing changes
            File.Delete(LogFile); AskSpec seen = null; Ask.Answer = a => { seen = a; return false; };
            Ok(c.StartAgent(false) == null && Pump(() => !c.Busy, 30000) && seen != null && seen.Title == "Install the Hallow NAS agent on the NAS?" && seen.Text.Contains("Makes the folder") && seen.Text.Contains("Writes config/admin-token") && seen.Text.Contains("no .env yet"),
                "Install: the dialog lists the folder, the files, the new admin key and that there's no .env yet");
            Ok(c.Job.Cancelled && !NasHas(AgentDir) && Logged().Where(l => l.StartsWith("ssh\t")).All(l => l.StartsWith("ssh\tls -1Ap")) && c.S.AgentKey == "", "Not now: nothing on the NAS, no key kept");
            Pump(() => !c.Checking, 20000);
            // Install
            File.Delete(LogFile); Ask.Answer = a => true;
            c.StartAgent(false); Pump(() => !c.Busy, 60000); Pump(() => !c.Checking, 20000);
            var tokenOnNas = NasFile(AgentDir + "/config/admin-token");
            Ok(c.Job.Done && !c.Job.Failed && NasHas(AgentDir + "/server.js") && NasHas(AgentDir + "/lib/docker.js") && NasHas(AgentDir + "/Dockerfile") && NasHas(AgentDir + "/.env.example") && !NasHas(AgentDir + "/test") && !NasHas(AgentDir + "/.env"),
                "Install: the agent's files are in its folder on the NAS (no tests, no .env)" + (c.Job.Failed ? ": " + string.Join(" / ", c.Job.Steps.Where(x => x.State == "failed").Select(x => x.Detail)) : ""));
            Ok(tokenOnNas != null && Regex.IsMatch(tokenOnNas.Trim(), "^[0-9a-f]{64}$") && c.AgentToken == tokenOnNas.Trim() && !File.ReadAllText(Path.Combine(Dir, "settings.json")).Contains(tokenOnNas.Trim()), "the admin key: written to config/admin-token on the NAS, kept on this PC only encrypted (never in settings.json as is)");
            Ok(DeployedVersion("hallow-nas-agent", "?") == Agent.Version + ".0" && c.Job.Steps.Last().Detail.Contains(Agent.Version) && c.R.Agent.Reachable && c.R.Agent.KeyOk, "docker compose up -d --build in its folder, /healthz answers " + Agent.Version + ", and the agent accepts this PC's key");
            Ok(!NasHas(AgentDir + "/.hallow-nas/incoming-" + c.Job.Record.Stamp) && !c.Job.Record.CanRollBack, "a first install leaves no incoming folder and has nothing to roll back to");
            CheckLogged("the agent install");
            // update: .env (and data) stay, the previous files go to backup, Roll back works
            var envText = "ALLOW_ACTIONS=true\nPROTECTED=cloudflared,made-up-db\n";
            File.WriteAllText(Path.Combine(Nas, @"volume1\docker\hallow-nas-agent\.env"), envText);
            Directory.CreateDirectory(Path.Combine(Nas, @"volume1\docker\hallow-nas-agent\data")); File.WriteAllText(Path.Combine(Nas, @"volume1\docker\hallow-nas-agent\data\devices.json"), "{\"devices\":[]}");
            File.WriteAllText(Path.Combine(Nas, @"volume1\docker\hallow-nas-agent\server.js"), "// the older agent");
            File.Delete(LogFile); seen = null; Ask.Answer = a => { seen = a; return true; };
            c.StartAgent(false); Pump(() => !c.Busy, 60000); Pump(() => !c.Checking, 20000);
            Ok(seen != null && seen.Title == "Update the Hallow NAS agent?" && seen.Text.Contains("Replaces:") && seen.Text.Contains("Leaves as they are: .env, config (the admin key), data (paired phones, alerts)") && !seen.Text.Contains("admin-token"), "Update: the dialog lists what's replaced and keeps .env and data (and the admin key)");
            var bk = AgentDir + "/.hallow-nas/backup-" + c.Job.Record.Stamp;
            Ok(c.Job.Done && !c.Job.Failed && NasFile(AgentDir + "/.env") == envText && NasFile(AgentDir + "/data/devices.json") == "{\"devices\":[]}" && NasFile(bk + "/server.js") == "// the older agent" && NasFile(AgentDir + "/config/admin-token") == tokenOnNas,
                "Update: .env and data untouched, the previous files kept in .hallow-nas/backup-<time>, the same admin key");
            File.Delete(LogFile);
            Ok(c.StartRollback(Agent.Key) == null && Pump(() => !c.Busy, 60000) && c.Job.Kind == "rollback" && c.Job.Done && !c.Job.Failed && NasFile(AgentDir + "/server.js") == "// the older agent" && NasFile(AgentDir + "/.env") == envText, "Roll back puts the previous agent back (.env untouched)");
            Pump(() => !c.Checking, 20000);
            CheckLogged("the agent update and rollback");
            // a new admin key: the old config goes to backup, the PC keeps the new one, the agent accepts it
            File.Delete(LogFile); Ask.Answer = a => { seen = a; return true; };
            c.StartAgent(true); Pump(() => !c.Busy, 60000); Pump(() => !c.Checking, 20000);
            var tok2 = NasFile(AgentDir + "/config/admin-token");
            Ok(seen.Title == "Make a new admin key for the agent?" && seen.Text.Contains("the old one stops working") && tok2 != tokenOnNas && c.AgentToken == tok2.Trim() && NasFile(AgentDir + "/.hallow-nas/backup-" + c.Job.Record.Stamp + "/config/admin-token") == tokenOnNas && c.R.Agent.KeyOk,
                "Make a new admin key: a new config/admin-token (the old one kept aside), this PC holds it, the agent accepts it");
            CheckLogged("the new admin key");
            // no SSH: refused before anything starts
            var ns = AgentSettings(); ns.User = ""; var noSsh = new Controller(new RealRunner(), new RealHttp(), new FakeGames(), ns, false);
            var why = noSsh.StartAgent(false); Ok(why != null && why.Contains("SSH") && noSsh.Job == null, "installing needs SSH");
            Ask.Answer = null;
        }

        static void AgentApi()
        {
            var s = AgentSettings(); s.AgentKey = Agent.Protect(NasFile(AgentDir + "/config/admin-token").Trim());
            var c = new Controller(new RealRunner(), new RealHttp(), new FakeGames(), s, false); c.Ssh.TrustOverride = true;
            c.Apply(c.Read(true));
            var a = c.R.Agent;
            Ok(a.Reachable && a.KeyOk && a.Status.Containers.Length == 3 && a.Status.Containers[1].UpdateAvailable == true && a.Status.Containers[1].CanRollback && a.Devices.Count == 2 && a.Protected.Fixed.Contains("cloudflared"), "the agent's status, paired phones and protected list (signed with this PC's key)");
            Ok(c.AlertsNow.Any(x => x.Key == "agent:container:media:unhealthy" && x.Kind == "container") && c.AlertsNow.Any(x => x.Key == "agent:update:media" && x.Kind == "image" && !x.Red) && !c.AlertsNow.Any(x => x.Key == "agent:volume:volume1"),
                "the agent's alerts join the Overview's (containers, image updates; volumes only when SSH has no reading of its own)");
            var noSsh = Alerts.FromAgent(s, a, false, new List<Alert>());
            Ok(noSsh.Any(x => x.Key == "agent:volume:volume1" && x.Kind == "full"), "...and without SSH the agent's volume alert is used");
            s.LastAlertKeys = null; s.AlertContainers = false;
            Ok(!(Alerts.Notice(s, c.AlertsNow.Where(x => x.Kind == "container").ToList(), false) ?? "").Contains("media"), "container alerts can be switched off (Settings > Alerts)");
            s.AlertContainers = true;
            // pairing code
            c.GetPairCode(); Pump(() => !c.PairingBusy, 20000);
            Ok(c.Pairing.Code == "12345678" && !c.Pairing.FromLog && c.Pairing.Expires > DateTime.UtcNow, "Get a pairing code: from the agent (admin key)");
            FA.PairCodeFails = true; File.WriteAllText(Path.Combine(Replies, "logs.txt"), "Hallow NAS agent: pairing code 87654321 (valid 10 minutes, until " + DateTime.UtcNow.AddMinutes(5).ToString("yyyy-MM-ddTHH:mm:ss.fffZ") + ")\n");
            File.Delete(LogFile); c.GetPairCode(); Pump(() => !c.PairingBusy, 20000); FA.PairCodeFails = false;
            Ok(c.Pairing.Code == "87654321" && c.Pairing.FromLog && Logged().Any(l => l == "ssh\tdocker logs --tail 200 -- 'hallow-nas-agent' 2>&1"), "...or, when the agent can't give one, the newest code in its log (docker logs over SSH)");
            // removing a phone asks first
            int before = FA.Seen.Count;
            Ask.Answer = x => false; c.RemovePhone("d02", "Made-up Tablet"); Pump(() => false, 300);
            Ok(FA.Seen.Count == before, "Remove a phone: Not now sends nothing");
            Ask.Answer = x => true; c.RemovePhone("d02", "Made-up Tablet"); Pump(() => c.R.Agent.Devices.Count == 1 && !c.Checking, 20000);
            Ok(FA.Seen.Contains("DELETE /api/devices/d02") && c.R.Agent.Devices.Count == 1, "Remove: the phone is removed from the agent");
            // container actions: each asks first; check-update doesn't (it only reads)
            var asked = new List<AskSpec>(); Ask.Answer = x => { asked.Add(x); return false; };
            c.ContainerAction("media", "restart"); Pump(() => false, 300);
            Ok(asked.Count == 1 && asked[0].Title == "Restart media?" && !FA.Seen.Any(x => x.Contains("/containers/media/restart")), "Restart asks first; Not now sends nothing");
            Ask.Answer = x => { asked.Add(x); return true; };
            foreach (var act in new[] { "restart", "stop", "start", "update", "rollback" }) { c.ContainerAction("media", act); Pump(() => !c.ContainersBusy.Contains("media"), 10000); Pump(() => !c.Checking, 20000); }
            Ok(new[] { "restart", "stop", "start", "update", "rollback" }.All(x => FA.Seen.Contains("POST /api/containers/media/" + x)) && asked.Count == 6 && asked.First(x => x.Title == "Stop media?").Tone == AskTone.Danger && asked.Any(x => x.Title == "Update media's image?" && x.Text.Contains("kept for Roll back")),
                "start / stop / restart / update / roll back: each asked in the app's own dialog (stop in red), then sent to the agent signed");
            asked.Clear(); c.ContainerAction("media", "check-update"); Pump(() => !c.ContainersBusy.Contains("media"), 10000); Pump(() => !c.Checking, 20000);
            Ok(asked.Count == 0 && FA.Seen.Contains("POST /api/containers/media/check-update") && c.Message.Contains("newer"), "check for an update only reads - no dialog");
            FA.ActionsOn = false; c.ContainerAction("media", "restart"); Pump(() => !c.ContainersBusy.Contains("media"), 10000); Pump(() => !c.Checking, 20000); FA.ActionsOn = true;
            Ok(c.Message.Contains("read-only"), "a read-only agent's refusal is shown as it says it");
            // the protected list, logs
            c.SaveProtected("dns, made-up-db;  bad!name"); Pump(() => c.R.Agent.Protected != null && c.R.Agent.Protected.User != null && c.R.Agent.Protected.User.Length == 2 && !c.Checking, 20000);
            Ok(FA.UserProtected.SequenceEqual(new[] { "dns", "made-up-db" }) && c.R.Agent.Protected.User.SequenceEqual(new[] { "dns", "made-up-db" }), "the protected list is saved in the agent (so phones respect it too)");
            c.ContainerLogs("media"); Pump(() => c.LogsShown.ContainsKey("c:media"), 10000);
            Ok(c.LogsShown["c:media"].Contains("made-up log line 2"), "a container's log through the agent");
            Ok(FA.BadSignatures == 0, "every request was signed with the key the install put on the NAS");
            // a key the agent doesn't know
            var wrong = AgentSettings(); wrong.AgentKey = Agent.Protect(Agent.NewToken());
            var cw = new Controller(new RealRunner(), new RealHttp(), new FakeGames(), wrong, false); var rw = cw.ReadAgent();
            Ok(rw.Reachable && !rw.KeyOk && rw.KeyProblem.Contains("Make a new admin key"), "a key the agent doesn't accept says how to fix it");
            // status.json and the pipe: counts and states only
            var j = c.StatusJson();
            Ok(j.Contains("\"agent\":true") && j.Contains("\"phones\":1") && j.Contains("\"agentKeyOk\":true") && !j.Contains("Made-up Pixel") && !j.Contains("media"), "status.json: the agent's state and the number of phones - no names, containers or address");
            Ok(c.Open("docker") == "no window" && c.Open("phone") == "no window" && c.Command("menu").Contains("\"docker\"") && c.Command("menu").Contains("\"phone\""), "pipe: open docker / open phone and the menu items");
            Ask.Answer = null;
        }
    }
}
