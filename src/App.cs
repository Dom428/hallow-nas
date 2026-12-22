// Hallow NAS - your NAS's health and the Hallow services on it, and updating those services without copying files by hand. Part of the
// Hallow family: a normal window (a tray icon only in tray mode), the family pipe "HallowFamily.NAS.<user>" (counts and states only),
// status.json, theme.json light / dark + accent, crash reports that stay on this PC (paths scrubbed), its own updates from GitHub that
// ask first, --snap for developer screenshots.
//   HallowNAS.exe                    the window (a second start brings the first one up)
//   HallowNAS.exe --tray             tray mode for this run: no window at start, a read-only check every few minutes and one quiet
//                                    notification for each new thing that needs a look (never during a game)
//   HallowNAS.exe --cmd <line>       a family-pipe command (ping / status / open / check / menu / invoke / quit)
// 1.1: Phone access (installs / updates the Hallow NAS agent on the NAS over the same SSH path, pairing codes, paired phones,
// Cloudflare Tunnel steps) and Docker (every container: start / stop / restart / logs / image update and roll back, through the
// agent, each asked first; a protected list) - Agent.cs. The agent's alerts join the Overview's.
//   HallowNAS.exe --snap <folder>    PNGs of every screen, dark and light, from a made-up NAS (nothing is started, nothing is sent)
// It talks to the NAS only with Windows' own OpenSSH client and an SSH key (never a password), checks every remote command against an
// allow-list first, and changes something on the NAS only after a click and a dialog that lists exactly what will change.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

[assembly: AssemblyTitle("Hallow NAS")]
[assembly: AssemblyProduct("Hallow NAS")]
[assembly: AssemblyCompany("Hallow")]
[assembly: AssemblyDescription("Your NAS's health and the Hallow services on it")]
[assembly: AssemblyVersion("1.4.0.0")]
[assembly: AssemblyFileVersion("1.4.0.0")]

namespace HallowNAS
{
    public static class Program
    {
        public const string Version = "1.4";
        static readonly string[] Known = { "--cmd", "--snap", "--tray" };
        [STAThread]
        public static int Main(string[] args)
        {
            int ci = Array.IndexOf(args, "--cmd");
            if (ci >= 0) return Family.RunCmd(ci + 1 < args.Length ? string.Join(" ", args.Skip(ci + 1)) : "");
            AppDomain.CurrentDomain.UnhandledException += (s, e) => { Crash.Write(e.ExceptionObject as Exception, "app"); Environment.Exit(1); };
            try { Native.SetProcessDpiAwarenessContext(new IntPtr(-4)); } catch { }
            System.Threading.Tasks.TaskScheduler.UnobservedTaskException += (s, e) => { Crash.Write(e.Exception, "background task"); e.SetObserved(); };
            int si = Array.IndexOf(args, "--snap");
            if (si >= 0)
            {
                if (si + 1 >= args.Length || args[si + 1].StartsWith("--")) return 2;   // a bare --snap never starts the real app
                Snap.On = true; NasSettings.Frozen = true;
                var sa = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                Snaps.All(sa, args[si + 1]); return 0;
            }
            if (args.Any(a => a.StartsWith("--") && !Known.Contains(a))) return 2;   // an unknown flag never starts the real app either
            bool tray = args.Contains("--tray");
            var startS = NasSettings.Load();
            Accent.Hex = Accent.Pick(startS.UseHallowAccent);
            Look.IsLight = Look.Resolve(startS.Look, Accent.FilePath);
            var leaf = Paths.TestMode ? ".Test" + (Paths.TestDir.ToLowerInvariant().GetHashCode() & 0x7FFFFFFF) : "";
            bool created;
            var mutex = new Mutex(true, @"Local\HallowNAS" + leaf, out created);
            if (!created)
            {
                if (tray) return 0;
                var page = args.FirstOrDefault(a => !a.StartsWith("--"));
                for (int i = 0; i < 12; i++) { var r = Family.Send("NAS", "open" + (page != null ? " " + page : ""), 5000); if (r != null) return r.StartsWith("ok") ? 0 : 1; Thread.Sleep(250); }
                return 2;
            }
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown }; LoadTheme(app);
            app.DispatcherUnhandledException += (s, e) => { Crash.Write(e.Exception, "window"); e.Handled = true; Environment.Exit(1); };
            // test mode: the same real runner, which then only starts the stand-ins in <testdir>\bin; HTTP only to this PC
            var c = new Controller(new RealRunner(), new RealHttp(), new RealGames(), startS, false);
            c.Start(tray || startS.TrayMode, !tray);
            app.Run();
            GC.KeepAlive(mutex);
            return 0;
        }
        public static void LoadTheme(Application app)
        {
            string xaml; using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("HallowNAS.Theme.xaml")) using (var r = new StreamReader(s)) xaml = r.ReadToEnd();
            xaml = xaml.Replace(";assembly=HallowNAS\"", ";assembly=" + Assembly.GetExecutingAssembly().GetName().Name + "\"");   // the tests' exe has its own name
            using (var m = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(Accent.Themed(xaml))))
            {
                var d = (ResourceDictionary)XamlReader.Load(m);
                var fill = (Color)ColorConverter.ConvertFromString(Accent.FillHex); var line = (Color)ColorConverter.ConvertFromString(Accent.TextHex);
                d["SelBg"] = Frozen(Color.FromArgb((byte)(Look.IsLight ? 0x38 : 0x40), fill.R, fill.G, fill.B));
                d["SelLine"] = Frozen(Color.FromArgb(0xB0, line.R, line.G, line.B));
                d["HoverBg"] = Frozen(Look.IsLight ? Color.FromArgb(0x0E, 0, 0, 0) : Color.FromArgb(0x10, 255, 255, 255));
                app.Resources.MergedDictionaries.Clear(); app.Resources.MergedDictionaries.Add(d);
            }
        }
        static SolidColorBrush Frozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
        static ImageSource icon;
        public static ImageSource AppIcon()
        {
            if (icon != null) return icon;
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("HallowNAS.hallow.ico"))
            {
                if (s == null) return null;
                var d = new IconBitmapDecoder(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
                icon = d.Frames.OrderByDescending(f => f.PixelWidth).First(); icon.Freeze(); return icon;
            }
        }
    }

    public static class Native
    {
        [System.Runtime.InteropServices.DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr value);
    }

    // what one look at the NAS found (made on a worker thread, then shown)
    public class Reading
    {
        public Probe Probe; public bool Reached; public string Connection; public SshTrouble Trouble;
        public List<DriveInfo2> Drives = new List<DriveInfo2>(); public string DriveNote; public bool DrivesKnown;
        public VolumeInfo Share; public List<ServiceState> Services = new List<ServiceState>(); public List<BackupState> Backups = new List<BackupState>();
        public AgentReading Agent;   // 1.1: the Hallow NAS agent (null = not used)
    }

    public partial class Controller
    {
        public static Controller Current;
        public readonly NasSettings S; public readonly SshClient Ssh; public readonly IHttp Http; public readonly IGameCheck Games; public readonly bool SnapMode;
        public UpdateLog Log;
        // swappable for --snap and tests (the real ones read this PC's files only as described in Backups.cs / Services.cs)
        public Func<ServiceDef, LocalPublish> LocalPhone = d => Phone.ReadLocal(d.AppStaging, d.ApkPrefix, false);
        public Func<BackupDef, BackupState> ScanBackup = Backups.Scan;
        public Func<string, VolumeInfo> ShareSpace = Backups.Share;
        public Func<DateTime> Now = () => DateTime.Now;
        public Reading R = new Reading();
        public List<Alert> AlertsNow = new List<Alert>();
        public bool Checking; public DateTime? LastCheck;
        public Job Job; public bool Busy { get { return Job != null && Job.Running; } }
        public bool GameNow; public bool TrayActive; public Tray TrayIcon; public MainWindow Win;
        public event Action Changed;
        public string Message;
        public readonly Dictionary<string, string> LogsShown = new Dictionary<string, string>();   // service key -> its docker logs tail (Services page)
        readonly Dictionary<string, ReleaseInfo> releases = new Dictionary<string, ReleaseInfo>();
        readonly Dispatcher ui = Dispatcher.CurrentDispatcher;
        DispatcherTimer statusSoon, checkTimer; string lastStatus; bool exiting;

        public Controller(IRunner runner, IHttp http, IGameCheck games, NasSettings s, bool snap)
        {
            Current = this; S = NasSettings.Fix(s); Ssh = new SshClient(runner, S); Http = http; Games = games; SnapMode = snap;
            Log = snap ? new UpdateLog(null) : UpdateLog.Load(Paths.UpdatesFile);
        }
        public void Start(bool tray, bool showWindow)
        {
            Family.Serve("NAS", Command);
            Win = new MainWindow(this);
            if (showWindow) Win.Show();
            if (tray) { TrayActive = true; TrayIcon = new Tray(this); }
            var look = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) }; look.Tick += (s, e) => ApplyLook(false); look.Start();
            var game = new DispatcherTimer { Interval = TimeSpan.FromSeconds(8) }; game.Tick += (s, e) => PollGame(); game.Start();
            checkTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(Math.Max(5, S.CheckMinutes)) }; checkTimer.Tick += (s, e) => { if (TrayActive || Win != null && Win.IsVisible) Refresh(false); }; checkTimer.Start();
            ShowCrashNotice();
            if (S.Configured) Refresh(false);
            DateTime lastCheck;
            if (!Paths.TestMode && (!DateTime.TryParse(S.LastUpdateCheck, out lastCheck) || (DateTime.Now - lastCheck).TotalHours > 20)) CheckForUpdate(false);
            WriteStatus(true);
        }
        public void Fire() { var h = Changed; if (h != null) h(); WriteStatus(false); }
        public void Say(string msg) { Message = msg; Fire(); }
        void OnUi(Action a) { if (SnapMode || ui.CheckAccess()) a(); else ui.BeginInvoke(a); }
        void Background(Action a, string name) { if (SnapMode) { a(); return; } new Thread(() => { try { a(); } catch (Exception e) { Crash.Write(e, name); } }) { IsBackground = true, Name = name }.Start(); }
        void PollGame()
        {
            if (SnapMode) return;
            new Thread(() =>
            {
                bool g = false; try { g = Games.Running(); } catch { }
                ui.BeginInvoke(new Action(() => { if (g != GameNow) { GameNow = g; if (!g) Announce(); Fire(); } }));
            }) { IsBackground = true }.Start();
        }

        // ================================================================ looking at the NAS (read only)
        public void Refresh(bool manual)
        {
            if (Checking || Busy) return;
            Checking = true; Fire();
            Background(() => { var r = Read(manual); OnUi(() => Apply(r)); }, "check");
        }
        public Reading Read(bool manual)
        {
            var r = new Reading();
            if (S.SshReady)
            {
                var prob = Ssh.SetupProblem();
                if (prob != null) { r.Connection = prob; r.Trouble = SshTrouble.NotSetUp; }
                else if (!Ssh.Trusted) { r.Trouble = SshTrouble.Unknown; r.Connection = SshClient.Explain(SshTrouble.Unknown, S.Port); }
                else
                {
                    var res = Ssh.Exec(Allow.Probe(S.DockerSudo), 60000);
                    if (res.Out.Contains("##df")) { r.Reached = true; r.Probe = Parse.ProbeOutput(res.Out); }
                    else { r.Trouble = SshClient.Classify(res); if (r.Trouble == SshTrouble.None) r.Trouble = SshTrouble.Failed; r.Connection = SshClient.Explain(r.Trouble, S.Port) ?? "The NAS answered, but not as expected: " + Jobs.Tail(res.All, 2); }
                }
                if (r.Reached) ReadDrives(r);
            }
            if (S.SmbReady && (r.Probe == null || r.Probe.Volumes.Count == 0)) r.Share = ShareSpace(S.SmbPath);
            foreach (var d in S.Services.Where(x => x.Enabled))
            {
                var st = new ServiceState { Def = d };
                if (r.Probe != null) { st.DockerKnown = r.Probe.Complete && r.Probe.DockerProblem == null; st.Container = r.Probe.Containers.FirstOrDefault(c => c.Name == d.Container); }
                st.Local = Health.Check(Http, Health.LocalUrl(S, d)); st.Public = Health.Check(Http, Health.PublicUrl(d));
                st.Latest = Release(d, manual);
                if (!string.IsNullOrEmpty(d.AppName) && (!string.IsNullOrWhiteSpace(d.AppStaging) || !string.IsNullOrWhiteSpace(d.AppFolder)))
                {
                    var ps = new PhoneState { Local = LocalPhone(d) };
                    var t = Target(d, r.Reached);
                    if (t == null) ps.NasProblem = string.IsNullOrWhiteSpace(d.AppFolder) ? "The NAS folder isn't set (Settings > Services)." : "Needs SSH.";
                    else
                    {
                        bool missing; string err; var names = t.List(out missing, out err);
                        if (names == null) ps.NasProblem = err; else if (missing) ps.NasMissing = true;
                        else { var lj = t.LatestJson(); ps.NasVersion = lj == null ? null : Parse.JsonString(lj, "version"); }
                    }
                    st.Phone = ps;
                }
                if (r.Reached && Places14.MountDir(d) != null) st.Mount = Places14.Read(Ssh, Http, S, d);   // 1.4: android-app (read only)
                r.Services.Add(st);
            }
            foreach (var b in S.Backups) r.Backups.Add(string.IsNullOrWhiteSpace(b.Path) ? new BackupState { Def = b } : ScanBackup(b));
            r.Agent = ReadAgent();
            return r;
        }
        // ================================================================ 1.1: the Hallow NAS agent (Agent.cs)
        public string TokenOverride;   // --snap: a made-up admin key (the real one is never read there)
        public string AgentToken { get { return TokenOverride ?? Agent.Unprotect(S.AgentKey); } }
        public AgentClient Client() { return new AgentClient(Http, Agent.Url(S), AgentToken); }
        // its /healthz on the home network, then (with the admin key this PC holds) its status, the paired phones and the protected list
        public AgentReading ReadAgent()
        {
            if (!S.AgentEnabled || string.IsNullOrWhiteSpace(S.Host)) return null;
            var a = new AgentReading();
            var h = Health.Check(Http, Health.LocalUrl(S, S.AgentService()));
            a.Reachable = h != null && h.Ok; a.Version = h == null ? null : h.Version; a.Error = h == null ? null : h.Error;
            var tok = AgentToken; a.HasKey = !string.IsNullOrEmpty(tok);
            if (!a.Reachable) return a;
            if (!a.HasKey) { a.KeyProblem = "This PC has no admin key for the agent yet. Make a new admin key writes one to the NAS (over SSH) and keeps it here."; return a; }
            var cl = new AgentClient(Http, Agent.Url(S), tok); int st; string err;
            a.Status = cl.Call<AgentStatus>("GET", "/api/status", null, out st, out err);
            if (a.Status == null) { a.KeyProblem = st == 401 ? "The agent doesn't accept this PC's admin key (it was made on another PC, or the agent's config folder changed). Make a new admin key fixes it." : err; return a; }
            a.KeyOk = true;
            var dv = cl.Call<AgentDevices>("GET", "/api/devices", null, out st, out err);
            if (dv != null && dv.Devices != null) a.Devices = dv.Devices.ToList();
            a.Protected = cl.Call<AgentProtected>("GET", "/api/protected", null, out st, out err);
            ReadMore(a, cl);   // 1.2: history, storage, the alerts centre (agent 1.1)
            return a;
        }
        public List<AgentContainer> AgentContainers() { return R.Agent != null && R.Agent.Status != null && R.Agent.Status.Containers != null ? R.Agent.Status.Containers.ToList() : new List<AgentContainer>(); }
        public bool AgentReady { get { return R.Agent != null && R.Agent.KeyOk && R.Agent.Status != null; } }
        public ServiceDef Def(string key) { return key == Agent.Key ? S.AgentService() : S.Service(key); }
        void ReadDrives(Reading r)
        {
            var scan = Ssh.Exec(Allow.SmartScan(S.SmartSudo), 30000);
            string problem; var devs = Parse.SmartScan(scan.All, out problem);
            if (problem == null && devs.Count == 0) problem = scan.Ok ? "none" : "missing";
            if (problem != null) { r.DriveNote = DriveNote(problem); return; }
            foreach (var d in devs.Take(16))
            {
                var x = Ssh.Exec(Allow.SmartDev(d.Key, d.Value, S.SmartSudo), 30000);
                var p = Parse.SmartProblem(x.All); if (p != null) { r.DriveNote = DriveNote(p); r.Drives.Clear(); return; }
                r.Drives.Add(Parse.Smart(d.Key, x.All));
            }
            r.DrivesKnown = true;
        }
        public static string DriveNote(string problem)
        {
            var ugos = " UGOS shows each drive's health itself: Storage Manager > the drive > its S.M.A.R.T. details.";
            if (problem == "sudo") return "Drive health needs smartctl through \"sudo -n\" without a password, which this SSH account doesn't have (Hallow NAS never types a sudo password). README: Drive health shows how to allow just smartctl." + ugos;
            if (problem == "missing") return "Drive health needs smartctl, which isn't on this NAS's command line." + ugos;
            if (problem == "permission") return "Drive health needs smartctl with sudo (turn on \"Read drive health with sudo -n\" in Settings > Connection)." + ugos;
            return "smartctl didn't list any drives." + ugos;
        }
        ReleaseInfo Release(ServiceDef d, bool manual)
        {
            ReleaseInfo r; lock (releases) releases.TryGetValue(d.Key, out r);
            var age = r == null ? TimeSpan.MaxValue : Now() - r.When;
            if (r != null && (age < TimeSpan.FromHours(6) && !manual || age < TimeSpan.FromMinutes(10)) && r.Error == null) return r;
            var n = ServiceReleases.Latest(Http, d);
            if (n.Error != null && r != null && r.Error == null) return r;   // keep what we knew
            lock (releases) releases[d.Key] = n;
            return n;
        }
        public void SetRelease(string key, ReleaseInfo r) { lock (releases) releases[key] = r; }   // --snap and tests
        public IAppTarget Target(ServiceDef d, bool sshOk)
        {
            var f = (d.AppFolder ?? "").Trim(); if (f.Length == 0) return null;
            if (f.StartsWith("/")) return sshOk && Allow.ValidRoot(f) ? new SshAppTarget(Ssh, f) : null;
            return new WinAppTarget(f);
        }
        public void Apply(Reading r)
        {
            R = r; Checking = false; LastCheck = Now();
            AlertsNow = Alerts.From(S, r.Probe, r.Drives, r.Services, r.Backups, Now());
            if (r.Share != null && r.Share.Percent >= S.FullPercent) AlertsNow.Insert(0, new Alert { Key = "full:share", Kind = "full", Text = "The shared folder's volume is " + Math.Floor(r.Share.Percent) + "% full (" + Fmt.Size(r.Share.FreeKb * 1024) + " free)." });
            AlertsNow.AddRange(Alerts.FromAgent(S, r.Agent, r.Reached, AlertsNow));   // 1.1: the agent's alerts (containers, image updates, ...)
            ApplyMore(r);   // 1.2: the agent's own alerts, then acknowledged / muted (never notified)
            RecordHistory(r);   // 1.3: a sample for the drive temperature and service response graphs (History13.cs)
            Announce();
            Fire();
        }
        // tray: one quiet notice for what's new (never during a game - it comes after)
        public string Announce()
        {
            if (!TrayActive || SnapMode) return null;
            var t = Alerts.Notice(S, AlertsNow, GameNow);
            if (t != null && TrayIcon != null) TrayIcon.Notify(t);
            if (TrayIcon != null) TrayIcon.SetTip(AlertsNow.Count == 0 ? "Hallow NAS - all good" : "Hallow NAS - " + Fmt.Count(AlertsNow.Count, "thing") + " to look at");
            return t;
        }
        public ServiceState State(string key) { return R.Services.FirstOrDefault(x => x.Def.Key == key); }

        // ================================================================ connecting the first time: the fingerprint
        public void Connect()
        {
            S.Save();
            var prob = Ssh.SetupProblem(); if (prob != null) { Say(prob); return; }
            Say("Asking the NAS for its SSH fingerprint...");
            Background(() =>
            {
                string err; var k = Ssh.Scan(out err);
                OnUi(() => AfterScan(k, err));
            }, "fingerprint");
        }
        public string AfterScan(HostKey k, string err)
        {
            if (k == null) { Say(err); return "none"; }
            var host = S.Host.Trim(); var stored = KnownHosts.Stored(Paths.KnownHosts, host, S.Port);
            if (stored != null && stored != k.Fingerprint)
            {
                Ask.Show(Win, new AskSpec { Title = "The NAS's fingerprint changed", Tone = AskTone.Danger, Go = "Close", Text = "You trusted " + stored + ", but the NAS now shows " + k.Fingerprint + " (" + KnownHosts.TypeName(k.Type) + ").\n\nHallow NAS won't connect and changed nothing. If you reinstalled UGOS or reset its SSH keys, compare the new fingerprint on the NAS and use Forget in Settings > Connection. Otherwise something may be pretending to be your NAS." });
                Say("The NAS's SSH fingerprint changed - not connected."); return "changed";
            }
            if (stored == null)
            {
                var ok = Ask.Confirm(Win, "Trust this NAS?", "This is the first connection to " + S.NasName + ". Its SSH fingerprint is:\n\n" + k.Fingerprint + "  (" + KnownHosts.TypeName(k.Type) + ")\n\nTo be sure it's your NAS, compare it with the one the NAS shows (README: Checking the fingerprint). Hallow NAS remembers it and stops if it ever changes.", "Trust this NAS", "Cancel", AskTone.Careful);
                if (!ok) { Say("Not connected - the fingerprint wasn't trusted."); return "declined"; }
                KnownHosts.Trust(Paths.KnownHosts, host, S.Port, k);
            }
            Say(null); Refresh(true); return "trusted";
        }
        public void Forget()
        {
            if (!Ask.Confirm(Win, "Forget the NAS's fingerprint?", "Hallow NAS forgets the SSH fingerprint it trusted for this NAS. The next Connect shows the NAS's fingerprint again for you to compare. Nothing on the NAS changes.", "Forget it", "Cancel", AskTone.Careful)) return;
            KnownHosts.Forget(Paths.KnownHosts, S.Host.Trim(), S.Port); Say("Forgotten. Connect shows the fingerprint again.");
        }
        // Places keeps its phone-app folder in its Docker volume: ask Docker where that is (read only)
        public void FindAppFolder(string key)
        {
            var d = S.Service(key); if (d == null || string.IsNullOrEmpty(d.Volume)) return;
            Background(() =>
            {
                var r = Ssh.Exec(Allow.VolumeDir(d.Volume, S.DockerSudo), 30000);
                var mp = r.Ok ? r.Out.Trim() : null;
                OnUi(() =>
                {
                    if (mp != null && Allow.ValidRoot(mp + "/app")) { d.AppFolder = mp + "/app"; S.Save(); Say("Found it: the phone-app folder is " + d.AppFolder + "."); }
                    else Say("Docker didn't say where " + d.Volume + " is: " + (r.Ok ? "an unexpected answer." : Jobs.Why(r, Ssh)));
                });
            }, "find folder");
        }
        public void ShowLogs(string key)
        {
            var d = Def(key); if (d == null) return;
            if (LogsShown.ContainsKey(key)) { LogsShown.Remove(key); Fire(); return; }
            Background(() =>
            {
                var r = Ssh.Exec(Allow.Logs(d.Container, 60, S.DockerSudo), 60000);
                OnUi(() => { LogsShown[key] = r.Ok || r.Out.Length > 0 ? Jobs.Tail(r.All, 60) : Jobs.Why(r, Ssh); Fire(); });
            }, "logs");
        }

        // ================================================================ the jobs (each: prepare read-only, then the dialog, then run)
        Job NewJob(string kind, string title, string key)
        {
            var j = new Job { Kind = kind, Title = title, ServiceKey = key, Running = true };
            j.Changed += () => OnUi(Fire);
            Job = j; if (Win != null) Win.Go("progress");
            return j;
        }
        void Finish(Job j, string summary)
        {
            j.Running = false; j.Done = true; if (summary != null) j.Summary = summary;
            if (TrayActive && TrayIcon != null && (Win == null || !Win.IsVisible)) TrayIcon.Notify(j.Summary);
            Fire();
            if (!j.Cancelled) { Checking = false; Refresh(true); }
        }
        public string StartUpdate(string key)
        {
            if (Busy) return "Something is already running.";
            var st = State(key); if (st == null || st.Latest == null || st.Latest.Zip == null) return "No release to update to.";
            if (!S.SshReady || !Ssh.Trusted) return "Updating a service needs SSH (Settings > Connection).";
            var d = st.Def; var rel = st.Latest; var from = st.Running;
            var j = NewJob("update", "Updating " + d.Name + " to " + Parse.Show(rel.Service), key);
            Background(() =>
            {
                var plan = Jobs.PrepareUpdate(j, Ssh, Http, d, rel, from);
                OnUi(() =>
                {
                    if (plan.Error != null) { Finish(j, "Nothing was changed on the NAS."); return; }
                    if (!Ask.Confirm(Win, "Update " + d.Name + " on the NAS?", Jobs.PlanText(plan), "Update now", "Not now", AskTone.Careful)) { j.Cancelled = true; Finish(j, "Not updated - nothing was changed on the NAS."); return; }
                    Background(() =>
                    {
                        var ok = Jobs.RunUpdate(j, Ssh, Http, Log, plan);
                        OnUi(() => Finish(j, ok ? d.Name + " " + Parse.Show(rel.Service) + " is running. The previous version is kept for Roll back." : d.Name + " didn't update cleanly" + (j.CanRollBack ? " - Roll back puts the previous version back." : ".")));
                    }, "update");
                });
            }, "prepare update");
            return null;
        }
        public UpdateRecord RollbackFor(string key) { var r = Log.Last(key); return r != null && r.CanRollBack ? r : null; }
        public string StartRollback(string key)
        {
            if (Busy) return "Something is already running.";
            var rec = RollbackFor(key); var d = Def(key); if (rec == null || d == null) return "There's nothing to roll back.";
            var j = NewJob("rollback", "Rolling " + d.Name + " back to " + rec.From, key);
            Background(() =>
            {
                var plan = Jobs.PrepareRollback(j, Ssh, d, rec);
                OnUi(() =>
                {
                    if (plan.Error != null) { Finish(j, "Nothing was changed on the NAS."); return; }
                    if (!Ask.Confirm(Win, "Roll " + d.Name + " back to " + rec.From + "?", Jobs.RollbackText(plan), "Roll back", "Not now", AskTone.Careful)) { j.Cancelled = true; Finish(j, "Not rolled back - nothing was changed on the NAS."); return; }
                    Background(() =>
                    {
                        var ok = Jobs.RunRollback(j, Ssh, Http, Log, plan);
                        OnUi(() => Finish(j, ok ? d.Name + " " + rec.From + " is running again." : d.Name + " didn't come back cleanly - the output is below."));
                    }, "rollback");
                });
            }, "prepare rollback");
            return null;
        }
        public string StartPhone(string key)
        {
            if (Busy) return "Something is already running.";
            var d = S.Service(key); if (d == null) return "Unknown service.";
            var t = Target(d, R.Reached); if (t == null) return "Set the phone-app folder on the NAS first (Settings > Services).";
            var j = NewJob("phone", "Updating " + d.AppName + " on the NAS", key);
            Background(() =>
            {
                var plan = Jobs.PreparePhone(j, t, d);
                OnUi(() =>
                {
                    if (plan.Error != null) { Finish(j, "Nothing was changed on the NAS."); return; }
                    if (!Ask.Confirm(Win, "Update " + d.AppName + " on the NAS?", Jobs.PhoneText(plan), "Update now", "Not now", AskTone.Careful)) { j.Cancelled = true; Finish(j, "Not updated - nothing was changed on the NAS."); return; }
                    Background(() =>
                    {
                        var ok = Jobs.RunPhone(j, plan);
                        OnUi(() => Finish(j, ok ? "Phones that update from the NAS now get " + d.AppName + " " + plan.Local.Version + "." : "The phone-app folder wasn't fully updated - see the step that failed."));
                    }, "phone");
                });
            }, "prepare phone");
            return null;
        }

        // ================================================================ 1.1: the agent - install / update (the SSH job), pairing, phones, containers
        public string StartAgent(bool newKey)
        {
            if (Busy) return "Something is already running.";
            if (!S.SshReady || !Ssh.Trusted) return "Installing the agent needs SSH (Settings > Connection).";
            var d = S.AgentService(); var a = R.Agent; var from = a != null && a.Reachable ? Parse.Ver(a.Version) : null;
            var title = newKey ? "Making a new admin key for the agent" : (from != null ? "Updating" : "Installing") + " the Hallow NAS agent " + Agent.Version;
            var j = NewJob("agent", title, Agent.Key);
            Background(() =>
            {
                var plan = Agent.Prepare(j, Ssh, d, from, AgentToken, newKey);
                OnUi(() =>
                {
                    if (plan.Error != null) { Finish(j, "Nothing was changed on the NAS."); return; }
                    var install = plan.Fresh || from == null && plan.Replace.Count == 0;
                    if (!Ask.Confirm(Win, newKey ? "Make a new admin key for the agent?" : install ? "Install the Hallow NAS agent on the NAS?" : "Update the Hallow NAS agent?", Agent.PlanText(plan), install ? "Install" : "Update now", "Not now", AskTone.Careful))
                    { j.Cancelled = true; Finish(j, "Nothing was changed on the NAS."); return; }
                    if (plan.NewToken != null) { S.AgentKey = Agent.Protect(plan.NewToken); S.Save(); }
                    Background(() =>
                    {
                        var ok = Jobs.RunUpdate(j, Ssh, Http, Log, plan);
                        OnUi(() => Finish(j, ok ? "The Hallow NAS agent " + Agent.Version + " is running. Phone access gives you a pairing code." : "The agent didn't " + (install ? "start" : "update") + " cleanly" + (j.CanRollBack ? " - Roll back puts the previous version back." : " - its log is below.")));
                    }, "agent");
                });
            }, "prepare agent");
            return null;
        }
        public PairingView Pairing; public bool PairingBusy;
        // a one-time pairing code: from the agent (admin key), else the newest one in its log (over SSH)
        public void GetPairCode()
        {
            if (PairingBusy) return;
            PairingBusy = true; Fire();
            Background(() =>
            {
                PairingView v = null; var cl = Client();
                if (cl.Ready && R.Agent != null && R.Agent.Reachable)
                {
                    int st; string err; var pc = cl.Call<AgentPairCode>("POST", "/api/pair-code", null, out st, out err);
                    DateTime until;
                    if (pc != null && DateTime.TryParse(pc.ExpiresAt, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out until)) v = new PairingView { Code = pc.Code, Expires = until };
                    else v = new PairingView { Error = err ?? "The agent didn't give a code." };
                }
                if ((v == null || v.Error != null) && S.SshReady && Ssh.Trusted)
                {
                    var r = Ssh.Exec(Allow.Logs(Agent.Container, 200, S.DockerSudo), 60000);
                    if (r.Ok) { var lv = Agent.CodeFromLog(r.All, DateTime.UtcNow); if (lv.Code != null || v == null) v = lv; }
                    else if (v == null) v = new PairingView { Error = Jobs.Why(r, Ssh) };
                }
                if (v == null) v = new PairingView { Error = "Hallow NAS can't reach the agent. Install it first (above), or set up SSH." };
                OnUi(() => { Pairing = v; PairingBusy = false; Fire(); });
            }, "pairing code");
        }
        public void RemovePhone(string id, string name)
        {
            if (!Ask.Confirm(Win, "Remove " + name + "?", name + " can't reach the agent any more - at once, from anywhere. Pairing it again needs a new code from here.", "Remove", "Not now", AskTone.Careful)) return;
            Background(() =>
            {
                int st; string err; var rep = Client().Call<AgentReply>("DELETE", "/api/devices/" + Uri.EscapeDataString(id), null, out st, out err);
                OnUi(() => { Say(rep != null ? name + " was removed." : "Not removed: " + err); Refresh(false); });
            }, "remove phone");
        }
        public readonly HashSet<string> ContainersBusy = new HashSet<string>(); public bool ImagesChecking;
        public static AskSpec ActionAsk(AgentContainer c, string action)
        {
            var n = c.Name;
            switch (action)
            {
                case "start": return new AskSpec { Title = "Start " + n + "?", Text = n + " starts again with its own settings (docker start).", Go = "Start", Stay = "Not now", Tone = AskTone.Careful };
                case "stop": return new AskSpec { Title = "Stop " + n + "?", Text = n + " stops and stays stopped until you start it again - here, from a phone or in UGOS. Anything that uses it stops working until then.", Go = "Stop it", Stay = "Not now", Tone = AskTone.Danger };
                case "restart": return new AskSpec { Title = "Restart " + n + "?", Text = n + " stops and starts again (docker restart). Anything that uses it is cut off for a moment.", Go = "Restart", Stay = "Not now", Tone = AskTone.Careful };
                case "update": return new AskSpec { Title = "Update " + n + "'s image?", Text = "The agent pulls the newest " + c.Image + " and recreates " + n + " with the same settings (the ports, volumes and environment from its compose file).\n\n•  The current image is kept for Roll back\n•  " + n + " is offline for a moment\n•  If the new one doesn't start, the old one comes back by itself", Go = "Update now", Stay = "Not now", Tone = AskTone.Careful };
                case "rollback": return new AskSpec { Title = "Roll " + n + " back?", Text = "The agent puts back the image " + n + " ran before its last update and recreates it with the same settings. " + n + " is offline for a moment.", Go = "Roll back", Stay = "Not now", Tone = AskTone.Careful };
            }
            return null;
        }
        // each action asks first, in the app's own dialog (check-update only reads, so it doesn't)
        public void ContainerAction(string name, string action)
        {
            var c = AgentContainers().FirstOrDefault(x => x.Name == name); if (c == null || ContainersBusy.Contains(name)) return;
            if (action != "check-update") { var ask = ActionAsk(c, action); if (ask == null || !Ask.Show(Win, ask)) return; }
            ContainersBusy.Add(name); Fire();
            Background(() =>
            {
                int st; string err; var rep = Client().Call<AgentReply>("POST", "/api/containers/" + Uri.EscapeDataString(name) + "/" + action, null, out st, out err);
                OnUi(() =>
                {
                    ContainersBusy.Remove(name);
                    string msg;
                    if (rep == null) msg = name + ": " + err;
                    else if (action == "check-update") msg = rep.UpdateAvailable == true ? "A newer " + c.Image + " is available for " + name + "." : rep.UpdateAvailable == false ? name + " runs the newest " + c.Image + "." : name + ": " + (rep.Reason ?? "the registry couldn't be asked.");
                    else if (action == "update") msg = rep.Updated == false ? name + " already runs the newest image." : name + " runs the new image. Roll back puts the previous one back.";
                    else msg = name + (action == "start" ? " was started." : action == "stop" ? " was stopped." : action == "restart" ? " was restarted." : " was rolled back.");
                    Say(msg); Refresh(false);
                });
            }, "container");
        }
        // looks for newer images of every container that has a registry (read only)
        public void CheckImages()
        {
            if (ImagesChecking || !AgentReady) return;
            var names = AgentContainers().Where(x => !x.Hallow).Select(x => x.Name).ToList();
            ImagesChecking = true; Say("Looking for newer images of " + Fmt.Count(names.Count, "container") + "...");
            Background(() =>
            {
                int found = 0; var cl = Client();
                foreach (var n in names) { int st; string err; var rep = cl.Call<AgentReply>("POST", "/api/containers/" + Uri.EscapeDataString(n) + "/check-update", null, out st, out err); if (rep != null && rep.UpdateAvailable == true) found++; }
                OnUi(() => { ImagesChecking = false; Say(found == 0 ? "No newer images." : Fmt.Count(found, "newer image") + " - Update is in that container's ⋯ menu."); Refresh(false); });
            }, "check images");
        }
        public void ContainerLogs(string name)
        {
            var key = "c:" + name;
            if (LogsShown.ContainsKey(key)) { LogsShown.Remove(key); Fire(); return; }
            Background(() =>
            {
                int st; var text = Client().Raw("GET", "/api/containers/" + Uri.EscapeDataString(name) + "/logs?tail=200", null, out st);
                OnUi(() => { LogsShown[key] = st == 200 ? Jobs.Tail(text, 200) : "The agent didn't give the log (" + (st <= 0 ? "no answer" : "it answered " + st) + ")."; Fire(); });
            }, "container logs");
        }
        public static List<string> ParseNames(string text) { return (text ?? "").Split(new[] { ',', ';', ' ', '\n', '\r', '\t' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()).Where(x => System.Text.RegularExpressions.Regex.IsMatch(x, @"^[a-zA-Z0-9][a-zA-Z0-9_.-]{0,127}$")).Distinct().ToList(); }
        public void SaveProtected(string text)
        {
            var names = ParseNames(text);
            Background(() =>
            {
                int st; string err; var rep = Client().Call<AgentProtected>("PUT", "/api/protected", Family.Json(new Dictionary<string, object> { { "names", names } }), out st, out err);
                OnUi(() => { Say(rep != null ? "Protected: " + string.Join(", ", rep.All ?? new string[0]) + "." : "Not saved: " + err); Refresh(false); });
            }, "protected");
        }

        // ================================================================ look
        public void ApplyLook(bool force)
        {
            var light = Look.Resolve(S.Look, Accent.FilePath); var acc = Accent.Pick(S.UseHallowAccent);
            if (!force && light == Look.IsLight && acc == Accent.Hex) return;
            Look.IsLight = light; Accent.Hex = acc; Program.LoadTheme(Application.Current); Look.TitleBars();
            if (Win != null) Win.Rebuild();
            WriteStatus(false);
        }
        void ShowCrashNotice()
        {
            var f = Crash.Files().FirstOrDefault(); if (f == null || f.Name == S.LastCrashShown) return;
            S.LastCrashShown = f.Name; S.Save();
            if (f.LastWriteTime < DateTime.Now.AddDays(-30)) return;
            Message = "Hallow NAS closed unexpectedly last time. A crash report was saved on this PC (Settings > About). Nothing was sent anywhere.";
        }
        public void OpenFolder(string dir) { if (SnapMode || Paths.TestMode) return; try { Directory.CreateDirectory(dir); Process.Start("explorer.exe", "\"" + dir + "\""); } catch { } }
        public void OpenUrl(string url) { if (SnapMode || Paths.TestMode || url == null || !url.StartsWith("https://")) return; try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { } }
        public void SetCheckMinutes(int m) { S.CheckMinutes = Math.Max(5, m); S.Save(); if (checkTimer != null) checkTimer.Interval = TimeSpan.FromMinutes(S.CheckMinutes); }

        // ================================================================ the family pipe (counts and states only)
        bool OnUiWait(Action a) { if (SnapMode) { a(); return true; } var op = ui.BeginInvoke(a); return op.Wait(TimeSpan.FromSeconds(10)) == DispatcherOperationStatus.Completed; }
        static string Ok(Dictionary<string, object> d) { return "ok " + Family.Json(d); }
        public string Command(string line)
        {
            var l = (line ?? "").Trim(); if (l.Length == 0) return "error no command";
            int sp = l.IndexOf(' '); var cmd = (sp < 0 ? l : l.Substring(0, sp)).ToLowerInvariant(); var arg = sp < 0 ? "" : l.Substring(sp + 1).Trim().ToLowerInvariant();
            if (cmd == "ping") return Ok(new Dictionary<string, object> { { "app", "NAS" }, { "version", Program.Version }, { "look", Look.IsLight ? "light" : "dark" } });
            if (cmd == "status") { string json = null; return OnUiWait(() => json = StatusJson()) && json != null ? "ok " + json : "error busy"; }
            if (cmd == "open") { string err = null; if (!OnUiWait(() => err = Open(arg))) return "error busy"; return err == null ? "ok" : "error " + err; }
            if (cmd == "check") { string err = null; if (!OnUiWait(() => err = CheckCmd())) return "error busy"; return err == null ? "ok" : "error " + err; }
            if (cmd == "menu") { List<object> items = null; return OnUiWait(() => items = MenuItems()) ? Ok(new Dictionary<string, object> { { "app", "NAS" }, { "items", items } }) : "error busy"; }
            if (cmd == "invoke") { string err = null; if (!OnUiWait(() => err = Invoke(arg))) return "error busy"; return err == null ? "ok" : "error " + err; }
            if (cmd == "quit") { if (Busy) return "error busy updating"; new Timer(_ => ui.BeginInvoke(new Action(Quit)), null, 300, Timeout.Infinite); return "ok"; }
            return "error unknown command";
        }
        string CheckCmd() { if (Busy) return "busy updating"; if (!S.Configured) return "not set up"; Refresh(true); return null; }
        public string Open(string page)
        {
            var p = string.IsNullOrEmpty(page) ? "dashboard" : page;
            if (p != "dashboard" && p != "services" && p != "backups" && p != "settings" && p != "progress" && p != "docker" && p != "phone" && p != "graphs" && p != "storage" && p != "alerts") return "unknown page";
            if (Win == null) return "no window";
            if (p == "progress" && Job == null) p = "services";
            Win.Go(p); Win.Bring(); return null;
        }
        public List<object> MenuItems()
        {
            Func<string, string, Dictionary<string, object>> it = (id, label) => new Dictionary<string, object> { { "id", id }, { "label", label } };
            var items = new List<object> { it("dashboard", "Overview" + (AlertsNow.Count > 0 ? " (" + AlertsNow.Count + ")" : "")), it("services", "Services"), it("graphs", "Graphs"), it("storage", "Storage"), it("alerts", "Alerts" + (NewAlerts > 0 ? " (" + NewAlerts + " new)" : "")), it("docker", "Docker"), it("phone", "Phone access"), it("backups", "Backups") };
            if (Job != null) items.Add(it("progress", Busy ? "Updating..." : "Last job"));
            items.Add(new Dictionary<string, object> { { "id", "-" } });
            items.Add(it("check", "Check now")); items.Add(it("settings", "Settings"));
            return items;
        }
        public string Invoke(string id)
        {
            switch (id)
            {
                case "dashboard": case "services": case "backups": case "settings": case "progress": case "docker": case "phone": case "graphs": case "storage": case "alerts": return Open(id);
                case "check": return CheckCmd();
            }
            return "unknown item";
        }
        // status.json: counts and states only - never the NAS's address or name, an account, a path, an IP or a container / drive name
        public string StatusJson()
        {
            var r = R; var p = r.Probe; var sv = r.Services; var vols = p != null ? p.Volumes : r.Share != null ? new List<VolumeInfo> { r.Share } : new List<VolumeInfo>();
            Func<double, object> pct = v => v < 0 ? null : (object)(int)Math.Round(v);
            return Family.Json(new Dictionary<string, object> {
                { "app", "NAS" }, { "version", Program.Version }, { "updated", Family.Time(DateTime.Now) }, { "running", !exiting },
                { "setUp", S.Configured }, { "connection", S.SshReady ? "ssh" : S.SmbReady ? "smb" : "none" }, { "trusted", S.SshReady && Ssh.Trusted },
                { "reachable", r.Reached || r.Share != null }, { "problem", r.Trouble == SshTrouble.None ? null : r.Trouble.ToString().ToLowerInvariant() },
                { "checking", Checking }, { "lastCheck", LastCheck.HasValue ? Family.Time(LastCheck.Value) : null },
                { "volumes", vols.Count }, { "volumesFull", vols.Count(v => v.Percent >= S.FullPercent) }, { "fullestPercent", vols.Count == 0 ? null : pct(vols.Max(v => v.Percent)) },
                { "drives", r.Drives.Count }, { "driveWarnings", r.Drives.Count(d => d.Warning) }, { "driveHealthKnown", r.DrivesKnown },
                { "cpuPercent", p == null ? null : pct(p.CpuPercent) }, { "memoryPercent", p == null ? null : pct(p.MemPercent) }, { "temperatureC", p == null ? null : pct(p.TempC) },
                { "uptimeHours", p == null || p.UptimeSec < 0 ? null : (object)(int)(p.UptimeSec / 3600) },
                { "containers", p == null ? 0 : p.Containers.Count }, { "containersRunning", p == null ? 0 : p.Containers.Count(c => c.Running) },
                { "hallowServices", sv.Count(x => x.Installed) }, { "servicesDown", sv.Count(x => x.Down) }, { "serviceUpdates", sv.Count(x => x.UpdateAvailable) },
                { "phoneAppUpdates", sv.Count(x => x.Phone != null && x.Phone.Newer) },
                { "backups", r.Backups.Count(b => b.Set) }, { "backupsStale", r.Backups.Count(b => b.Stale(S.BackupStaleDays, Now())) },
                { "alerts", AlertsNow.Count }, { "alertsNew", NewAlerts }, { "alertsMuted", AlertsNow.Count(a => a.Muted) },
                { "storageFullSoon", StorageFullSoon() }, { "fullSoonDays", FullSoonDays() }, { "updating", Busy }, { "job", Job == null ? null : Job.Kind }, { "lastJobOk", Job == null || Job.Running || Job.Cancelled ? null : (object)!Job.Failed },
                { "agent", r.Agent != null && r.Agent.Reachable }, { "agentVersion", r.Agent != null && r.Agent.Reachable ? r.Agent.Version : null }, { "agentKeyOk", r.Agent != null && r.Agent.KeyOk },
                { "phones", r.Agent != null && r.Agent.KeyOk ? (object)r.Agent.Devices.Count : null }, { "containerActions", r.Agent != null && r.Agent.Status != null ? (object)r.Agent.Status.Actions : null },
                { "gameRunning", GameNow }, { "trayMode", TrayActive },
                { "look", Look.IsLight ? "light" : "dark" }, { "lastCrash", Crash.Last().HasValue ? Family.Time(Crash.Last().Value) : null } });
        }
        public void WriteStatus(bool force)
        {
            if (SnapMode) return;
            if (statusSoon == null) { statusSoon = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) }; statusSoon.Tick += (s, e) => { statusSoon.Stop(); var json = StatusJson(); var key = System.Text.RegularExpressions.Regex.Replace(json, "\"updated\":\"[^\"]*\"", ""); if (key == lastStatus && !force) return; lastStatus = key; new Thread(() => Family.WriteStatus(json)) { IsBackground = true }.Start(); }; }
            if (force) lastStatus = null;
            statusSoon.Stop(); statusSoon.Start();
        }
        public Action ShutdownApp; public bool Exiting { get { return exiting; } }   // 1.2.1: tests (closing the window without ending the test run)
        public void Quit()
        {
            if (exiting) return; exiting = true;
            try { Family.WriteStatus(StatusJson()); } catch { }
            Family.Stopping = true;
            if (TrayIcon != null) TrayIcon.Dispose();
            if (Win != null) { Win.ClosingForQuit = true; Win.Close(); }
            if (ShutdownApp != null) ShutdownApp(); else Application.Current.Shutdown();
        }

        // ================================================================ Hallow NAS's own updates
        GhRelease pending; public string UpdateText;
        public void CheckForUpdate(bool manual)
        {
            if (Paths.TestMode || SnapMode) return;
            if (manual) UpdateText = "Checking the update server for a newer Hallow NAS...";
            new Thread(() =>
            {
                var r = Updater.Latest(Http, Updater.Repo);
                ui.BeginInvoke(new Action(() =>
                {
                    S.LastUpdateCheck = DateTime.Now.ToString("s"); S.Save();
                    if (r == null) { if (manual) UpdateText = "Couldn't reach the update server - try again later."; }
                    else if (!Updater.IsNewer(r)) { if (manual) UpdateText = "You have the newest version (v" + Program.Version + ")."; }
                    else { pending = r; UpdateText = "Hallow NAS v" + Updater.Ver(r.Version) + " is available."; if (!manual) Message = UpdateText + " Settings > About installs it."; }
                    Fire();
                }));
            }) { IsBackground = true }.Start();
        }
        public bool HasUpdate { get { return pending != null; } }
        public void InstallUpdate(Window owner)
        {
            if (pending == null) return;
            if (Busy) { Ask.Tell(owner, "Update Hallow NAS", "An update is running on the NAS - update Hallow NAS when it's done."); return; }
            if (!Ask.Confirm(owner, "Update Hallow NAS", "Install Hallow NAS v" + Updater.Ver(pending.Version) + " now?\n\nIt downloads from Hallow's release page, checks the file, and reopens by itself.", "Install now", "Not now", AskTone.Plain)) return;
            var r = pending; UpdateText = "Updating..."; Fire();
            new Thread(() => { var err = Updater.Install(Http, r); ui.BeginInvoke(new Action(() => { UpdateText = err ?? "Installing - Hallow NAS reopens by itself."; Fire(); })); }) { IsBackground = true }.Start();
        }
    }
}
