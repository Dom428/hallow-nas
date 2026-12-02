// Hallow NAS - a made-up NAS for --snap: canned answers in the shapes df / docker ps / smartctl / the health endpoints print, given
// in-process. Nothing is started, nothing goes over the network, and none of it is anybody's real NAS, address, account or files.
using System;
using System.Collections.Generic;
using System.Linq;

namespace HallowNAS
{
    public enum DemoCase { Healthy, DriveWarning, ServiceDown, UpdateAvailable }

    public class DemoRunner : IRunner
    {
        public DemoCase Case; public readonly List<string> Commands = new List<string>();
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
            if (cmd.StartsWith("cat -- ")) return new ProcResult { Exit = 0, Out = "{\"platform\":\"android\",\"version\":\"" + (cmd.Contains("assist") ? "1.3" : Case == DemoCase.UpdateAvailable ? "1.1" : "1.2") + "\",\"file\":\"x.apk\"}" };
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
            if (url.Contains(":8091/") || url.Contains("places.")) return "{\"ok\":true,\"app\":\"Hallow Places\",\"version\":\"1.2\"}";
            if (url.Contains(":8090/") || url.Contains("assist.")) { if (Case == DemoCase.ServiceDown) { status = -1; return null; } return "{\"ok\":true,\"app\":\"Hallow Assist relay\",\"version\":\"1.3\"}"; }
            if (url.Contains("/releases/latest")) return url.Contains("hallow-places") ? Demo.Release(Case == DemoCase.UpdateAvailable ? "v1.3" : "v1.2") : Demo.Release("v1.15.1");
            if (url.Contains("/contents/")) return "{\"version\":\"" + (url.Contains("hallow-places") ? (Case == DemoCase.UpdateAvailable ? "1.3.0" : "1.2.0") : "1.3.0") + "\"}";
            status = 404; return null;
        }
        public string Download(string url, string file) { return "Not in --snap."; }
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
        public static Controller Make(DemoCase c)
        {
            var s = Settings();
            var ctl = new Controller(new DemoRunner(c), new DemoHttp(c), new FakeGames(), s, true);
            ctl.Now = () => Today; ctl.LocalPhone = Phone; ctl.ScanBackup = b => Backup(b, c);
            ctl.Ssh.TrustOverride = true;
            return ctl;
        }
    }
}
