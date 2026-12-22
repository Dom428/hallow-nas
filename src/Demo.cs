// Hallow NAS - a made-up NAS for --snap: canned answers in the shapes df / docker ps / smartctl / the health endpoints print, given
// in-process. Nothing is started, nothing goes over the network, and none of it is anybody's real NAS, address, account or files.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace HallowNAS
{
    public enum DemoCase { Healthy, DriveWarning, ServiceDown, UpdateAvailable }

    public class DemoRunner : IRunner
    {
        public DemoCase Case; public readonly List<string> Commands = new List<string>(); public readonly HashSet<string> Removed = new HashSet<string>();
        public bool Mounted;   // 1.4: Places has android-app and the override (Places14.cs)
        public DemoRunner(DemoCase c) { Case = c; }
        public ProcResult Run(string exe, IList<string> args, int timeoutMs)
        {
            var name = System.IO.Path.GetFileName(exe).ToLowerInvariant();
            if (name == "ssh-keyscan.exe") return new ProcResult { Exit = 0, Out = "nas.example ssh-ed25519 AAAAC3NzaC1lZDI1NTE5AAAAIDemoDemoDemoDemoDemoDemoDemoDemoDemoDemoDemo\n" };
            var cmd = args.Count > 0 ? args[args.Count - 1] : ""; Commands.Add(cmd);
            if (name == "scp.exe") return new ProcResult { Exit = 0 };
            if (cmd.StartsWith("echo '##df'")) return new ProcResult { Exit = 0, Out = Demo.ProbeText(Case) };
            if (cmd.Contains("smartctl --scan")) return new ProcResult { Exit = 0, Out = "/dev/sata1 -d sat # /dev/sata1 [SAT], ATA device\n/dev/sata2 -d sat # /dev/sata2 [SAT], ATA device\n/dev/nvme0 -d nvme # /dev/nvme0, NVMe device\n" };
            if (cmd.Contains("smartctl -H")) return new ProcResult { Exit = 0, Out = Demo.SmartText(cmd, Case) };
            // 1.4: Places' docker-compose.override.yml (only once android-app is set up - Mounted)
            if (cmd.StartsWith("cat -- ") && cmd.Contains(Places14.Override)) return Mounted ? new ProcResult { Exit = 0, Out = Places14.OverrideText(Demo.Settings().Service("places")) } : new ProcResult { Exit = 1, Out = "cat: x: No such file or directory\n" };
            if (cmd.StartsWith("cat -- ")) return new ProcResult { Exit = 0, Out = "{\"platform\":\"android\",\"version\":\"" + (cmd.Contains("assist") ? "1.3" : Case == DemoCase.UpdateAvailable ? "1.1" : "1.2") + "\",\"file\":\"x.apk\"}" };
            // 1.2: the old copies in .hallow-nas (Storage) - made-up folder names and sizes; a deleted one is gone from the next list
            if (cmd.StartsWith("ls -1Ap") && cmd.Contains("/.hallow-nas'"))
            {
                if (cmd.Contains("hallow-places")) return new ProcResult { Exit = 0, Out = string.Join("", new[] { "backup-20261115-090200/", "backup-20261201-140512/", "incoming-20261201-140512/", "undone-20261120-101500/", "notes.txt" }.Where(x => !Removed.Any(r => x.StartsWith(r))).Select(x => x + "\n")) };
                if (cmd.Contains("hallow-nas-agent")) return new ProcResult { Exit = 0, Out = Removed.Contains("backup-20261128-183000") ? "" : "backup-20261128-183000/\n" };
                return new ProcResult { Exit = 2, Err = "ls: cannot access 'x': No such file or directory\n" };
            }
            if (cmd.StartsWith("du -sk -- ")) { var n = cmd.Contains("incoming") ? 412 : cmd.Contains("undone") ? 1840 : cmd.Contains("agent") ? 96 : cmd.Contains("20261115") ? 1792 : 1836; return new ProcResult { Exit = 0, Out = n * 1024 + "\t" + cmd.Substring(10).Replace(" 2>&1", "").Trim('\'') + "\n" }; }
            if (cmd.StartsWith("rm -rf -- ")) { var m = System.Text.RegularExpressions.Regex.Match(cmd, @"/([a-z]+-\d{8}-\d{6})'$"); if (m.Success) Removed.Add(m.Groups[1].Value); return new ProcResult { Exit = 0 }; }
            if (cmd.StartsWith("ls -1Ap") && Mounted && cmd.EndsWith("/hallow-places' 2>&1")) return new ProcResult { Exit = 0, Out = ".env\n.hallow-nas/\nDockerfile\nandroid-app/\ndocker-compose.override.yml\ndocker-compose.yml\nlib/\npackage.json\npublic/\nserver.js\n" };
            if (cmd.StartsWith("ls -1Ap")) return new ProcResult { Exit = 0, Out = cmd.Contains("backup-") ? "Dockerfile\ndocker-compose.yml\nlib/\npackage.json\npublic/\nserver.js\n" : cmd.Contains("android-app") || cmd.Contains("/app'") ? "latest.json\nHallowAssist-1.3.apk\n" : ".env\n.hallow-nas/\nDockerfile\ndocker-compose.yml\nlib/\npackage.json\npublic/\nserver.js\n" };
            if (cmd.Contains("docker logs")) return new ProcResult { Exit = 0, Out = Demo.LogText };
            if (cmd.Contains("compose up")) return new ProcResult { Exit = 0, Out = " Container hallow-places  Recreated\n Container hallow-places  Started\n" };
            return new ProcResult { Exit = 0 };
        }
    }

    public class DemoHttp : IHttp
    {
        public DemoCase Case; public DemoHttp(DemoCase c) { Case = c; }
        public string Get(string url, string accept, int timeoutMs, out int status)
        {
            status = 200;
            if (url.Contains(":8091/app/latest.json")) return Case == DemoCase.UpdateAvailable ? "{\"platform\":\"android\",\"version\":\"1.1\",\"file\":\"HallowPlaces-1.1.apk\"}" : "{\"platform\":\"android\",\"version\":\"1.2\",\"file\":\"HallowPlaces-1.2.apk\"}";   // 1.4
            if (url.Contains(":8091/") || url.Contains("places.")) return "{\"ok\":true,\"app\":\"Hallow Places\",\"version\":\"1.2\"}";
            if (url.Contains(":8090/") || url.Contains("assist.")) { if (Case == DemoCase.ServiceDown) { status = -1; return null; } return "{\"ok\":true,\"app\":\"Hallow Assist relay\",\"version\":\"1.3\"}"; }
            if (url.Contains("/releases/latest")) return url.Contains("hallow-places") ? Demo.Release(Case == DemoCase.UpdateAvailable ? "v1.3" : "v1.2") : Demo.Release("v1.15.1");
            if (url.Contains("/contents/")) return "{\"version\":\"" + (url.Contains("hallow-places") ? (Case == DemoCase.UpdateAvailable ? "1.3.0" : "1.2.0") : "1.3.0") + "\"}";
            if (url.Contains(":8095/")) { if (!AgentInstalled) { status = -1; return null; } return "{\"ok\":true,\"app\":\"Hallow NAS agent\",\"version\":\"" + AgentVersion + "\"}"; }
            status = 404; return null;
        }
        public string Download(string url, string file) { return "Not in --snap."; }
        // 1.1: the made-up Hallow NAS agent (its /healthz is a Get above-style answer here too)
        public bool AgentInstalled = true, AgentActions = true; public string AgentVersion = Agent.Version;
        public bool Muted; public int FullPercent = 90; public readonly List<string> Sent = new List<string>();   // 1.2
        public string Send(string method, string url, IDictionary<string, string> headers, byte[] body, int timeoutMs, out int status)
        {
            status = 200;
            if (!AgentInstalled) { status = -1; return null; }
            var p = url.Substring(url.IndexOf('/', 8));
            if (p == "/api/status") return Demo.AgentStatusJson(Case, AgentActions, AgentVersion, Muted, FullPercent);
            if (p == "/api/devices") return "{\"devices\":[{\"id\":\"d01\",\"name\":\"Pixel 9\",\"pairedAt\":\"2026-11-28T18:20:00.000Z\",\"lastSeen\":\"2026-12-01T13:58:00.000Z\"},{\"id\":\"d02\",\"name\":\"Galaxy Tab S9\",\"pairedAt\":\"2026-11-30T09:12:00.000Z\",\"lastSeen\":\"2026-11-30T21:40:00.000Z\"}]}";
            if (p == "/api/protected") return "{\"protected\":[\"hallow-nas-agent\",\"cloudflared\",\"dns-filter\"],\"fixed\":[\"hallow-nas-agent\",\"cloudflared\"],\"user\":[\"dns-filter\"]}";
            if (p == "/api/pair-code") return "{\"code\":\"48210937\",\"expiresAt\":\"" + Demo.Today.AddMinutes(10).ToString("yyyy-MM-ddTHH:mm:ss.000Z") + "\",\"ttlSeconds\":600}";
            if (p.Contains("/logs")) return p.Contains("timestamps=1") ? (p.Contains("since=") ? "" : Demo12.StampedLog(p.Contains("tail=200") ? 60 : 60)) : Demo.MediaLog;
            // 1.2: what the agent 1.1 adds
            if (p.StartsWith("/api/history")) return Demo12.History(p.Contains("range=7d") ? "7d" : "24h", Case);
            if (p == "/api/storage") return Demo12.Storage(Case, FullPercent);
            if (p.StartsWith("/api/alerts?")) return Demo12.Centre(Case, Muted);
            if (p == "/api/settings")
            {
                var b = body == null ? "" : System.Text.Encoding.UTF8.GetString(body); Sent.Add(method + " " + p + " " + b);
                var m = System.Text.RegularExpressions.Regex.Match(b, "\"fullPercent\":(\\d+)"); if (method == "PUT" && m.Success) FullPercent = int.Parse(m.Groups[1].Value);
                return "{\"fullPercent\":" + FullPercent + ",\"soonDays\":30}"; }
            if (p.StartsWith("/api/alerts/")) { Sent.Add(method + " " + p + " " + (body == null ? "" : System.Text.Encoding.UTF8.GetString(body))); return "{\"ok\":true,\"acked\":1}"; }
            if (p.StartsWith("/api/containers/")) return "{\"ok\":true,\"updateAvailable\":false}";
            status = 404; return "{\"error\":\"not-found\"}";
        }
    }

    public static class Demo
    {
        public static readonly DateTime Today = new DateTime(2026, 12, 1, 14, 5, 0);
        public static NasSettings Settings()
        {
            var s = NasSettings.Fix(new NasSettings { NasName = "Demo NAS", Host = "nas.example", User = "demo", KeyFile = @"C:\Demo\.ssh\hallow_nas" });
            s.Service("places").PublicUrl = "https://places.example.com"; s.Service("places").AppFolder = "/volume1/@docker/volumes/hallow-places-data/_data/app";
            s.Service("places").AppStaging = @"C:\Demo\OneDrive\Hallow Places for Android\for the NAS app folder";
            s.Service("assist").PublicUrl = "https://assist.example.com"; s.Service("assist").AppStaging = @"C:\Demo\OneDrive\Hallow Assist for Android\for the relay app folder";
            s.Backups[0].Path = @"\\nas.example\backup\Hallow Keys"; s.Backups[1].Path = @"\\nas.example\backup\Hallow Financials";
            s.Backups[2].Path = @"\\nas.example\photo\Hallow Photos"; s.Backups[3].Path = @"\\nas.example\backup\Hallow Vault";
            return s;
        }
        public static string ProbeText(DemoCase c)
        {
            var v2used = c == DemoCase.DriveWarning ? 3510000000L : 1210000000L;
            var lines = new List<string> {
                "##df", "Filesystem 1024-blocks Used Available Capacity Mounted on", "/dev/mmcblk0p8 7864320 2516582 5347738 33% /", "tmpfs 4045880 1204 4044676 1% /tmp",
                "/dev/mapper/ug_7F3A_1-volume1 7752184832 4496267202 3255917630 58% /volume1",
                "/dev/mapper/ug_7F3A_2-volume2 3876092416 " + v2used + " " + (3876092416L - v2used) + " " + (int)(100.0 * v2used / 3876092416L) + "% /volume2",
                "overlay 7752184832 4496267202 3255917630 58% /volume1/@docker/overlay2/3f1c/merged",
                "##uptime", "1123200.42 4300211.10", "##load", "0.84 0.62 0.55 2/611 31337", "##cpu", "4",
                "##mem", "MemTotal:        8091760 kB", "MemAvailable:    5021440 kB", "##temp", "46000", "51500", "##docker" };
            lines.Add("hallow-places|running|Up 13 days (healthy)|hallow-places:local|2 weeks ago");
            lines.Add(c == DemoCase.ServiceDown ? "hallow-assist|exited|Exited (1) 2 hours ago|hallow-assist-relay:local|3 weeks ago" : "hallow-assist|running|Up 13 days (healthy)|hallow-assist-relay:local|3 weeks ago");
            lines.Add("cloudflared|running|Up 13 days|cloudflare/cloudflared:latest|5 weeks ago");
            lines.Add("photo-library|running|Up 13 days|example/photos:2.1|2 months ago");
            lines.Add("media-server|running|Up 4 days|example/media:10.9|2 months ago");
            lines.Add("dns-filter|running|Up 13 days (healthy)|example/dns:2026.11|3 months ago");
            lines.Add("##end");
            return string.Join("\n", lines) + "\n";
        }
        public static string SmartText(string cmd, DemoCase c)
        {
            if (cmd.Contains("nvme0")) return "Model Number:                       Example NVMe 1TB\nSMART overall-health self-assessment test result: PASSED\nTemperature:                        41 Celsius\nPercentage Used:                    3%\nMedia and Data Integrity Errors:    0\n";
            var bad = c == DemoCase.DriveWarning && cmd.Contains("sata2");
            return "Device Model:     " + (cmd.Contains("sata1") ? "Example NAS HDD 8TB" : "Example NAS HDD 4TB") + "\nSMART overall-health self-assessment test result: PASSED\n" +
                "ID# ATTRIBUTE_NAME          FLAG     VALUE WORST THRESH TYPE      UPDATED  WHEN_FAILED RAW_VALUE\n" +
                "  5 Reallocated_Sector_Ct   0x0033   100   100   010    Pre-fail  Always       -       " + (bad ? "24" : "0") + "\n" +
                "194 Temperature_Celsius     0x0022   036   047   000    Old_age   Always       -       " + (cmd.Contains("sata1") ? "36" : "38") + " (Min/Max 18/47)\n" +
                "197 Current_Pending_Sector  0x0012   100   100   000    Old_age   Always       -       " + (bad ? "3" : "0") + "\n" +
                "198 Offline_Uncorrectable   0x0010   100   100   000    Old_age   Offline      -       0\n";
        }
        public static string Release(string tag)
        {
            return "{\"tag_name\":\"" + tag + "\",\"body\":\"\",\"assets\":[{\"name\":\"Release-" + tag + ".zip\",\"browser_download_url\":\"https://github.com/example/" + tag + ".zip\",\"digest\":\"sha256:00\",\"size\":81234}]}";
        }
        // the made-up agent's /api/status (the shape the phone app reads, too)
        public static string AgentStatusJson(DemoCase c, bool actions, string version) { return AgentStatusJson(c, actions, version, false, 90); }
        public static string AgentStatusJson(DemoCase c, bool actions, string version, bool muted, int fullPercent)
        {
            bool v11 = Parse.Ver(version) >= Parse.Ver("1.1");
            Func<string, string, string, string, bool?, bool, bool, string, string> ct = (name, image, state, health, upd, prot, rb, status) =>
                "{\"name\":\"" + name + "\",\"image\":\"" + image + "\",\"state\":\"" + state + "\",\"health\":" + (health == null ? "null" : "\"" + health + "\"") + ",\"startedAt\":\"2026-11-18T10:04:00Z\",\"hallow\":" + (name.StartsWith("hallow") ? "true" : "false") +
                ",\"updateAvailable\":" + (upd == null ? "null" : upd.Value ? "true" : "false") + ",\"status\":\"" + status + "\",\"protected\":" + (prot ? "true" : "false") + ",\"self\":" + (name == "hallow-nas-agent" ? "true" : "false") + ",\"canRollback\":" + (rb ? "true" : "false") + "}";
            var list = new List<string> {
                ct("hallow-assist", "hallow-assist-relay:local", c == DemoCase.ServiceDown ? "exited" : "running", c == DemoCase.ServiceDown ? null : "healthy", null, false, false, c == DemoCase.ServiceDown ? "Exited (1) 2 hours ago" : "Up 13 days (healthy)"),
                ct("hallow-nas-agent", "hallow-nas-agent:local", "running", "healthy", null, true, false, "Up 2 days (healthy)"),
                ct("hallow-places", "hallow-places:local", "running", "healthy", null, false, false, "Up 13 days (healthy)"),
                ct("backup-job", "example/backup:3.2", "exited", null, false, false, false, "Exited (0) 5 hours ago"),
                ct("cloudflared", "cloudflare/cloudflared:latest", "running", null, false, true, false, "Up 13 days"),
                ct("dns-filter", "example/dns:2026.11", "running", "healthy", false, true, false, "Up 13 days (healthy)"),
                ct("media-server", "example/media:10.9", "running", c == DemoCase.DriveWarning ? "unhealthy" : null, true, false, false, c == DemoCase.DriveWarning ? "Up 4 days (unhealthy)" : "Up 4 days"),
                ct("photo-library", "example/photos:2.1", "running", null, false, false, true, "Up 13 days") };
            var alerts = new List<string> { "{\"id\":\"update:media-server\",\"level\":\"info\",\"kind\":\"update\",\"text\":\"A newer example/media:10.9 image is available for media-server.\",\"since\":\"2026-12-01T06:00:00.000Z\"}" };
            if (c == DemoCase.DriveWarning) alerts.Add("{\"id\":\"container:media-server:unhealthy\",\"level\":\"warning\",\"kind\":\"container\",\"text\":\"media-server is unhealthy (its own health check fails).\",\"since\":\"2026-12-01T12:40:00.000Z\"}");
            if (c == DemoCase.ServiceDown) alerts.Add("{\"id\":\"container:hallow-assist:exited\",\"level\":\"critical\",\"kind\":\"container\",\"text\":\"hallow-assist stopped unexpectedly (exit code 1).\",\"since\":\"2026-12-01T12:05:00.000Z\"}");
            if (v11) alerts = Demo12.OpenAlerts(c, muted);   // the agent 1.1: with keys, acknowledgements and mutes
            return "{\"agent\":\"Hallow NAS agent\",\"version\":\"" + version + "\",\"actions\":" + (actions ? "true" : "false") + (v11 ? ",\"features\":[\"history\",\"storage\",\"alerts-centre\",\"logs-since\"],\"fullPercent\":" + fullPercent : "") + ",\"host\":{\"uptime\":1123200,\"cpu\":21,\"mem\":38,\"temp\":51.5},\"volumes\":[],\"drives\":[],\"containers\":[" + string.Join(",", list) + "],\"services\":[],\"backups\":[],\"alerts\":[" + string.Join(",", alerts) + "]}";
        }
        public const string MediaLog = "[made up] media-server 10.9 starting\n[made up] scanning library: 1,204 items\n[made up] DB_PASSWORD=[hidden]\n[made up] web interface on port 8096\n[made up] transcoder ready (2 threads)\n";
        public const string LogText = "Hallow Places 1.3 starting\nError: Cannot find module '/app/lib/phone.js'\n    at Module._resolveFilename (node:internal/modules/cjs/loader:1225:15)\nNode.js v22.11.0\n";
        public static LocalPublish Phone(ServiceDef d)
        {
            if (d.Key == "places") return new LocalPublish { Version = "1.2", File = "HallowPlaces-1.2.apk", Size = 14820352 };
            return new LocalPublish { Version = "1.3", File = "HallowAssist-1.3.apk", Size = 9123456 };
        }
        public static BackupState Backup(BackupDef b, DemoCase c)
        {
            var i = Settings().Backups.FindIndex(x => x.Name == b.Name);
            var ages = new[] { 0.4, 1.2, 0.1, c == DemoCase.DriveWarning ? 12.5 : 2.3 };
            var sizes = new[] { 2516582L, 1048576L, 412316860416L, 98784247808L };
            var files = new[] { 14, 9, 48211, 1204 };
            if (i < 0) return new BackupState { Def = b, Set = false };
            return new BackupState { Def = b, Set = true, Found = true, Bytes = sizes[i], Files = files[i], Newest = Today.AddDays(-ages[i]) };
        }
        public static Controller Make(DemoCase c) { return Make(c, true, true, Agent.Version); }
        // 1.1: the made-up agent installed or not, read-only or with actions, at this version
        public static Controller Make(DemoCase c, bool agentInstalled, bool agentActions, string agentVersion)
        {
            var s = Settings(); s.AgentPublicUrl = "https://nas.example.com";
            var ctl = new Controller(new DemoRunner(c), new DemoHttp(c) { AgentInstalled = agentInstalled, AgentActions = agentActions, AgentVersion = agentVersion }, new FakeGames(), s, true);
            ctl.Now = () => Today; ctl.LocalPhone = Phone; ctl.ScanBackup = b => Backup(b, c);
            ctl.Ssh.TrustOverride = true; ctl.TokenOverride = "made-up-snap-admin-token-0123456789abcdef0123";
            ctl.PcHist = Demo13.History(c);   // 1.3: a few days of made-up checks for the drive temperature and service response graphs
            return ctl;
        }
    }
}
