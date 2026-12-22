// Hallow NAS - where things live and the settings.
//   %APPDATA%\HallowNAS        settings.json, known_hosts (the NAS's SSH fingerprint, only after you trust it), updates.json (the
//                              service updates done, for rollback), status.json (counts and states only), crashes\,
//                              graphs.json (1.3: drive temperatures and service response times for the graphs, History13.cs)
// Test mode: HALLOW_NAS_TESTDIR = a folder; everything goes there, ssh / scp / ssh-keyscan are taken from <testdir>\bin (stand-ins
// the tests put there) and nothing else may be started.
// Never stored: a password (there is no password field anywhere - Hallow NAS signs in with an SSH key only).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

namespace HallowNAS
{
    public static class Paths
    {
        static string Env(string n) { var v = Environment.GetEnvironmentVariable(n); return string.IsNullOrWhiteSpace(v) ? null : v.Trim(); }
        public static string TestDir { get { return Env("HALLOW_NAS_TESTDIR"); } }
        public static bool TestMode { get { return TestDir != null; } }
        public static string Dir { get { return TestDir ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "HallowNAS"); } }
        public static string KnownHosts { get { return Path.Combine(Dir, "known_hosts"); } }
        public static string UpdatesFile { get { return Path.Combine(Dir, "updates.json"); } }
        // Windows' own OpenSSH client (ssh.exe, scp.exe, ssh-keyscan.exe). Test mode: the stand-ins in <testdir>\bin - never the real ones.
        public static string SshBin
        {
            get
            {
                if (TestMode) return Path.Combine(TestDir, "bin");
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "OpenSSH");
            }
        }
        public static string Work { get { return TestMode ? Path.Combine(TestDir, "work") : Path.Combine(Path.GetTempPath(), "HallowNAS"); } }   // release downloads, one fresh folder per update
    }

    // one Hallow service that runs in Docker on the NAS (Places, the Assist relay ...)
    public class ServiceDef
    {
        public string Key, Name, Repo, Container, NasDir, Volume;
        public int Port;                      // the NAS port compose maps to the container (local health check http://<NAS>:<port>/healthz)
        public string PublicUrl = "";         // https://places.example.com (optional; /healthz is checked there too)
        public string HealthPath = "/healthz";
        public string VersionFile = "server/package.json";   // the service's own version at a release tag (Assist's tags are the Windows app's)
        public string AppName, AppFolder = "", AppStaging = "", ApkPrefix;   // the phone app's update folder on the NAS and the local published copy
        // 1.4: a folder next to docker-compose.yml that is mounted into the container for the phone app's updates (Places: "android-app",
        // through a docker-compose.override.yml Hallow NAS writes - Places14.cs). null in an older settings file = the default
        public string AppMount;
        public string OldAppFolder = "";      // 1.4: the phone-app folder used before android-app (left on the NAS as it was; shown only)
        public bool Enabled = true;
    }

    // a folder with a Hallow backup the user pointed at - only its newest write time and total size are read, never the files' contents
    public class BackupDef { public string Name, Path = ""; }

    public class NasSettings
    {
        public string Look = "follow";
        public bool UseHallowAccent = true;
        public string NasName = "My NAS";     // shown in the window only (never in status.json)
        public string Host = "", User = "", KeyFile = "";
        public int Port = 22;
        public bool DockerSudo;               // docker needs "sudo -n" (only works when sudo needs no password; Hallow NAS never types one)
        public bool SmartSudo = true;         // drive health through "sudo -n smartctl"
        public string SmbPath = "";           // optional \\nas\share - read-only storage numbers when SSH isn't set up
        public bool TrayMode;                 // keep running in the tray with checks and quiet notifications (off by default; --tray for one run)
        public int CheckMinutes = 15;
        public bool AlertDrives = true, AlertFull = true, AlertDown = true, AlertUpdates = true;
        public int FullPercent = 90;
        public int BackupStaleDays = 8;
        public List<ServiceDef> Services = new List<ServiceDef>();
        public List<BackupDef> Backups = new List<BackupDef>();
        public string LastUpdateCheck, LastCrashShown, LastAlertKeys;
        // 1.1: the Hallow NAS agent (Phone access, Docker): its folder on the NAS, its port, the admin token only this PC holds
        // (encrypted for this Windows account with DPAPI - never the token itself in this file), its public address (shown only)
        public bool AgentEnabled = true;
        public string AgentDir = Agent.DefaultDir;
        public int AgentPort = Agent.Port;
        public string AgentKey = "";
        public string AgentPublicUrl = "";
        public bool AlertContainers = true;
        public bool AgentSeen;                // 1.2: the agent answered once - from then on "it doesn't answer" is an alert

        public bool SshReady { get { return !string.IsNullOrWhiteSpace(Host) && !string.IsNullOrWhiteSpace(User) && !string.IsNullOrWhiteSpace(KeyFile); } }
        public bool SmbReady { get { return !string.IsNullOrWhiteSpace(SmbPath); } }
        public bool Configured { get { return SshReady || SmbReady; } }
        // the agent as a service (its folder, container, port and /healthz) - not in Services, so the Services page stays the Hallow services
        public ServiceDef AgentService()
        {
            return new ServiceDef { Key = Agent.Key, Name = "Hallow NAS agent", Repo = "", Container = Agent.Container, NasDir = (AgentDir ?? "").Trim().TrimEnd('/'), Port = AgentPort, Enabled = AgentEnabled, VersionFile = "" };
        }

        public static List<ServiceDef> DefaultServices()
        {
            var od = Environment.GetEnvironmentVariable("OneDrive");
            Func<string, string> stage = rel => Paths.TestMode || string.IsNullOrEmpty(od) ? "" : Path.Combine(od, rel);
            return new List<ServiceDef> {
                new ServiceDef { Key = "places", Name = "Hallow Places", Repo = "Dom428/hallow-places", Container = "hallow-places", NasDir = "/volume1/docker/hallow-places",
                    Volume = "hallow-places-data", Port = 8091, AppName = "Hallow Places for Android", ApkPrefix = "HallowPlaces-", AppMount = "android-app",
                    AppStaging = stage(@"Hallow Places for Android\for the NAS app folder") },
                new ServiceDef { Key = "assist", Name = "Hallow Assist relay", Repo = "Dom428/hallow-assist", Container = "hallow-assist", NasDir = "/volume1/docker/hallow-assist",
                    Port = 8090, AppName = "Hallow Assist for Android", ApkPrefix = "HallowAssist-", AppFolder = "/volume1/docker/hallow-assist/android-app",
                    AppStaging = stage(@"Hallow Assist for Android\for the relay app folder") },
            };
        }
        public static List<BackupDef> DefaultBackups()
        {
            return new List<BackupDef> {
                new BackupDef { Name = "Hallow Keys off-PC backup" }, new BackupDef { Name = "Hallow Financials off-PC backup" },
                new BackupDef { Name = "Hallow Photos NAS copy" }, new BackupDef { Name = "Hallow Vault family backup" } };
        }

        public static bool Frozen;   // --snap: nothing is written
        static string FilePath { get { return Path.Combine(Paths.Dir, "settings.json"); } }
        public static NasSettings Load()
        {
            NasSettings s = null;
            try { if (File.Exists(FilePath)) s = new JavaScriptSerializer().Deserialize<NasSettings>(File.ReadAllText(FilePath)); } catch { s = null; }
            return Fix(s);
        }
        // fills what an older or hand-edited file left out (safe defaults; known services keep the user's own folders and ports)
        public static NasSettings Fix(NasSettings s)
        {
            if (s == null) s = new NasSettings();
            if (s.Services == null || s.Services.Count == 0) s.Services = DefaultServices();
            else
            {
                s.Services.RemoveAll(x => x == null || string.IsNullOrEmpty(x.Key));
                foreach (var d in DefaultServices()) if (!s.Services.Any(x => x.Key == d.Key)) s.Services.Add(d);
                foreach (var x in s.Services)
                {
                    if (x.OldAppFolder == null) x.OldAppFolder = "";
                    var d = DefaultServices().FirstOrDefault(y => y.Key == x.Key);
                    if (d == null) { if (x.AppMount == null) x.AppMount = ""; continue; }
                    if (x.AppMount == null) x.AppMount = d.AppMount ?? "";
                    if (string.IsNullOrEmpty(x.Name)) x.Name = d.Name; if (string.IsNullOrEmpty(x.Repo)) x.Repo = d.Repo;
                    if (string.IsNullOrEmpty(x.Container)) x.Container = d.Container; if (string.IsNullOrEmpty(x.ApkPrefix)) x.ApkPrefix = d.ApkPrefix;
                    if (string.IsNullOrEmpty(x.AppName)) x.AppName = d.AppName; if (string.IsNullOrEmpty(x.HealthPath)) x.HealthPath = d.HealthPath;
                    if (string.IsNullOrEmpty(x.VersionFile)) x.VersionFile = d.VersionFile; if (x.Port <= 0) x.Port = d.Port;
                    if (x.NasDir == null) x.NasDir = d.NasDir; if (x.Volume == null) x.Volume = d.Volume;
                    if (x.PublicUrl == null) x.PublicUrl = ""; if (x.AppFolder == null) x.AppFolder = d.AppFolder; if (x.AppStaging == null) x.AppStaging = d.AppStaging;
                }
            }
            if (s.Backups == null || s.Backups.Count == 0) s.Backups = DefaultBackups();
            foreach (var b in s.Backups) if (b.Path == null) b.Path = "";
            if (s.Port <= 0 || s.Port > 65535) s.Port = 22;
            if (s.CheckMinutes < 5) s.CheckMinutes = 15;
            if (s.FullPercent < 50 || s.FullPercent > 99) s.FullPercent = 90;
            if (s.BackupStaleDays < 1) s.BackupStaleDays = 8;
            if (s.Host == null) s.Host = ""; if (s.User == null) s.User = ""; if (s.KeyFile == null) s.KeyFile = ""; if (s.SmbPath == null) s.SmbPath = "";
            if (string.IsNullOrWhiteSpace(s.NasName)) s.NasName = "My NAS";
            if (s.AgentDir == null) s.AgentDir = Agent.DefaultDir; if (s.AgentPort <= 0 || s.AgentPort > 65535) s.AgentPort = Agent.Port;
            if (s.AgentKey == null) s.AgentKey = ""; if (s.AgentPublicUrl == null) s.AgentPublicUrl = "";
            return s;
        }
        public void Save()
        {
            if (Frozen) return;
            try { Directory.CreateDirectory(Paths.Dir); File.WriteAllText(FilePath, new JavaScriptSerializer().Serialize(this), new UTF8Encoding(false)); } catch { }
        }
        public ServiceDef Service(string key) { return Services.FirstOrDefault(x => x.Key == key); }
    }

    // a service update that was done (newest first) - what rollback needs: the names that were swapped and where the old ones went
    public class UpdateRecord
    {
        public string Service, Stamp, From, To, Time, Result;   // Result: "ok", "failed", "rolled back"
        public List<string> Names = new List<string>();          // what the release put in the folder
        public List<string> Backed = new List<string>();         // what was moved into .hallow-nas/backup-<stamp>
        public bool CanRollBack { get { return Result != "rolled back" && Backed != null && Backed.Count > 0; } }
    }

    public class UpdateLog
    {
        readonly string file;
        public List<UpdateRecord> Records = new List<UpdateRecord>();
        public UpdateLog(string path) { file = path; }
        public static UpdateLog Load(string path)
        {
            var l = new UpdateLog(path);
            try { if (path != null && File.Exists(path)) l.Records = new JavaScriptSerializer().Deserialize<List<UpdateRecord>>(File.ReadAllText(path)) ?? new List<UpdateRecord>(); } catch { }
            foreach (var r in l.Records) { if (r.Names == null) r.Names = new List<string>(); if (r.Backed == null) r.Backed = new List<string>(); }
            return l;
        }
        public void Save()
        {
            if (file == null || NasSettings.Frozen) return;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                var tmp = file + ".tmp";
                File.WriteAllText(tmp, new JavaScriptSerializer().Serialize(Records.Take(100).ToList()), new UTF8Encoding(false));
                if (File.Exists(file)) File.Replace(tmp, file, null); else File.Move(tmp, file);
            }
            catch { }
        }
        public UpdateRecord Last(string service) { return Records.FirstOrDefault(r => r.Service == service); }
        public void Add(UpdateRecord r) { Records.Insert(0, r); Save(); }
    }
}
