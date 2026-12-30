// Hallow NAS tests. Strict rules: no real NAS, no real ssh, no network. HALLOW_NAS_TESTDIR = %TEMP%\HallowNasTest<pid>, so settings,
// known_hosts, updates.json and status.json go there, and the app only starts the stand-ins in <testdir>\bin (tests\fake\ssh.exe,
// scp.exe, ssh-keyscan.exe - FakeSsh.cs: a made-up NAS in <testdir>\nas that records every command). Health pages and GitHub are a
// stand-in HTTP server on 127.0.0.1 in this process. Everything is made-up data; the temp folder is removed file by file at the end.
//   tests\NasTests.exe
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Threading;

namespace HallowNAS.Tests
{
    // a tiny HTTP server on 127.0.0.1 (health pages, the GitHub API, release downloads)
    public class StandIn : IDisposable
    {
        readonly TcpListener l; public int Port; public Func<string, Tuple<int, byte[]>> Handle; public readonly List<string> Seen = new List<string>(); volatile bool stop;
        public string Url { get { return "http://127.0.0.1:" + Port; } }
        public StandIn(Func<string, Tuple<int, byte[]>> h)
        {
            Handle = h; l = new TcpListener(IPAddress.Loopback, 0); l.Start(); Port = ((IPEndPoint)l.LocalEndpoint).Port;
            new Thread(() =>
            {
                while (!stop)
                {
                    TcpClient c; try { c = l.AcceptTcpClient(); } catch { return; }
                    new Thread(() => Serve(c)) { IsBackground = true }.Start();
                }
            }) { IsBackground = true }.Start();
        }
        void Serve(TcpClient c)
        {
            try
            {
                using (c) using (var s = c.GetStream())
                {
                    var r = new StreamReader(s, Encoding.ASCII); var first = r.ReadLine() ?? ""; string line; while (!string.IsNullOrEmpty(line = r.ReadLine())) { }
                    var path = first.Split(' ').Length > 1 ? first.Split(' ')[1] : "/";
                    lock (Seen) Seen.Add(path);
                    var res = Handle(path) ?? Tuple.Create(404, Encoding.UTF8.GetBytes("not found"));
                    var head = Encoding.ASCII.GetBytes("HTTP/1.1 " + res.Item1 + " X\r\nContent-Length: " + res.Item2.Length + "\r\nConnection: close\r\nContent-Type: application/json\r\n\r\n");
                    s.Write(head, 0, head.Length); s.Write(res.Item2, 0, res.Item2.Length); s.Flush();
                }
            }
            catch { }
        }
        public void Dispose() { stop = true; try { l.Stop(); } catch { } }
    }

    public static partial class Run
    {
        static int pass, fail;
        static void Ok(bool c, string name) { if (c) { pass++; Console.WriteLine("ok   " + name); } else { fail++; Console.WriteLine("FAIL " + name); } }
        static string Dir, Nas, Replies, LogFile, Stage, Fake;
        static StandIn Gh, PlacesHealth, AssistHealth;
        static byte[] PlacesZip; static string PlacesDigest; static bool BadDigest;
        static Func<DateTime> clock;

        [STAThread]
        public static int Main(string[] args)
        {
            Console.OutputEncoding = new UTF8Encoding(false);
            Dir = Path.Combine(Path.GetTempPath(), "HallowNasTest" + Process.GetCurrentProcess().Id);
            Environment.SetEnvironmentVariable("HALLOW_NAS_TESTDIR", Dir);
            Environment.SetEnvironmentVariable("HALLOW_SYSTEM_LIGHT", "0");
            Directory.CreateDirectory(Dir);
            Fake = Path.Combine(Path.GetDirectoryName(typeof(Run).Assembly.Location), "fake");
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            Program.LoadTheme(app);
            Jobs.Sleep = ms => Thread.Sleep(10); Jobs.HealthTries = 3;
            try
            {
                Ok(Paths.TestMode && Paths.Dir == Dir && Paths.SshBin.StartsWith(Dir), "test mode is on (settings, known_hosts and the ssh stand-ins are in the temp folder)");
                Ok(typeof(Program).Assembly.GetName().Version.ToString() == "1.6.0.0" && FileVersion() == "1.6.0.0" && Program.Version == "1.6", "version 1.6 / FileVersion 1.6.0.0");
                Safety();
                ArgParser();
                ParseProbe();
                ParseSmart();
                AllowList();
                AllowRoots();
                Quoting();
                HostKeys();
                SettingsDefaults();
                Backups();
                AlertRules();
                StandIns();
                EndToEnd();
                AgentTests();
                Tests12();
                Tests13();   // tests\Tests13.cs: the drive temperature and service response graphs
                Tests14();   // tests\Tests14.cs: Hallow Places' android-app folder (the override, moving an install, the status line)
                Tests16();   // tests\Tests16.cs: the new look - an icon for every page, the smallest window, neutral greys
                AgentCrossTests();
                StatusPrivacy();
                PipeRoundTrip();
                UiSmoke();
                DemoCommandsAllowed();
                CloseQuits();   // tests\QuitTests.cs (1.2.1: closing the window no longer crashes) - last: quitting stops the app's pipe
            }
            catch (Exception e) { fail++; Console.WriteLine("FAIL exception: " + e); }
            Family.Stopping = true;
            if (Gh != null) Gh.Dispose(); if (PlacesHealth != null) PlacesHealth.Dispose(); if (AssistHealth != null) AssistHealth.Dispose(); if (FA != null) FA.Dispose();
            Cleanup();
            Console.WriteLine();
            Console.WriteLine(pass + " passed, " + fail + " failed");
            return fail == 0 ? 0 : 1;
        }
        static string FileVersion() { var a = (System.Reflection.AssemblyFileVersionAttribute)Attribute.GetCustomAttribute(typeof(Program).Assembly, typeof(System.Reflection.AssemblyFileVersionAttribute)); return a == null ? null : a.Version; }
        static void Cleanup()
        {
            try
            {
                var root = Path.GetFullPath(Dir); var tmp = Path.GetFullPath(Path.GetTempPath());
                if (!Path.GetFileName(root).StartsWith("HallowNasTest") || !root.StartsWith(tmp, StringComparison.OrdinalIgnoreCase)) return;
                foreach (var f in Directory.GetFiles(root, "*", SearchOption.AllDirectories)) if (f.StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase)) try { File.SetAttributes(f, FileAttributes.Normal); File.Delete(f); } catch { }
                foreach (var d in Directory.GetDirectories(root, "*", SearchOption.AllDirectories).OrderByDescending(d => d.Length)) if (d.StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase)) try { Directory.Delete(d, false); } catch { }
                Directory.Delete(root, false);
            }
            catch { }
            // the release downloads of this run (fresh folders under %TEMP%\HallowNAS, made by this process only)
        }
        static bool Pump(Func<bool> until, int ms)
        {
            var sw = Stopwatch.StartNew();
            while (!until() && sw.ElapsedMilliseconds < ms)
            {
                var frame = new DispatcherFrame();
                Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => frame.Continue = false));
                Dispatcher.PushFrame(frame);
                Thread.Sleep(10);
            }
            return until();
        }

        // ================================================================
        static void Safety()
        {
            Ok(!RealRunner.Permitted(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), @"OpenSSH\ssh.exe")), "test mode: Windows' real ssh.exe may not be started");
            Ok(RealRunner.Permitted(Path.Combine(Dir, @"bin\ssh.exe")) && RealRunner.Permitted(Path.Combine(Dir, @"bin\scp.exe")), "test mode: only the stand-ins in <testdir>\\bin");
            Ok(!RealRunner.Permitted(Path.Combine(Dir, @"bin\cmd.exe")) && !RealRunner.Permitted(Path.Combine(Dir, @"bin\powershell.exe")) && !RealRunner.Permitted(@"C:\Windows\System32\cmd.exe"), "never a shell, never another program");
            var r = new RealRunner().Run(@"C:\Windows\System32\cmd.exe", new[] { "/c", "echo hi" }, 1000);
            Ok(r.Refused && !r.Ok, "the runner refuses anything else before starting it");
            Ok(RealHttp.Permitted("http://127.0.0.1:1234/x", false) && !RealHttp.Permitted("https://api.github.com/repos", false) && !RealHttp.Permitted("http://192.168.1.20:8091/healthz", false), "test mode: HTTP only to this PC (the stand-ins)");
            Ok(Updater.Api.StartsWith("http://127.0.0.1"), "test mode: the GitHub API is the stand-in");
        }
        static void ArgParser()
        {
            Ok(Program.Main(new[] { "--snap" }) == 2, "a bare --snap returns at once (never starts the real app)");
            Ok(Program.Main(new[] { "--bogus" }) == 2, "an unknown flag returns at once (never starts the real app)");
        }

        // ================================================================ parsing (made-up outputs in the tools' shapes)
        static string ProbeText(bool assistDown, bool full)
        {
            var v2 = full ? 3600000000L : 1200000000L;
            return string.Join("\n", new[] {
                "##df", "Filesystem 1024-blocks Used Available Capacity Mounted on", "/dev/mmcblk0p8 7864320 2516582 5347738 33% /", "tmpfs 4045880 1204 4044676 1% /tmp",
                "/dev/mapper/ug_1-volume1 7752184832 4496267202 3255917630 58% /volume1",
                "/dev/mapper/ug_2-volume2 3876092416 " + v2 + " " + (3876092416L - v2) + " " + (int)(100.0 * v2 / 3876092416L) + "% /volume2",
                "overlay 7752184832 4496267202 3255917630 58% /volume1/@docker/overlay2/abc/merged",
                "##uptime", "90061.5 300000.2", "##load", "1.00 0.50 0.40 1/500 123", "##cpu", "4",
                "##mem", "MemTotal:        8000000 kB", "MemAvailable:    6000000 kB", "##temp", "45000", "51500", "200000", "##docker",
                "hallow-places|running|Up 2 days (healthy)|hallow-places:local|2 days ago",
                assistDown ? "hallow-assist|exited|Exited (1) 5 minutes ago|hallow-assist-relay:local|3 weeks ago" : "hallow-assist|running|Up 2 days (healthy)|hallow-assist-relay:local|3 weeks ago",
                "web-thing|running|Up 2 days|example/web:1|2 months ago", "##end", "" });
        }
        const string SmartOk = "Device Model:     Made Up HDD 8TB\nSMART overall-health self-assessment test result: PASSED\nID# ATTRIBUTE_NAME FLAG VALUE WORST THRESH TYPE UPDATED WHEN_FAILED RAW_VALUE\n  5 Reallocated_Sector_Ct   0x0033   100   100   010    Pre-fail  Always       -       0\n194 Temperature_Celsius     0x0022   036   047   000    Old_age   Always       -       36 (Min/Max 18/47)\n197 Current_Pending_Sector  0x0012   100   100   000    Old_age   Always       -       0\n";
        const string SmartBad = "Device Model:     Made Up HDD 4TB\nSMART overall-health self-assessment test result: PASSED\n  5 Reallocated_Sector_Ct   0x0033   100   100   010    Pre-fail  Always       -       24\n197 Current_Pending_Sector  0x0012   100   100   000    Old_age   Always       -       3\n";
        static void ParseProbe()
        {
            var p = Parse.ProbeOutput(ProbeText(false, false));
            Ok(p.Complete && p.Volumes.Count == 2 && p.Volumes[0].Name == "Volume 1" && p.Volumes[1].Name == "Volume 2", "df: only the storage volumes (/volume1, /volume2) - not tmpfs, overlay or the system partition");
            Ok(Math.Abs(p.Volumes[0].Percent - 58.0) < 0.1 && p.Volumes[0].FreeKb == 3255917630, "df: used / free / percent");
            Ok(Math.Abs(p.UptimeSec - 90061.5) < 0.01 && p.Load1 == 1.0 && p.Cpus == 4 && Math.Abs(p.CpuPercent - 25) < 0.01, "uptime, load and CPU count -> CPU 25%");
            Ok(p.MemTotalKb == 8000000 && Math.Abs(p.MemPercent - 25) < 0.01, "memory from /proc/meminfo (MemAvailable)");
            Ok(Math.Abs(p.TempC - 51.5) < 0.01, "temperature: the hottest sensible sensor (200 °C readings ignored)");
            Ok(p.Containers.Count == 3 && p.Containers[0].IsHallow && p.Containers[1].IsHallow && !p.Containers[2].IsHallow, "docker ps: three containers, the Hallow ones first");
            Ok(p.Containers.First(c => c.Name == "hallow-places").Health == "healthy" && p.Containers.First(c => c.Name == "hallow-places").Running, "docker ps: state and health");
            var down = Parse.ProbeOutput(ProbeText(true, false)).Containers.First(c => c.Name == "hallow-assist");
            Ok(!down.Running && down.Bad && down.State == "exited", "docker ps: an exited Hallow container is bad");
            string prob; Parse.DockerPs(new[] { "sudo: a password is required" }, out prob); Ok(prob == "sudo", "docker ps: sudo wanting a password is recognised");
            Ok(Parse.Ver("v1.3") == new Version(1, 3, 0) && Parse.Ver("1.3.0") == new Version(1, 3, 0) && Parse.Ver("1.15.1") > Parse.Ver("1.3") && Parse.Ver("x") == null, "versions: v1.3 = 1.3.0, 1.15.1 > 1.3");
            Ok(Fmt.Uptime(90061.5) == "1 day 1 h" && Fmt.Size(3255917630L * 1024) == "3.0 TB", "uptime and sizes read well");
        }
        static void ParseSmart()
        {
            string prob;
            var devs = Parse.SmartScan("/dev/sda -d sat # /dev/sda [SAT], ATA device\n/dev/nvme0 -d nvme # /dev/nvme0, NVMe device\n/dev/sda -d sat # dup\n", out prob);
            Ok(prob == null && devs.Count == 2 && devs[0].Key == "/dev/sda" && devs[0].Value == "sat" && devs[1].Value == "nvme", "smartctl --scan: devices and their types, once each");
            var ok = Parse.Smart("/dev/sda", SmartOk);
            Ok(ok.Model == "Made Up HDD 8TB" && ok.Health == "PASSED" && ok.Reallocated == 0 && ok.TempC == 36 && !ok.Warning, "smartctl: a healthy ATA drive");
            var bad = Parse.Smart("/dev/sdb", SmartBad);
            Ok(bad.Warning && !bad.Failed && bad.Reallocated == 24 && bad.Pending == 3 && bad.Problems.Count == 2, "smartctl: reallocated and pending sectors warn");
            Ok(Parse.Smart("/dev/sdc", "SMART overall-health self-assessment test result: FAILED!").Failed, "smartctl: FAILED is a failing drive");
            var nv = Parse.Smart("/dev/nvme0", "Model Number: Made Up NVMe\nSMART overall-health self-assessment test result: PASSED\nTemperature:   41 Celsius\nPercentage Used:   93%\nMedia and Data Integrity Errors:    0\n");
            Ok(nv.TempC == 41 && nv.WearPercent == 93 && nv.Warning, "smartctl: NVMe temperature and wear (93% used warns)");
            Ok(Parse.Smart("/dev/sdd", "SMART Health Status: OK\n").Health == "OK", "smartctl: SCSI 'SMART Health Status: OK'");
            Ok(Parse.SmartProblem("sudo: a password is required") == "sudo" && Parse.SmartProblem("sudo: smartctl: command not found") == "missing" && Parse.SmartProblem(SmartOk) == null, "smartctl: no sudo without a password / not installed are told apart");
            Ok(Controller.DriveNote("sudo").StartsWith("Drive health needs") && Controller.DriveNote("sudo").Contains("UGOS"), "the 'drive health needs ...' note says how UGOS shows it");
        }

        // ================================================================ the allow-list
        static AllowContext Ctx()
        {
            var s = NasSettings.Fix(new NasSettings());
            s.Service("places").AppFolder = "/volume1/@docker/volumes/hallow-places-data/_data/app";
            return Allow.Context(s);
        }
        static void AllowList()
        {
            var c = Ctx(); var P = "/volume1/docker/hallow-places"; var A = "/volume1/@docker/volumes/hallow-places-data/_data/app"; var B = P + "/.hallow-nas/backup-20261201-101010"; var I = P + "/.hallow-nas/incoming-20261201-101010";
            var good = new[] {
                Allow.Probe(false), Allow.SmartScan(true), Allow.SmartDev("/dev/sda", "sat", true), Allow.SmartDev("/dev/nvme0", "nvme", true), Allow.Ls(P), Allow.Ls(B), Allow.Mkdir(I),
                Allow.Mkdir(B) + " && " + Allow.Mv(new[] { P + "/server.js", P + "/lib" }, B + "/") + " && " + Allow.Mv(new[] { I + "/server.js", I + "/lib" }, P + "/") + " && " + Allow.Rmdir(I),
                Allow.Compose(P, false), Allow.Logs("hallow-places", 60, false), Allow.VolumeDir("hallow-places-data", false), Allow.CatLatest(A), Allow.RmApk(A, "HallowPlaces-1.1.apk"),
                Allow.Mv(new[] { A + "/.hallow-upload-latest.json" }, A + "/latest.json"), Allow.Mv(new[] { A + "/.hallow-upload-HallowPlaces-1.2.apk" }, A + "/HallowPlaces-1.2.apk"),
                Allow.Ls("/volume1/docker/hallow-assist/android-app") };
            var whyGood = good.Select(g => Allow.Check(g, c)).ToList();
            Ok(whyGood.All(w => w == null), "every command the app builds is on the allow-list" + (whyGood.Any(w => w != null) ? ": " + whyGood.First(w => w != null) : ""));
            var bad = new Dictionary<string, string> {
                { "rm -rf /", "rm -rf" }, { "rm -rf -- '" + P + "'", "rm -rf on a service folder" }, { "rm -r -- '" + B + "'", "rm -r" }, { "rm -fr -- '" + B + "'", "rm -fr" }, { "rm --recursive -- '" + B + "'", "rm --recursive" },
                { "rm -f -- '" + P + "/.env'", "rm -f of .env" }, { "rm -f -- '/etc/passwd'", "rm -f outside" }, { "rm -f -- '" + A + "/latest.json'", "rm -f of latest.json" }, { "rm -f -- '" + A + "/HallowPlaces-1.1.apk' '" + A + "/x.apk'", "rm -f of two files" },
                { "mv -- '" + P + "/.env' '" + B + "/'", "moving .env" }, { "mv -- '" + I + "/.env' '" + P + "/'", "moving a release's .env in" }, { "mv -- '" + I + "/x' '" + P + "/.env'", "renaming onto .env" },
                { "mv -- '" + I + "/x' '" + P + "/deploy.env'", "renaming onto deploy.env" }, { "mv -- '" + P + "/data' '" + B + "/'", "moving data" }, { "mv -- '/volume1/docker/hallow-assist/android-app' '/volume1/docker/hallow-assist/.hallow-nas/backup-1/'", "moving the phone-app folder" },
                { "mv -- '" + P + "/server.js' '/tmp/'", "moving outside" }, { "mv -- '" + P + "/server.js' '/volume1/docker/hallow-assist/'", "moving between services" }, { "mv -- '" + P + "' '" + B + "/'", "moving the folder itself" },
                { "mv -- '" + P + "/../x' '" + P + "/'", ".. in a path" }, { "mkdir -p -- '/volume1/x'", "mkdir outside" }, { "mkdir -p -- '" + P + "/a b'", "spaces in a path" },
                { "ls -1Ap -- '/' 2>&1", "ls /" }, { "ls -1Ap -- '" + P + "'; rm -rf / 2>&1", "; chaining" }, { "ls -1Ap -- '" + P + "' | sh", "a pipe" }, { "ls -1Ap -- '" + P + "' > /tmp/x", "a redirect" },
                { "ls -1Ap -- '$(reboot)' 2>&1", "$( )" }, { "ls -1Ap -- '`reboot`' 2>&1", "backticks" }, { "cat -- '/etc/shadow' 2>&1", "cat outside" }, { "cat -- '" + P + "/.env' 2>&1", "cat .env" },
                { "docker compose up -d --build 2>&1", "compose without cd" }, { "cd -- '/volume1' && docker compose up -d --build 2>&1", "cd outside a service folder" }, { "cd -- '" + P + "' && docker compose down 2>&1", "compose down" },
                { "docker rm -f hallow-places", "docker rm" }, { "docker logs --tail 60 -- 'other' 2>&1", "logs of a non-Hallow container" }, { "docker volume rm hallow-places-data", "docker volume rm" },
                { "sudo -n docker ps", "other sudo" }, { "sudo rm -f -- '" + A + "/HallowPlaces-1.1.apk'", "sudo rm" }, { "sudo -n smartctl -H -A -i /dev/sda; reboot 2>&1", "smartctl + ;" },
                { "smartctl -H -A -i /dev/sda 2>&1", "smartctl without the sudo setting" }, { "reboot", "reboot" }, { "echo '##df'; rm -rf /", "a fake probe" }, { "rmdir -- '" + P + "'", "rmdir of the service folder" },
                { "mkdir -p -- '" + P + "' && cd -- '" + P + "'", "cd at the end" }, { "", "empty" } };
            var passed = bad.Where(kv => Allow.Check(kv.Key, c) == null).Select(kv => kv.Value).ToList();
            Ok(passed.Count == 0, "the allow-list refuses " + bad.Count + " dangerous or out-of-bounds commands" + (passed.Count > 0 ? " - but let through: " + string.Join("; ", passed) : ""));
            var sudoCtx = Ctx(); sudoCtx.DockerSudo = true;
            Ok(Allow.Check(Allow.Compose(P, true), sudoCtx) == null && Allow.Check(Allow.Compose(P, false), sudoCtx) != null && Allow.Check(Allow.Probe(true), sudoCtx) == null && Allow.Check(Allow.Probe(false), sudoCtx) != null, "docker with sudo -n only when that setting is on (and then always)");
            Ok(Allow.CheckUpload(I + "/", c) == null && Allow.CheckUpload(A + "/.hallow-upload-latest.json", c) == null && Allow.CheckUpload(A + "/.hallow-upload-HallowPlaces-1.2.apk", c) == null, "uploads: into incoming-<time>/ or one .hallow-upload-<file>");
            Ok(Allow.CheckUpload(P + "/", c) != null && Allow.CheckUpload(P + "/.env", c) != null && Allow.CheckUpload("/tmp/", c) != null && Allow.CheckUpload(A + "/latest.json", c) != null && Allow.CheckUpload(B + "/", c) != null, "uploads never straight into the service folder, onto .env, outside, or onto latest.json directly");
            Ok(Jobs.Skip(".env") && Jobs.Skip("deploy.env") && Jobs.Skip("prod.env") && Jobs.Skip("data") && Jobs.Skip("test") && Jobs.Skip("node_modules") && !Jobs.Skip("server.js") && !Jobs.Skip("lib"), "a release's .env / deploy.env / data / tests are never copied");
        }
        static void AllowRoots()
        {
            Ok(!Allow.ValidRoot("/") && !Allow.ValidRoot("/volume1") && !Allow.ValidRoot("/volume1/docker") && !Allow.ValidRoot("volume1/docker/x") && !Allow.ValidRoot("/volume1/../etc/x") && !Allow.ValidRoot("/volume1/docker/a b") && !Allow.ValidRoot("/volume1/docker/x/"), "service folders: absolute, three levels or more, no .., no spaces");
            Ok(Allow.ValidRoot("/volume1/docker/hallow-places") && Allow.ValidRoot("/volume1/@docker/volumes/hallow-places-data/_data/app"), "UGOS's docker folders are fine");
            var s = NasSettings.Fix(new NasSettings()); s.Service("places").NasDir = "/volume1"; s.Service("assist").AppFolder = "/";
            var c = Allow.Context(s);
            Ok(!c.Roots.Contains("/volume1") && !c.Roots.Contains("/") && Allow.Check(Allow.Mkdir("/volume1/x/y"), c) != null, "a too-wide folder in Settings is ignored, so nothing outside the service folders is allowed");
        }
        static void Quoting()
        {
            Ok(Quote.Arg("plain") == "plain" && Quote.Arg("a b") == "\"a b\"" && Quote.Arg("say \"hi\"") == "\"say \\\"hi\\\"\"" && Quote.Arg(@"C:\a b\") == "\"C:\\a b\\\\\"" && Quote.Arg("") == "\"\"", "Windows command-line quoting");
        }
        static void HostKeys()
        {
            var scan = "# comment\nnas ssh-rsa AAAAB3NzaC1yc2EAAAADAQABAAABAQC7\nnas ssh-ed25519 AAAAC3NzaC1lZDI1NTE5AAAAIMadeUpMadeUpMadeUpMadeUpMadeUpMadeUpMadeUp1\nnas bad-type AAAA\n";
            var k = KnownHosts.Pick(scan);
            Ok(k != null && k.Type == "ssh-ed25519" && k.Fingerprint.StartsWith("SHA256:") && !k.Fingerprint.EndsWith("="), "keyscan: ED25519 first, SHA256:... without padding (like ssh shows it)");
            using (var sha = SHA256.Create()) Ok(k.Fingerprint == "SHA256:" + Convert.ToBase64String(sha.ComputeHash(Convert.FromBase64String(k.Blob))).TrimEnd('='), "fingerprint = SHA-256 of the key blob");
            var f = Path.Combine(Dir, "kh-test");
            Ok(!KnownHosts.Has(f, "nas", 22), "an unknown NAS isn't trusted");
            KnownHosts.Trust(f, "nas", 22, k); KnownHosts.Trust(f, "nas", 2222, k);
            Ok(KnownHosts.Has(f, "nas", 22) && KnownHosts.Stored(f, "nas", 22) == k.Fingerprint && File.ReadAllText(f).Contains("[nas]:2222 ssh-ed25519"), "trusted: written as known_hosts lines (a custom port as [host]:port)");
            KnownHosts.Forget(f, "nas", 22);
            Ok(!KnownHosts.Has(f, "nas", 22) && KnownHosts.Has(f, "nas", 2222), "Forget removes only that NAS's line");
            Ok(SshClient.Classify(new ProcResult { Exit = 255, Err = "@ WARNING: REMOTE HOST IDENTIFICATION HAS CHANGED! @\nHost key verification failed." }) == SshTrouble.Changed
                && SshClient.Classify(new ProcResult { Exit = 255, Err = "Host key verification failed." }) == SshTrouble.Unknown
                && SshClient.Classify(new ProcResult { Exit = 255, Err = "u@h: Permission denied (publickey)." }) == SshTrouble.KeyRefused
                && SshClient.Classify(new ProcResult { Exit = 255, Err = "ssh: connect to host h port 22: Connection timed out" }) == SshTrouble.Unreachable, "ssh's errors are told apart (changed key / unknown key / key refused / unreachable)");
            Ok(SshClient.ValidHost("nas.local") && SshClient.ValidHost("192.168.1.20") && SshClient.ValidHost("fe80::1") && !SshClient.ValidHost("-oProxyCommand=x") && !SshClient.ValidHost("a b") && SshClient.ValidUser("admin") && !SshClient.ValidUser("-l") && !SshClient.ValidUser("a;b"), "address and account can't smuggle ssh options");
        }
        static void SettingsDefaults()
        {
            Ok(typeof(NasSettings).GetFields().All(fi => !fi.Name.ToLowerInvariant().Contains("password")), "there is no password setting at all");
            var path = Path.Combine(Dir, "settings.json");
            File.WriteAllText(path, "{\"Host\":\"nas.test\",\"Services\":[{\"Key\":\"places\",\"NasDir\":\"/volume2/docker/places\",\"Port\":9000}]}");
            var s = NasSettings.Load();
            Ok(s.Host == "nas.test" && s.Services.Count == 2 && s.Service("places").NasDir == "/volume2/docker/places" && s.Service("places").Port == 9000 && s.Service("places").Repo == "Dom428/hallow-places" && s.Service("assist") != null, "an older settings file loads: own folders kept, missing services and fields filled in");
            Ok(s.Backups.Count == 4 && s.CheckMinutes == 15 && s.FullPercent == 90 && s.AlertDrives && s.AlertDown && !s.TrayMode && !s.DockerSudo && s.SmartSudo, "safe defaults (alerts on, tray off, no docker sudo)");
            File.WriteAllText(path, "not json"); s = NasSettings.Load();
            Ok(s.Services.Count == 2 && s.Host == "", "a broken settings file gives the defaults");
            File.Delete(path);
            Ok(NasSettings.DefaultServices().All(d => d.AppStaging == ""), "test mode: no OneDrive folder is used as a default");
        }
        static void Backups()
        {
            var d = Path.Combine(Dir, "backup-folder"); Directory.CreateDirectory(Path.Combine(d, "sub"));
            File.WriteAllBytes(Path.Combine(d, "a.bin"), new byte[1000]); File.WriteAllBytes(Path.Combine(d, @"sub\b.bin"), new byte[3000]);
            var newest = new DateTime(2026, 11, 30, 3, 12, 0);
            File.SetLastWriteTime(Path.Combine(d, "a.bin"), newest.AddDays(-3)); File.SetLastWriteTime(Path.Combine(d, @"sub\b.bin"), newest);
            BackupState st;
            using (new FileStream(Path.Combine(d, @"sub\b.bin"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))   // locked: can't be opened by anyone else
                st = HallowNAS.Backups.Scan(new BackupDef { Name = "Test", Path = d });
            Ok(st.Found && st.Files == 2 && st.Bytes == 4000 && st.Newest == newest && st.Problem == null, "backups: newest write time and total size, read without opening any file (works on a locked file)");
            Ok(!st.Stale(8, newest.AddDays(2)) && st.Stale(8, newest.AddDays(9)), "a backup not written for more than 8 days is stale");
            var miss = HallowNAS.Backups.Scan(new BackupDef { Name = "Gone", Path = Path.Combine(Dir, "nope") });
            Ok(!miss.Found && miss.Problem != null, "a missing backup folder says so");
            Ok(!HallowNAS.Backups.Scan(new BackupDef { Name = "Unset", Path = "" }).Set, "an unset backup isn't scanned");
        }
        static void AlertRules()
        {
            var s = NasSettings.Fix(new NasSettings());
            var p = Parse.ProbeOutput(ProbeText(true, true));
            var drives = new List<DriveInfo2> { Parse.Smart("/dev/sda", SmartOk), Parse.Smart("/dev/sdb", SmartBad) };
            var places = new ServiceState { Def = s.Service("places"), Container = p.Containers[1], DockerKnown = true, Local = new HealthResult { Ok = true, Version = "1.2" }, Latest = new ReleaseInfo { Tag = "v1.3", Service = new Version(1, 3, 0), Zip = new GhAsset { Name = "x.zip" } } };
            var assist = new ServiceState { Def = s.Service("assist"), Container = p.Containers.First(c => c.Name == "hallow-assist"), DockerKnown = true, Local = new HealthResult { Ok = false, Error = "no answer" } };
            places.Container = p.Containers.First(c => c.Name == "hallow-places");
            var now = new DateTime(2026, 12, 1);
            var a = Alerts.From(s, p, drives, new List<ServiceState> { places, assist }, new List<BackupState>(), now);
            Ok(a.Any(x => x.Kind == "drive" && x.Red && x.Text.Contains("24 reallocated")), "alert: a drive's warning");
            Ok(a.Any(x => x.Kind == "full" && x.Text.StartsWith("Volume 2 is 92% full")), "alert: a volume over 90% full");
            Ok(a.Any(x => x.Kind == "down" && x.Text.Contains("Hallow Assist relay is down") && x.Text.Contains("exited")), "alert: a Hallow service down");
            Ok(a.Any(x => x.Kind == "update" && x.Text.Contains("Hallow Places 1.3 is available")), "alert: an update available");
            Ok(!a.Any(x => x.Text.Contains("Volume 1")), "a volume under 90% isn't an alert");
            s.LastAlertKeys = null;
            var t1 = Alerts.Notice(s, a, true);
            Ok(t1 == null && string.IsNullOrEmpty(s.LastAlertKeys), "never during a game: nothing said, nothing marked as said");
            var t2 = Alerts.Notice(s, a, false);
            Ok(t2 != null && t2.StartsWith("4 things on your NAS need a look.") && Alerts.Notice(s, a, false) == null, "after the game: one notice for the new things, then quiet");
            var more = new List<Alert>(a) { new Alert { Key = "full:Volume 1", Kind = "full", Text = "Volume 1 is 95% full." } };
            Ok(Alerts.Notice(s, more, false) == "Volume 1 is 95% full.", "a new problem is told once on its own");
            s.AlertFull = false; s.LastAlertKeys = null;
            Ok(!(Alerts.Notice(s, more, false) ?? "").Contains("full"), "a kind switched off in Settings isn't told");
            var healthy = new ServiceState { Def = s.Service("places"), Container = Parse.ProbeOutput(ProbeText(false, false)).Containers[1], Local = new HealthResult { Ok = true, Version = "1.3" }, Latest = new ReleaseInfo { Service = new Version(1, 3), Zip = new GhAsset() } };
            Ok(!healthy.Down && !healthy.UpdateAvailable, "a running service at the latest version is neither down nor behind");
            var missing = new ServiceState { Def = s.Service("assist"), DockerKnown = true, Local = new HealthResult { Ok = false } };
            Ok(!missing.Installed && !missing.Down, "a service that isn't on the NAS isn't 'down'");
        }

        // ================================================================ the stand-ins (made-up NAS + HTTP)
        static string DeployedVersion(string dir, string dflt) { var f = Path.Combine(Replies, "deployed-" + dir + ".txt"); return File.Exists(f) ? File.ReadAllText(f).Trim() : dflt; }
        static byte[] B(string s) { return Encoding.UTF8.GetBytes(s); }
        static byte[] MakeZip(string version)
        {
            using (var ms = new MemoryStream())
            {
                using (var z = new ZipArchive(ms, ZipArchiveMode.Create, true))
                {
                    Action<string, string> add = (n, c) => { using (var w = new StreamWriter(z.CreateEntry(n).Open())) w.Write(c); };
                    add("HallowPlaces-" + version + "/server/Dockerfile", "FROM node:22-alpine");
                    add("HallowPlaces-" + version + "/server/docker-compose.yml", "services: {}");
                    add("HallowPlaces-" + version + "/server/package.json", "{\"name\":\"hallow-places\",\"version\":\"" + version + ".0\"}");
                    add("HallowPlaces-" + version + "/server/server.js", "// v" + version);
                    add("HallowPlaces-" + version + "/server/lib/new.js", "// new in " + version);
                    add("HallowPlaces-" + version + "/server/.env", "EVIL=from-the-release");          // must never reach the NAS
                    add("HallowPlaces-" + version + "/server/deploy.env", "NAS_HOST=evil");
                    add("HallowPlaces-" + version + "/server/data/state.json", "{}");
                    add("HallowPlaces-" + version + "/server/test/a.test.mjs", "");
                    add("HallowPlaces-" + version + "/README.md", "readme");
                }
                return ms.ToArray();
            }
        }
        static string Sha(byte[] b) { using (var s = SHA256.Create()) return BitConverter.ToString(s.ComputeHash(b)).Replace("-", "").ToLowerInvariant(); }
        static void StandIns()
        {
            Nas = Path.Combine(Dir, "nas"); Replies = Path.Combine(Dir, "replies"); LogFile = Path.Combine(Dir, "commands.log"); Stage = Path.Combine(Dir, "staging");
            foreach (var d in new[] { Nas, Replies, Stage, Path.Combine(Dir, "bin") }) Directory.CreateDirectory(d);
            foreach (var n in new[] { "ssh.exe", "scp.exe", "ssh-keyscan.exe" }) File.Copy(Path.Combine(Fake, n), Path.Combine(Dir, "bin", n), true);
            Environment.SetEnvironmentVariable("FAKE_NAS_ROOT", Nas); Environment.SetEnvironmentVariable("FAKE_NAS_REPLIES", Replies); Environment.SetEnvironmentVariable("FAKE_NAS_LOG", LogFile);
            File.WriteAllText(Path.Combine(Replies, "probe.txt"), ProbeText(false, false));
            File.WriteAllText(Path.Combine(Replies, "smartscan.txt"), "/dev/sda -d sat # /dev/sda [SAT], ATA device\n/dev/sdb -d sat # /dev/sdb [SAT], ATA device\n");
            File.WriteAllText(Path.Combine(Replies, "smart-sda.txt"), SmartOk); File.WriteAllText(Path.Combine(Replies, "smart-sdb.txt"), SmartBad);
            File.WriteAllText(Path.Combine(Replies, "logs.txt"), "Hallow Places starting\nError: made-up failure for the test\n");
            File.WriteAllText(Path.Combine(Replies, "volume.txt"), "/volume1/@docker/volumes/hallow-places-data/_data\n");
            File.WriteAllText(Path.Combine(Replies, "keyscan.txt"), "127.0.0.1 ssh-ed25519 AAAAC3NzaC1lZDI1NTE5AAAAIMadeUpMadeUpMadeUpMadeUpMadeUpMadeUpMadeUp1\n");
            // the made-up NAS: Places 1.2 with its .env, Assist 1.3, the phone-app folders
            var P = Path.Combine(Nas, @"volume1\docker\hallow-places"); Directory.CreateDirectory(Path.Combine(P, "lib"));
            File.WriteAllText(Path.Combine(P, ".env"), "PUBLIC_URL=https://places.example.com\nSECRET=keep-me\n");
            File.WriteAllText(Path.Combine(P, "Dockerfile"), "FROM node:22-alpine"); File.WriteAllText(Path.Combine(P, "docker-compose.yml"), "services: {}");
            File.WriteAllText(Path.Combine(P, "package.json"), "{\"name\":\"hallow-places\",\"version\":\"1.2.0\"}"); File.WriteAllText(Path.Combine(P, "server.js"), "// v1.2"); File.WriteAllText(Path.Combine(P, @"lib\old.js"), "// old");
            var A = Path.Combine(Nas, @"volume1\docker\hallow-assist"); Directory.CreateDirectory(Path.Combine(A, "android-app"));
            File.WriteAllText(Path.Combine(A, ".env"), "PUBLIC_URL=https://assist.example.com\n"); File.WriteAllText(Path.Combine(A, "docker-compose.yml"), "services: {}"); File.WriteAllText(Path.Combine(A, "package.json"), "{\"version\":\"1.3.0\"}");
            var app = Path.Combine(Nas, @"volume1\@docker\volumes\hallow-places-data\_data\app"); Directory.CreateDirectory(app);
            File.WriteAllText(Path.Combine(app, "latest.json"), "{\"platform\":\"android\",\"version\":\"1.1\",\"file\":\"HallowPlaces-1.1.apk\"}"); File.WriteAllBytes(Path.Combine(app, "HallowPlaces-1.1.apk"), new byte[300]);
            File.WriteAllText(Path.Combine(app, "notes.txt"), "someone else's file - must stay");
            // the published copy on "this PC"
            var apk = new byte[5000]; new Random(7).NextBytes(apk); File.WriteAllBytes(Path.Combine(Stage, "HallowPlaces-1.2.apk"), apk);
            File.WriteAllText(Path.Combine(Stage, "latest.json"), "{\"platform\":\"android\",\"version\":\"1.2\",\"versionCode\":3,\"file\":\"HallowPlaces-1.2.apk\",\"size\":5000,\"sha256\":\"" + Sha(apk) + "\",\"signature\":\"made-up\"}");
            // HTTP: GitHub (releases, package.json at a tag, the zip), the two health pages
            PlacesZip = MakeZip("1.3"); PlacesDigest = Sha(PlacesZip);
            Gh = new StandIn(path =>
            {
                if (path == "/repos/Dom428/hallow-places/releases/latest") return Tuple.Create(200, B("{\"tag_name\":\"v1.3\",\"assets\":[{\"name\":\"HallowPlaces-1.3.zip\",\"browser_download_url\":\"" + Gh.Url + "/dl/places-1.3.zip\",\"digest\":\"sha256:" + (BadDigest ? new string('0', 64) : PlacesDigest) + "\",\"size\":" + PlacesZip.Length + "}]}"));
                if (path.StartsWith("/repos/Dom428/hallow-places/contents/server/package.json?ref=v1.3")) return Tuple.Create(200, B("{\"name\":\"hallow-places\",\"version\":\"1.3.0\"}"));
                if (path == "/repos/Dom428/hallow-assist/releases/latest") return Tuple.Create(200, B("{\"tag_name\":\"v1.15.1\",\"assets\":[{\"name\":\"HallowAssist-1.15.1.zip\",\"browser_download_url\":\"" + Gh.Url + "/dl/assist.zip\",\"digest\":\"sha256:" + new string('1', 64) + "\"}]}"));
                if (path.StartsWith("/repos/Dom428/hallow-assist/contents/server/package.json?ref=v1.15.1")) return Tuple.Create(200, B("{\"version\":\"1.3.0\"}"));
                if (path == "/dl/places-1.3.zip") return Tuple.Create(200, PlacesZip);
                return null;
            });
            Environment.SetEnvironmentVariable("HALLOW_NAS_TEST_GITHUB", Gh.Url);
            PlacesHealth = new StandIn(path => path == "/healthz" ? (File.Exists(Path.Combine(Replies, "fail-health")) ? Tuple.Create(503, B("{\"ok\":false}")) : Tuple.Create(200, B("{\"ok\":true,\"app\":\"Hallow Places\",\"version\":\"" + DeployedVersion("hallow-places", "1.2") + "\"}"))) : null);
            AssistHealth = new StandIn(path => path == "/healthz" ? Tuple.Create(200, B("{\"ok\":true,\"app\":\"Hallow Assist relay\",\"version\":\"1.3\"}")) : null);
            // 1.1: the stand-in Hallow NAS agent (AgentTests.cs) - its /healthz answers once "docker compose" ran in its folder on the made-up NAS
            FA = new FakeAgent { TokenFile = Path.Combine(Nas, @"volume1\docker\hallow-nas-agent\config\admin-token"), Deployed = Path.Combine(Replies, "deployed-hallow-nas-agent.txt") };
            Ok(File.Exists(Path.Combine(Dir, @"bin\ssh.exe")) && Gh.Port > 0, "the stand-ins are ready (made-up NAS in the temp folder, HTTP on 127.0.0.1)");
        }
        static NasSettings TestSettings()
        {
            var key = Path.Combine(Dir, "test_key"); File.WriteAllText(key, "made-up key file (never a real key)");
            var s = NasSettings.Fix(new NasSettings { NasName = "Test NAS", Host = "127.0.0.1", User = "tester", KeyFile = key });
            s.Service("places").Port = PlacesHealth.Port; s.Service("assist").Port = AssistHealth.Port; s.AgentPort = FA.Port;
            s.Service("places").AppFolder = "/volume1/@docker/volumes/hallow-places-data/_data/app"; s.Service("places").AppStaging = Stage;
            return s;
        }
        static List<string> Logged() { return File.Exists(LogFile) ? File.ReadAllLines(LogFile).ToList() : new List<string>(); }
        static string NasFile(string p) { var f = Path.Combine(Nas, p.TrimStart('/').Replace('/', '\\')); return File.Exists(f) ? File.ReadAllText(f) : null; }
        static bool NasHas(string p) { var f = Path.Combine(Nas, p.TrimStart('/').Replace('/', '\\')); return File.Exists(f) || Directory.Exists(f); }
        static void Flag(string n, bool on) { var f = Path.Combine(Replies, n); if (on) File.WriteAllText(f, ""); else if (File.Exists(f)) File.Delete(f); }

        static void EndToEnd()
        {
            var s = TestSettings();
            var c = new Controller(new RealRunner(), new RealHttp(), new FakeGames(), s, false);
            var t = 0; clock = () => new DateTime(2026, 12, 1, 10, 0, 0).AddSeconds(t++); Jobs.Now = clock; c.Now = clock;
            // 1. not trusted yet: nothing but the read-only fingerprint scan
            var r0 = c.Read(true);
            Ok(r0.Trouble == SshTrouble.Unknown && !r0.Reached && !Logged().Any(l => l.StartsWith("ssh\t")), "before the fingerprint is trusted, no ssh command is sent");
            string err; var k = c.Ssh.Scan(out err);
            Ok(k != null && Logged().Any(l => l.StartsWith("keyscan\t127.0.0.1")), "Connect: ssh-keyscan reads the NAS's fingerprint");
            Ask.Answer = a => false;
            Ok(c.AfterScan(k, null) == "declined" && !File.Exists(Paths.KnownHosts), "the fingerprint is trusted only when you say so (Cancel writes nothing)");
            AskSpec asked = null; Ask.Answer = a => { asked = a; return true; };
            var res = c.AfterScan(k, null);
            Ok(res == "trusted" && KnownHosts.Has(Paths.KnownHosts, "127.0.0.1", 22) && asked != null && asked.Text.Contains(k.Fingerprint), "Trust this NAS: the dialog shows the fingerprint, then it's remembered");
            Pump(() => !c.Checking, 20000);
            var other = new HostKey { Type = "ssh-ed25519", Blob = "AAAAC3NzaC1lZDI1NTE5AAAAIOtherOtherOtherOtherOtherOtherOtherOtherOth2" }; other.Fingerprint = KnownHosts.Fingerprint(other.Blob);
            Ok(c.AfterScan(other, null) == "changed" && KnownHosts.Stored(Paths.KnownHosts, "127.0.0.1", 22) == k.Fingerprint, "a different fingerprint later is refused and never replaces the trusted one");
            Pump(() => !c.Checking, 20000);

            // 2. a read-only look
            File.Delete(LogFile);
            var r = c.Read(true); c.Apply(r);
            Ok(r.Reached && r.Probe.Volumes.Count == 2 && r.Probe.Containers.Count == 3, "the probe over the ssh stand-in: volumes and containers");
            Ok(r.DrivesKnown && r.Drives.Count == 2 && r.Drives[1].Warning, "drive health through sudo -n smartctl");
            var pl = r.Services.First(x => x.Def.Key == "places"); var asr = r.Services.First(x => x.Def.Key == "assist");
            Ok(pl.Running == new Version(1, 2, 0) && pl.Latest.Service == new Version(1, 3, 0) && pl.UpdateAvailable && !pl.Down, "Places: runs 1.2 (its /healthz), the latest release has 1.3 -> update available");
            Ok(asr.Running == new Version(1, 3, 0) && asr.Latest.Tag == "v1.15.1" && asr.Latest.Service == new Version(1, 3, 0) && !asr.UpdateAvailable, "Assist: the relay's own version from package.json at the release tag (not the Windows app's 1.15.1) -> up to date");
            Ok(pl.Phone != null && pl.Phone.Local.Version == "1.2" && pl.Phone.NasVersion == "1.1" && pl.Phone.Newer, "the phone-app folder: published 1.2 on this PC, 1.1 on the NAS");
            Ok(c.AlertsNow.Count(a => a.Kind == "update") == 2 && c.AlertsNow.Any(a => a.Kind == "drive"), "the overview lists the updates and the drive warning");
            var readOnly = Logged().Where(l => l.StartsWith("ssh\t")).Select(l => l.Substring(4)).ToList();
            Ok(readOnly.Count >= 4 && readOnly.All(x => x.StartsWith("echo '##df'") || x.Contains("smartctl") || x.StartsWith("ls -1Ap") || x.StartsWith("cat -- ")), "a look only reads (probe, smartctl, ls, cat latest.json)");

            // 3. a bad checksum: nothing reaches the NAS
            File.Delete(LogFile); BadDigest = true;
            var bad = Updater.Latest(c.Http, "Dom428/hallow-places");
            var jb = new Job { Kind = "update" }; var badPlan = Jobs.PrepareUpdate(jb, c.Ssh, c.Http, s.Service("places"), new ReleaseInfo { Tag = bad.Tag, Zip = bad.Zip, Service = new Version(1, 3, 0) }, new Version(1, 2, 0));
            Ok(badPlan.Error != null && badPlan.Error.Contains("checksum") && !Logged().Any(), "a download that doesn't match its SHA-256 is refused before anything is sent to the NAS");
            BadDigest = false;
            var noSum = Jobs.PrepareUpdate(new Job(), c.Ssh, c.Http, s.Service("places"), new ReleaseInfo { Tag = "v1.3", Zip = new GhAsset { Name = "x.zip", Url = Gh.Url + "/dl/places-1.3.zip" }, Service = new Version(1, 3, 0) }, new Version(1, 2, 0));
            Ok(noSum.Error != null && noSum.Error.Contains("checksum"), "a release without a checksum isn't used");

            // 4. the update
            File.Delete(LogFile);
            var j = new Job { Kind = "update" };
            var plan = Jobs.PrepareUpdate(j, c.Ssh, c.Http, s.Service("places"), pl.Latest, pl.Running);
            Ok(plan.Error == null && plan.Names.SequenceEqual(new[] { "Dockerfile", "docker-compose.yml", "lib", "package.json", "server.js" }), "the release's server folder, without .env, deploy.env, data and tests" + (plan.Error != null ? ": " + plan.Error : ""));
            var text = Jobs.PlanText(plan);
            Ok(plan.NasHasEnv && text.Contains("Replaces: Dockerfile, docker-compose.yml, lib, package.json, server.js") && text.Contains(".env") && text.Contains("backup-" + plan.Stamp) && text.Contains("docker compose up -d --build") && text.Contains("1.2 → 1.3"), "the dialog lists exactly what changes (replaced, kept, backup, compose)");
            Ok(Logged().All(l => l.StartsWith("ssh\tls -1Ap")), "preparing only reads the NAS folder");
            var ok = Jobs.RunUpdate(j, c.Ssh, c.Http, c.Log, plan);
            var P = "/volume1/docker/hallow-places"; var bk = P + "/.hallow-nas/backup-" + plan.Stamp;
            Ok(ok && !j.Failed, "the update ran to the end" + (j.Failed ? ": " + string.Join(" / ", j.Steps.Where(x => x.State == "failed").Select(x => x.Detail)) : ""));
            Ok(NasFile(P + "/.env") == "PUBLIC_URL=https://places.example.com\nSECRET=keep-me\n", ".env on the NAS is untouched (the release's own .env never arrived)");
            Ok(!NasHas(P + "/deploy.env") && !NasHas(P + "/data") && !NasHas(P + "/test") && !NasHas(P + "/README.md"), "no deploy.env, data, tests or extras were copied");
            Ok(NasFile(P + "/server.js") == "// v1.3" && NasHas(P + "/lib/new.js") && !NasHas(P + "/lib/old.js"), "the new version is in place");
            Ok(NasFile(bk + "/server.js") == "// v1.2" && NasHas(bk + "/lib/old.js") && !NasHas(bk + "/.env"), "the previous version is kept in .hallow-nas/backup-<time> (without .env)");
            Ok(!NasHas(P + "/.hallow-nas/incoming-" + plan.Stamp), "the incoming folder is gone (moved, not deleted)");
            Ok(DeployedVersion("hallow-places", "?") == "1.3.0" && j.Steps.Last().State == "done" && j.Steps.Last().Detail.Contains("1.3"), "docker compose up -d --build ran in the service folder, then /healthz answered 1.3");
            Ok(c.Log.Last("places").Result == "ok" && c.Log.Last("places").CanRollBack && File.Exists(Paths.UpdatesFile), "the update is remembered for Roll back");
            CheckLogged("the update");

            // 5. roll back
            File.Delete(LogFile);
            var rec = c.Log.Last("places"); var jr = new Job { Kind = "rollback" };
            var rp = Jobs.PrepareRollback(jr, c.Ssh, s.Service("places"), rec);
            var rtext = Jobs.RollbackText(rp);
            Ok(rp.Error == null && rtext.Contains("Puts back from .hallow-nas/backup-" + rec.Stamp) && rtext.Contains("Moves aside into .hallow-nas/undone-"), "the rollback dialog lists what moves where");
            var rok = Jobs.RunRollback(jr, c.Ssh, c.Http, c.Log, rp);
            Ok(rok && NasFile(P + "/server.js") == "// v1.2" && NasHas(P + "/lib/old.js") && !NasHas(P + "/lib/new.js") && NasFile(P + "/.env").Contains("SECRET=keep-me"), "Roll back puts 1.2 back, .env untouched");
            Ok(NasFile(P + "/.hallow-nas/undone-" + rp.Stamp + "/server.js") == "// v1.3" && !NasHas(bk), "the newer version is moved aside (nothing deleted), the backup folder is used up");
            Ok(DeployedVersion("hallow-places", "?") == "1.2.0" && c.Log.Last("places").Result == "rolled back" && !c.Log.Last("places").CanRollBack, "after compose /healthz answers 1.2; the record says rolled back");
            CheckLogged("the rollback");

            // 6. compose fails: the output is shown, Roll back is offered and works
            File.Delete(LogFile); Flag("fail-compose", true);
            var j2 = new Job { Kind = "update" }; var plan2 = Jobs.PrepareUpdate(j2, c.Ssh, c.Http, s.Service("places"), pl.Latest, new Version(1, 2, 0));
            var ok2 = Jobs.RunUpdate(j2, c.Ssh, c.Http, c.Log, plan2);
            Ok(!ok2 && j2.Failed && j2.LogTail.Contains("failed to solve") && j2.LogTail.Contains("made-up failure") && j2.CanRollBack, "docker compose fails: its output and the container's log tail are shown, Roll back is offered");
            Flag("fail-compose", false);
            var rp2 = Jobs.PrepareRollback(new Job(), c.Ssh, s.Service("places"), j2.Record); var rok2 = Jobs.RunRollback(new Job(), c.Ssh, c.Http, c.Log, rp2);
            Ok(rok2 && NasFile(P + "/server.js") == "// v1.2" && NasFile(P + "/.env").Contains("SECRET=keep-me"), "...and Roll back restores 1.2");

            // 7. the health check fails after the update
            Flag("fail-health", true);
            var j3 = new Job { Kind = "update" }; var plan3 = Jobs.PrepareUpdate(j3, c.Ssh, c.Http, s.Service("places"), pl.Latest, new Version(1, 2, 0));
            var ok3 = Jobs.RunUpdate(j3, c.Ssh, c.Http, c.Log, plan3);
            Ok(!ok3 && j3.Steps.Last().State == "failed" && j3.LogTail.Contains("docker logs --tail 60 hallow-places") && c.Log.Last("places").Result == "failed", "no answer at /healthz: failed, with the log tail");
            Flag("fail-health", false);
            Ok(Jobs.RunRollback(new Job(), c.Ssh, c.Http, c.Log, Jobs.PrepareRollback(new Job(), c.Ssh, s.Service("places"), j3.Record)) && NasFile(P + "/server.js") == "// v1.2", "...Roll back works there too");
            CheckLogged("the failed updates and their rollbacks");

            // 8. a service folder that isn't on the NAS
            File.Delete(LogFile);
            var miss = NasSettings.Fix(TestSettings()); miss.Service("places").NasDir = "/volume1/docker/not-there";
            var c2 = new Controller(new RealRunner(), new RealHttp(), new FakeGames(), miss, false);
            var pm = Jobs.PrepareUpdate(new Job(), c2.Ssh, c2.Http, miss.Service("places"), pl.Latest, new Version(1, 2, 0));
            Ok(pm.Error != null && pm.Error.Contains("isn't on the NAS") && !NasHas("/volume1/docker/not-there"), "a missing service folder: told to set it up by hand, nothing created");

            // 9. the phone-app folder
            File.Delete(LogFile);
            var app = "/volume1/@docker/volumes/hallow-places-data/_data/app";
            var jp = new Job { Kind = "phone" }; var pp = Jobs.PreparePhone(jp, new SshAppTarget(c.Ssh, app), s.Service("places"));
            var ptext = Jobs.PhoneText(pp);
            Ok(pp.Error == null && pp.Older.SequenceEqual(new[] { "HallowPlaces-1.1.apk" }) && ptext.Contains("Permanently removes the older APK: HallowPlaces-1.1.apk") && ptext.Contains("latest.json - last"), "the phone dialog lists the copies and says the older APK is permanently removed");
            var pok = Jobs.RunPhone(jp, pp);
            Ok(pok && File.ReadAllBytes(Path.Combine(Nas, app.TrimStart('/').Replace('/', '\\'), "HallowPlaces-1.2.apk")).SequenceEqual(File.ReadAllBytes(Path.Combine(Stage, "HallowPlaces-1.2.apk"))) && NasFile(app + "/latest.json").Contains("\"1.2\""), "the APK and latest.json are on the NAS (same bytes)");
            Ok(!NasHas(app + "/HallowPlaces-1.1.apk") && NasFile(app + "/notes.txt") != null && !Directory.GetFiles(Path.Combine(Nas, app.TrimStart('/').Replace('/', '\\')), ".hallow-upload-*").Any(), "only the newest APK is kept; other files stay; no upload leftovers");
            var order = Logged().Where(l => l.StartsWith("scp\t")).Select(l => l.Split('\t')[1]).ToList();
            Ok(order.Count == 2 && order[0].EndsWith(".hallow-upload-HallowPlaces-1.2.apk") && order[1].EndsWith(".hallow-upload-latest.json"), "the APK goes first, latest.json last");
            CheckLogged("the phone-app folder");
            // a published copy that doesn't match its latest.json is refused
            File.Delete(LogFile);
            File.AppendAllText(Path.Combine(Stage, "HallowPlaces-1.2.apk"), "x");
            var pbad = Jobs.PreparePhone(new Job(), new SshAppTarget(c.Ssh, app), s.Service("places"));
            Ok(pbad.Error != null && pbad.Error.Contains("size") && !Logged().Any(), "a published APK that doesn't match its latest.json is refused (nothing sent)");
            // a phone-app folder on the shared folder (SMB path) instead of SSH
            var smb = Path.Combine(Dir, @"share\android-app"); Directory.CreateDirectory(smb);
            File.WriteAllBytes(Path.Combine(smb, "HallowPlaces-1.0.apk"), new byte[10]);
            var apk2 = new byte[777]; File.WriteAllBytes(Path.Combine(Stage, "HallowPlaces-1.2.apk"), apk2);
            File.WriteAllText(Path.Combine(Stage, "latest.json"), "{\"version\":\"1.2\",\"file\":\"HallowPlaces-1.2.apk\",\"size\":777,\"sha256\":\"" + Sha(apk2) + "\"}");
            var ps = Jobs.PreparePhone(new Job(), new WinAppTarget(smb), s.Service("places"));
            Ok(ps.Error == null && Jobs.RunPhone(new Job(), ps) && File.Exists(Path.Combine(smb, "HallowPlaces-1.2.apk")) && File.Exists(Path.Combine(smb, "latest.json")) && !File.Exists(Path.Combine(smb, "HallowPlaces-1.0.apk")), "the phone-app folder also works on the shared folder (file copies)");

            // 10. refusals and ssh trouble
            File.Delete(LogFile);
            var rr = c.Ssh.Exec("rm -rf /volume1", 5000);
            Ok(rr.Refused && !Logged().Any(), "a command off the allow-list is refused before ssh starts");
            var up = c.Ssh.Upload(new[] { Path.Combine(P.Replace('/', '\\')) }, "/volume1/docker/hallow-places/.env", false, 5000);
            Ok(up.Refused && !Logged().Any(), "an upload onto .env is refused before scp starts");
            Flag("fail-auth", true); var ra = c.Read(true); Flag("fail-auth", false);
            Ok(!ra.Reached && ra.Trouble == SshTrouble.KeyRefused && ra.Connection.Contains("authorized_keys"), "a refused key says how to add it to authorized_keys (never asks for a password)");
            Flag("host-key-changed", true); var rc = c.Read(true); Flag("host-key-changed", false);
            Ok(!rc.Reached && rc.Trouble == SshTrouble.Changed && rc.Connection.Contains("changed nothing"), "a changed host key stops everything");
            Ok(!Logged().Any(l => l.Contains("REFUSED-OPTIONS")), "every ssh / scp call had BatchMode=yes, StrictHostKeyChecking=yes, PasswordAuthentication=no");

            // 11. the whole job through the Controller (prepare -> dialog -> run), declined and accepted
            c.Apply(c.Read(true));
            File.Delete(LogFile);
            AskSpec seen = null; Ask.Answer = a => { seen = a; return false; };
            c.StartUpdate("places"); Pump(() => !c.Busy, 30000);
            Ok(seen != null && seen.Title == "Update Hallow Places on the NAS?" && c.Job.Cancelled && !Logged().Any(l => l.Contains("mkdir") || l.StartsWith("scp")), "Not now in the dialog: nothing is changed on the NAS");
            Pump(() => !c.Checking, 20000);
            Ask.Answer = a => true; File.Delete(LogFile);
            c.StartUpdate("places"); Pump(() => !c.Busy, 60000); Pump(() => !c.Checking, 20000);
            Ok(c.Job.Done && !c.Job.Failed && NasFile(P + "/server.js") == "// v1.3" && NasFile(P + "/.env").Contains("SECRET=keep-me"), "Update now: the controller runs the whole update");
            c.StartRollback("places"); Pump(() => !c.Busy, 60000); Pump(() => !c.Checking, 20000);
            Ok(c.Job.Kind == "rollback" && c.Job.Done && !c.Job.Failed && NasFile(P + "/server.js") == "// v1.2", "Roll back through the controller");
            CheckLogged("the controller's jobs");
            Ask.Answer = null;
        }
        // every command the stand-ins saw must pass the allow-list; never rm -r, never .env as a target
        static void CheckLogged(string what)
        {
            var ctx = Allow.Context(TestSettings());
            var cmds = Logged().Where(l => l.StartsWith("ssh\t")).Select(l => l.Substring(4)).ToList();
            var bad = cmds.Where(x => Allow.Check(x, ctx) != null).ToList();
            var ups = Logged().Where(l => l.StartsWith("scp\t")).Select(l => l.Split('\t')).ToList();
            var badUp = ups.Where(u => Allow.CheckUpload(u[1], ctx) != null || u[2].Split('|').Any(n => Allow.Protected(n))).ToList();
            Ok(cmds.Count > 0 && bad.Count == 0 && badUp.Count == 0 && !cmds.Any(x => Regex.IsMatch(x, @"\brm\s+-[a-zA-Z]*r") && !Regex.IsMatch(x, @"^rm -rf -- '[^']+/\.hallow-nas/(backup|undone|incoming)-\d{8}-\d{6}'$")) &&!cmds.Any(x => Regex.IsMatch(x, @"'[^']*/\.env'")),
                what + ": all " + cmds.Count + " commands and " + ups.Count + " uploads were on the allow-list, inside the service folders, never rm -r (but an old copy in .hallow-nas), never .env" + (bad.Count > 0 ? " - NOT: " + bad[0] : ""));
        }

        // ================================================================ family
        static void StatusPrivacy()
        {
            var s = TestSettings(); s.Host = "192.168.77.5"; s.User = "secretuser"; s.NasName = "Grandmas NAS"; s.SmbPath = @"\\nas-secret-host\docker";
            s.Service("places").PublicUrl = "https://places.secret-domain.example";
            var c = new Controller(new RealRunner(), new RealHttp(), new FakeGames(), s, false); c.Ssh.TrustOverride = true;
            c.Apply(c.Read(true));
            var j = c.StatusJson();
            var leaks = new[] { "192.168", "secretuser", "Grandmas", "nas-secret-host", "secret-domain", "test_key", "/volume", "\\\\", "hallow-places", "Made Up HDD", "sda", Environment.UserName, Dir.Replace("\\", "\\\\") }.Where(x => j.Contains(x)).ToList();
            Ok(leaks.Count == 0 && !Regex.IsMatch(j, @"\b\d{1,3}\.\d{1,3}\.\d{1,3}\.\d{1,3}\b"), "status.json: no address, IP, account, name, path, container or drive name" + (leaks.Count > 0 ? " - found: " + string.Join(", ", leaks) : ""));
            Ok(j.Contains("\"app\":\"NAS\"") && j.Contains("\"volumes\":2") && j.Contains("\"driveWarnings\":1") && j.Contains("\"serviceUpdates\":") && j.Contains("\"connection\":\"ssh\"") && j.Contains("\"reachable\":true"), "status.json: counts and states");
            var ping = c.Command("ping"); var st = c.Command("status"); var menu = c.Command("menu");
            Ok(ping.StartsWith("ok ") && ping.Contains("\"app\":\"NAS\"") && st.StartsWith("ok {") && !st.Contains("192.168") && menu.Contains("\"check\""), "pipe: ping / status / menu");
            Ok(c.Command("open nowhere") == "error unknown page" && c.Command("frobnicate") == "error unknown command" && c.Command("") == "error no command", "pipe: unknown things are refused");
            var unset = new Controller(new RealRunner(), new RealHttp(), new FakeGames(), new NasSettings(), false);
            Ok(unset.Command("check") == "error not set up", "pipe: check before setup says so");
        }
        static void PipeRoundTrip()
        {
            var c = new Controller(new RealRunner(), new RealHttp(), new FakeGames(), TestSettings(), false);
            Family.Serve("NAS", line => line == "ping" ? c.Command("ping") : "error test");
            string reply = null; for (int i = 0; i < 20 && reply == null; i++) { reply = Family.Send("NAS", "ping", 3000); if (reply == null) Thread.Sleep(100); }
            Ok(reply != null && reply.StartsWith("ok ") && Family.PipeName("NAS").Contains(".test"), "the family pipe answers (a test-only pipe name, so Hub never sees it)");
        }
        static void UiSmoke()
        {
            Ask.Answer = a => false;
            bool okAll = true; string where = null;
            foreach (var light in new[] { false, true })
            {
                Look.IsLight = light; Program.LoadTheme(Application.Current);
                foreach (var dc in new[] { DemoCase.Healthy, DemoCase.DriveWarning, DemoCase.ServiceDown, DemoCase.UpdateAvailable })
                    foreach (var page in new[] { "dashboard", "services", "backups", "settings", "progress", "docker", "phone", "graphs", "storage", "alerts" })
                    {
                        try
                        {
                            var c = Demo.Make(dc); c.Apply(c.Read(true));
                            if (page == "progress") c.Job = new Job { Kind = "update", Title = "Updating", Failed = true, Done = true, LogTail = "x", Record = new UpdateRecord { From = "1.2", To = "1.3", Result = "failed", Backed = new List<string> { "server.js" } } };
                            var w = new MainWindow(c); c.Win = w; w.Go(page);
                            w.Content.ToString(); w.ClosingForQuit = true; w.Close();
                        }
                        catch (Exception e) { okAll = false; where = page + "/" + dc + ": " + e.Message; }
                    }
            }
            Look.IsLight = false; Program.LoadTheme(Application.Current);
            Ok(okAll, "every page builds in light and dark for every made-up NAS state" + (where != null ? " - " + where : ""));
            var setup = new Controller(new DemoRunner(DemoCase.Healthy), new DemoHttp(DemoCase.Healthy), new FakeGames(), new NasSettings(), true);
            var sw = new MainWindow(setup); setup.Win = sw; sw.Go("dashboard");
            Ok(sw.Content != null && !setup.S.Configured, "the first start shows Setup");
            sw.ClosingForQuit = true; sw.Close();
            var srcDir = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(typeof(Run).Assembly.Location), @"..\src"));
            var code = Directory.Exists(srcDir) ? string.Join("\n", Directory.GetFiles(srcDir, "*.cs").Select(File.ReadAllText)) : "";
            Ok(code.Length > 0 && !code.Contains("MessageBox.Show"), "the app's dialogs are its own - never MessageBox");
        }
        static void DemoCommandsAllowed()
        {
            var c = Demo.Make(DemoCase.UpdateAvailable); c.Apply(c.Read(true));
            var runner = (DemoRunner)c.Ssh.R; var ctx = Allow.Context(c.S);
            Ok(runner.Commands.Count > 0 && runner.Commands.All(x => Allow.Check(x, ctx) == null), "--snap's made-up NAS gets only allow-listed commands too");
        }
    }
}
