// Hallow NAS - the Hallow services on the NAS: their health endpoints, their latest GitHub release, and the three jobs that change
// something - each one only after a click AND a dialog that lists exactly what will change:
//   Update a service: download the release zip (GitHub's SHA-256 checked), copy its server folder into <NAS folder>/.hallow-nas/
//     incoming-<time>, move the files it replaces into .hallow-nas/backup-<time> (the previous version, for one-click rollback), move
//     the new ones in, docker compose up -d --build, then the health check (logs tail when it fails). .env, deploy.env, data and the
//     phone-app folder are never copied, moved or overwritten; nothing on the NAS is deleted.
//   Roll back: the newer files go aside into .hallow-nas/undone-<time>, the backup comes back, docker compose up -d --build, health check.
//   Update a phone-app folder: the APK, then latest.json (so a phone never sees a latest.json without its APK), from the published copy
//     on this PC (its size and SHA-256 checked against its latest.json first); the older APKs are removed so only the newest is there.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace HallowNAS
{
    public class HealthResult { public bool Ok; public string Version, Error, Url; public long Ms = -1; }   // 1.3: Ms = how long it took to answer (the Service response graph)
    public static class Health
    {
        public static string LocalUrl(NasSettings s, ServiceDef d)
        {
            var h = (s.Host ?? "").Trim(); if (h.Length == 0 || d.Port <= 0) return null;
            if (h.Contains(":")) h = "[" + h + "]";
            return "http://" + h + ":" + d.Port + d.HealthPath;
        }
        public static string PublicUrl(ServiceDef d)
        {
            var p = (d.PublicUrl ?? "").Trim().TrimEnd('/');
            return Regex.IsMatch(p, @"^https?://[A-Za-z0-9.-]+(:\d+)?$") ? p + d.HealthPath : null;
        }
        public static HealthResult Check(IHttp h, string url)
        {
            var r = new HealthResult { Url = url };
            if (url == null) return null;
            int st; var sw = System.Diagnostics.Stopwatch.StartNew(); var body = h.Get(url, "application/json", 6000, out st); r.Ms = sw.ElapsedMilliseconds;
            if (st == 200 && Parse.JsonTrue(body, "ok")) { r.Ok = true; r.Version = Parse.JsonString(body, "version"); }
            else r.Error = st > 0 ? "answered " + st : "no answer";
            return r;
        }
    }

    public class ReleaseInfo { public string Tag, Error; public Version Service; public GhAsset Zip; public DateTime When; }
    public static class ServiceReleases
    {
        // the latest release and the SERVICE's version in it (its package.json at that tag - Assist's tags are the Windows app's numbers)
        public static ReleaseInfo Latest(IHttp h, ServiceDef d)
        {
            var r = Updater.Latest(h, d.Repo);
            if (r == null) return new ReleaseInfo { Error = "The release page didn't answer.", When = DateTime.Now };
            var info = new ReleaseInfo { Tag = r.Tag, Zip = r.Zip, When = DateTime.Now };
            if (!string.IsNullOrEmpty(d.VersionFile))
            {
                int st; var pj = h.Get(Updater.Api + "/repos/" + d.Repo + "/contents/" + d.VersionFile + "?ref=" + Uri.EscapeDataString(r.Tag ?? ""), "application/vnd.github.raw", 15000, out st);
                if (st == 200) info.Service = Parse.Ver(Parse.JsonString(pj, "version"));
            }
            if (info.Service == null) info.Service = Parse.Ver(r.Tag);
            return info;
        }
    }

    // the phone app's update as published on this PC (OneDrive staging folder): latest.json + the APK it names
    public class LocalPublish { public string Version, File, Path, Sha, Problem; public long Size; }
    public class PhoneState
    {
        public LocalPublish Local; public string NasVersion, NasProblem; public bool NasMissing;
        public bool Newer
        {
            get
            {
                if (Local == null || Local.Problem != null || NasProblem != null) return false;
                var a = Parse.Ver(Local.Version); var b = Parse.Ver(NasVersion);
                return a != null && (b == null || a > b);
            }
        }
    }
    public static class Phone
    {
        public static LocalPublish ReadLocal(string dir, string prefix, bool hash)
        {
            var p = new LocalPublish();
            if (string.IsNullOrWhiteSpace(dir)) { p.Problem = "No published copy set (Settings > Services)."; return p; }
            try
            {
                var lj = System.IO.Path.Combine(dir, "latest.json");
                if (!System.IO.File.Exists(lj)) { p.Problem = "No latest.json in the published copy yet."; return p; }
                var json = System.IO.File.ReadAllText(lj);
                p.Version = Parse.JsonString(json, "version"); p.File = Parse.JsonString(json, "file"); p.Sha = (Parse.JsonString(json, "sha256") ?? "").ToLowerInvariant(); p.Size = Parse.JsonLong(json, "size");
                if (p.File == null || !Allow.Apk.IsMatch(p.File) || !p.File.StartsWith(prefix ?? "", StringComparison.Ordinal)) { p.Problem = "latest.json names an unexpected file."; return p; }
                p.Path = System.IO.Path.Combine(dir, p.File);
                if (!System.IO.File.Exists(p.Path)) { p.Problem = "The APK that latest.json names isn't next to it."; return p; }
                if (new FileInfo(p.Path).Length != p.Size) { p.Problem = "The APK's size doesn't match its latest.json."; return p; }
                if (hash && Updater.Sha256(p.Path) != p.Sha) { p.Problem = "The APK's SHA-256 doesn't match its latest.json."; return p; }
            }
            catch (Exception e) { p.Problem = "Couldn't read the published copy: " + Crash.NoPaths(e.Message); }
            return p;
        }
    }

    // a phone-app folder on the NAS: over SSH (a NAS path like /volume1/docker/hallow-assist/android-app) or a Windows / SMB path
    public interface IAppTarget
    {
        string Where { get; }
        List<string> List(out bool missing, out string error);
        string LatestJson();
        string MakeDir();
        string Put(string local, string name);   // copies to .hallow-upload-<name>, then renames onto <name>
        string Remove(string name);
    }
    public class SshAppTarget : IAppTarget
    {
        readonly SshClient ssh; readonly string dir;
        public SshAppTarget(SshClient s, string d) { ssh = s; dir = d; }
        public string Where { get { return dir; } }
        public List<string> List(out bool missing, out string error)
        {
            var r = ssh.Exec(Allow.Ls(dir), 30000); missing = false; error = null;
            if (r.Ok) return Jobs.LsNames(r.Out);
            if (r.All.Contains("No such file or directory")) { missing = true; return new List<string>(); }
            error = Jobs.Why(r, ssh); return null;
        }
        public string LatestJson() { var r = ssh.Exec(Allow.CatLatest(dir), 30000); return r.Ok ? r.Out : null; }
        public string MakeDir() { var r = ssh.Exec(Allow.Mkdir(dir), 30000); return r.Ok ? null : Jobs.Why(r, ssh); }
        public string Put(string local, string name)
        {
            var tmp = dir + "/.hallow-upload-" + name;
            var r = ssh.Upload(new[] { local }, tmp, false, 30 * 60000); if (!r.Ok) return Jobs.Why(r, ssh);
            r = ssh.Exec(Allow.Mv(new[] { tmp }, dir + "/" + name), 60000); return r.Ok ? null : Jobs.Why(r, ssh);
        }
        public string Remove(string name) { var r = ssh.Exec(Allow.RmApk(dir, name), 60000); return r.Ok ? null : Jobs.Why(r, ssh); }
    }
    public class WinAppTarget : IAppTarget
    {
        readonly string dir;
        public WinAppTarget(string d) { dir = d; }
        public string Where { get { return dir; } }
        public List<string> List(out bool missing, out string error)
        {
            missing = false; error = null;
            try { if (!Directory.Exists(dir)) { missing = true; return new List<string>(); } return Directory.GetFileSystemEntries(dir).Select(System.IO.Path.GetFileName).ToList(); }
            catch (Exception e) { error = Crash.NoPaths(e.Message); return null; }
        }
        public string LatestJson() { try { var f = System.IO.Path.Combine(dir, "latest.json"); return File.Exists(f) ? File.ReadAllText(f) : null; } catch { return null; } }
        public string MakeDir() { try { Directory.CreateDirectory(dir); return null; } catch (Exception e) { return Crash.NoPaths(e.Message); } }
        public string Put(string local, string name)
        {
            if (Allow.Protected(name) || !(name == "latest.json" || Allow.Apk.IsMatch(name))) return "Refused: " + name;
            try
            {
                var tmp = System.IO.Path.Combine(dir, ".hallow-upload-" + name); var dest = System.IO.Path.Combine(dir, name);
                File.Copy(local, tmp, true);
                if (File.Exists(dest)) File.Replace(tmp, dest, null); else File.Move(tmp, dest);
                return null;
            }
            catch (Exception e) { return Crash.NoPaths(e.Message); }
        }
        public string Remove(string name)
        {
            if (!Allow.Apk.IsMatch(name)) return "Refused: " + name;
            try { File.Delete(System.IO.Path.Combine(dir, name)); return null; } catch (Exception e) { return Crash.NoPaths(e.Message); }
        }
    }

    public class Step { public string Text, State = "waiting", Detail; }   // waiting / running / done / failed / skipped
    public class Job
    {
        public string Kind, Title, ServiceKey;   // Kind: update / rollback / phone / agent (1.1: installing or updating the agent)
        public readonly List<Step> Steps = new List<Step>();
        public bool Running, Done, Failed, Cancelled; public string Summary, LogTail; public UpdateRecord Record;
        public event Action Changed;
        public void Fire() { var h = Changed; if (h != null) h(); }
        public Step Add(string text) { var s = new Step { Text = text }; Steps.Add(s); Fire(); return s; }
        public void Begin(Step s) { s.State = "running"; Fire(); }
        public void Ok(Step s, string detail) { s.State = "done"; s.Detail = detail; Fire(); }
        public bool Fail(Step s, string detail) { s.State = "failed"; s.Detail = detail; Failed = true; Fire(); return false; }
        public bool CanRollBack { get { return (Kind == "update" || Kind == "agent") && Record != null && Record.CanRollBack; } }
    }

    public class UpdatePlan
    {
        public ServiceDef Def; public ReleaseInfo Release; public Version From;
        public string LocalDir, Stamp, Error;
        public List<string> Names = new List<string>(), Replace = new List<string>(), Add = new List<string>(), KeepOnNas = new List<string>();
        public bool NasHasEnv;
        public bool IsAgent, Fresh, NasHasToken; public string NewToken;   // 1.1: installing / updating the Hallow NAS agent (Agent.cs)
        public string Incoming { get { return Def.NasDir + "/" + Allow.Ns + "/incoming-" + Stamp; } }
        public string Backup { get { return Def.NasDir + "/" + Allow.Ns + "/backup-" + Stamp; } }
    }
    public class RollbackPlan { public ServiceDef Def; public UpdateRecord Record; public List<string> Aside = new List<string>(), Restore = new List<string>(); public string Stamp, Error; }
    public class PhonePlan
    {
        public ServiceDef Def; public LocalPublish Local; public IAppTarget Target; public bool FolderMissing; public string NasVersion, Error;
        public List<string> Older = new List<string>();
    }

    public static class Jobs
    {
        public static Action<int> Sleep = Thread.Sleep;     // tests: no waiting
        public static int HealthTries = 20, HealthWaitMs = 3000;
        public static Func<DateTime> Now = () => DateTime.Now;
        public static string Stamp() { return Now().ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture); }

        // what a release's server folder may put on the NAS: never settings, secrets, data, tests or tooling
        public static bool Skip(string name)
        {
            if (Allow.Protected(name)) return true;
            var n = name.ToLowerInvariant();
            return n == "node_modules" || n == "test" || n == "tests" || n == "scripts" || n == ".git" || n == ".github" || n == "docs" || n.EndsWith(".tmp");
        }
        public static List<string> LsNames(string text)
        {
            return (text ?? "").Replace("\r", "").Split('\n').Select(x => x.Trim().TrimEnd('/')).Where(x => x.Length > 0 && x != "." && x != "..").ToList();
        }
        public static string Why(ProcResult r, SshClient ssh)
        {
            if (r.Refused) return r.Err;
            var t = SshClient.Classify(r); var e = SshClient.Explain(t, ssh.S.Port);
            if (e != null) return e;
            var lines = r.All.Replace("\r", "").Split('\n').Where(x => x.Trim().Length > 0).ToList();
            if (r.All.Contains("Permission denied")) return "The NAS said permission denied - your SSH account can't write there. " + Tail(r.All, 3);
            if (r.All.Contains("a password is required")) return "sudo asked for a password, which Hallow NAS never types. Run it in an SSH session yourself, or let your account run docker without sudo (README).";
            return lines.Count == 0 ? "It stopped with code " + r.Exit + "." : Tail(r.All, 4);
        }
        public static string Tail(string text, int n)
        {
            var l = (text ?? "").Replace("\r", "").Split('\n').Where(x => x.Trim().Length > 0).ToList();
            return string.Join("\n", l.Skip(Math.Max(0, l.Count - n)));
        }

        // ================================================================ updating a service
        public static UpdatePlan PrepareUpdate(Job j, SshClient ssh, IHttp http, ServiceDef d, ReleaseInfo rel, Version from)
        {
            var p = new UpdatePlan { Def = d, Release = rel, From = from, Stamp = Stamp() };
            var s1 = j.Add("Download " + d.Name + " " + Parse.Show(rel.Service) + " from its release page and check its SHA-256");
            var s2 = j.Add("Find its server folder");
            var s3 = j.Add("Read the service's folder on the NAS");
            j.Begin(s1);
            string err; var dir = Updater.FreshDir(d.Key); var zip = Updater.DownloadChecked(http, rel.Zip, dir, out err);
            if (zip == null) { p.Error = err; j.Fail(s1, err); return p; }
            j.Ok(s1, rel.Zip.Name + ", " + Fmt.Size(new FileInfo(zip).Length) + ", SHA-256 matches");
            j.Begin(s2);
            try
            {
                var x = Path.Combine(dir, "files"); ZipFile.ExtractToDirectory(zip, x);
                var full = Path.GetFullPath(x) + "\\";
                if (Directory.GetFiles(x, "*", SearchOption.AllDirectories).Any(f => !Path.GetFullPath(f).StartsWith(full, StringComparison.OrdinalIgnoreCase))) throw new InvalidDataException("bad paths in the zip");
                var cands = Directory.GetFiles(x, "docker-compose.yml", SearchOption.AllDirectories).Select(Path.GetDirectoryName)
                    .Where(dd => File.Exists(Path.Combine(dd, "Dockerfile")))
                    .OrderByDescending(dd => string.Equals(Path.GetFileName(dd), "server", StringComparison.OrdinalIgnoreCase)).ThenBy(dd => dd.Length).ToList();
                if (cands.Count == 0) { p.Error = "This release has no server folder (docker-compose.yml + Dockerfile)."; j.Fail(s2, p.Error); return p; }
                p.LocalDir = cands[0];
                var names = Directory.GetFileSystemEntries(p.LocalDir).Select(Path.GetFileName).Where(n => !Skip(n)).OrderBy(n => n, StringComparer.Ordinal).ToList();
                var bad = names.FirstOrDefault(n => !Regex.IsMatch(n, @"^[A-Za-z0-9._-]{1,100}$"));
                if (bad != null) { p.Error = "The release has a file name Hallow NAS won't copy: " + bad; j.Fail(s2, p.Error); return p; }
                p.Names = names;
                j.Ok(s2, string.Join(", ", names));
            }
            catch (Exception e) { p.Error = "The release zip couldn't be read: " + Crash.NoPaths(e.Message); j.Fail(s2, p.Error); return p; }
            j.Begin(s3);
            if (!Allow.ValidRoot(d.NasDir)) { p.Error = "The NAS folder for " + d.Name + " isn't set (Settings > Services)."; j.Fail(s3, p.Error); return p; }
            var r = ssh.Exec(Allow.Ls(d.NasDir), 30000);
            if (!r.Ok)
            {
                p.Error = r.All.Contains("No such file or directory") ? d.NasDir + " isn't on the NAS. Set " + d.Name + " up the first time by hand (its NAS-DEPLOY.md), then Hallow NAS can update it." : Why(r, ssh);
                j.Fail(s3, p.Error); return p;
            }
            var have = LsNames(r.Out);
            if (!have.Contains("docker-compose.yml")) { p.Error = d.NasDir + " has no docker-compose.yml - it doesn't look like " + d.Name + "'s folder."; j.Fail(s3, p.Error); return p; }
            p.Replace = p.Names.Where(have.Contains).ToList(); p.Add = p.Names.Where(n => !have.Contains(n)).ToList();
            p.KeepOnNas = have.Where(n => !p.Names.Contains(n) && n != Allow.Ns).ToList(); p.NasHasEnv = have.Contains(".env");
            j.Ok(s3, have.Count + " items there" + (p.NasHasEnv ? ", including .env (kept)" : ""));
            return p;
        }
        public static string PlanText(UpdatePlan p)
        {
            var d = p.Def; var sb = new StringBuilder();
            sb.Append(d.Name + " " + Parse.Show(p.From) + " → " + Parse.Show(p.Release.Service) + " (release " + p.Release.Tag + ", SHA-256 checked).\n\n");
            sb.Append("In " + d.NasDir + " on the NAS:\n");
            if (p.Replace.Count > 0) sb.Append("•  Replaces: " + string.Join(", ", p.Replace) + "\n");
            if (p.Add.Count > 0) sb.Append("•  Adds: " + string.Join(", ", p.Add) + "\n");
            var keep = new List<string>(p.KeepOnNas); if (!string.IsNullOrEmpty(d.Volume)) keep.Add("the data volume " + d.Volume);
            sb.Append("•  Leaves as they are: " + (keep.Count == 0 ? "everything else" : string.Join(", ", keep)) + "\n");
            sb.Append("•  Keeps the current files in " + Allow.Ns + "/backup-" + p.Stamp + " for Roll back\n");
            sb.Append("•  Then runs docker compose up -d --build and checks " + d.HealthPath + "\n\n");
            sb.Append(d.Name + " is offline for a moment while its container restarts. Nothing is deleted.");
            return sb.ToString();
        }
        public static bool RunUpdate(Job j, SshClient ssh, IHttp http, UpdateLog log, UpdatePlan p)
        {
            var d = p.Def; var D = d.NasDir; bool sudo = ssh.S.DockerSudo;
            var s1 = j.Add("Copy the new files to the NAS (" + Allow.Ns + "/incoming-" + p.Stamp + ")");
            var s2 = j.Add("Keep the current version as a backup and put the new one in place");
            var s3 = j.Add("Rebuild and restart it (docker compose up -d --build)");
            var s4 = j.Add("Check that it answers with " + Parse.Show(p.Release.Service));
            j.Begin(s1);
            var r = ssh.Exec(Allow.Mkdir(p.Incoming), 30000);
            if (r.Ok) r = ssh.Upload(p.Names.Select(n => Path.Combine(p.LocalDir, n)).ToList(), p.Incoming + "/", true, 30 * 60000);
            if (!r.Ok) return j.Fail(s1, Why(r, ssh) + "\nNothing in the service's folder was changed.");
            j.Ok(s1, Fmt.Count(p.Names.Count, "item") + " copied");
            j.Begin(s2);
            var rec = new UpdateRecord { Service = d.Key, Stamp = p.Stamp, From = Parse.Show(p.From), To = Parse.Show(p.Release.Service), Time = Now().ToString("s"), Result = "started", Names = new List<string>(p.Names), Backed = new List<string>(p.Replace) };
            var cmd = p.Replace.Count > 0 ? Allow.Mkdir(p.Backup) + " && " + Allow.Mv(p.Replace.Select(n => D + "/" + n), p.Backup + "/") + " && " : "";   // a first install has nothing to keep
            cmd += Allow.Mv(p.Names.Select(n => p.Incoming + "/" + n), D + "/") + " && " + Allow.Rmdir(p.Incoming);
            log.Add(rec); j.Record = rec;
            r = ssh.Exec(cmd, 120000);
            if (!r.Ok) { rec.Result = "failed"; log.Save(); return j.Fail(s2, Why(r, ssh) + "\nRoll back puts the previous files back."); }
            j.Ok(s2, p.Replace.Count > 0 ? "previous version in " + Allow.Ns + "/backup-" + p.Stamp : "in place (a first install - nothing to keep)");
            return Restart(j, ssh, http, d, s3, s4, p.Release.Service, rec, log, "ok");
        }
        // docker compose up -d --build, then the health check; the logs tail when something fails
        static bool Restart(Job j, SshClient ssh, IHttp http, ServiceDef d, Step s3, Step s4, Version expect, UpdateRecord rec, UpdateLog log, string okResult)
        {
            j.Begin(s3);
            var r = ssh.Exec(Allow.Compose(d.NasDir, ssh.S.DockerSudo), 30 * 60000);
            if (!r.Ok)
            {
                rec.Result = okResult == "ok" ? "failed" : rec.Result; log.Save();
                j.LogTail = Tail(r.All, 25); Logs(j, ssh, d);
                return j.Fail(s3, r.All.Contains("a password is required") ? Why(r, ssh) : "docker compose stopped with code " + r.Exit + " - the output is below.");
            }
            j.Ok(s3, "the container was rebuilt");
            j.Begin(s4);
            var urls = new[] { Health.LocalUrl(ssh.S, d), Health.PublicUrl(d) }.Where(u => u != null).ToList();
            if (urls.Count == 0) { j.Ok(s4, "no address to check (set the NAS address or the public address)"); rec.Result = okResult; log.Save(); return true; }
            HealthResult last = null;
            for (int i = 0; i < HealthTries; i++)
            {
                if (i > 0) Sleep(HealthWaitMs);
                last = Health.Check(http, urls[0]);
                if (last.Ok && (expect == null || Parse.Ver(last.Version) == null || Parse.Ver(last.Version) == expect)) break;
            }
            if (last == null || !last.Ok || expect != null && Parse.Ver(last.Version) != null && Parse.Ver(last.Version) != expect)
            {
                if (okResult == "ok") rec.Result = "failed"; log.Save();
                Logs(j, ssh, d);
                return j.Fail(s4, last != null && last.Ok ? "It answers, but with version " + last.Version + " instead of " + Parse.Show(expect) + "." : "It didn't answer at " + d.HealthPath + " (" + (last == null ? "no answer" : last.Error) + "). Its log is below.");
            }
            var extra = urls.Count > 1 ? Health.Check(http, urls[1]) : null;
            j.Ok(s4, "answers with " + (last.Version ?? "?") + (extra == null ? "" : extra.Ok ? ", also at its public address" : " - its public address didn't answer yet (tunnel?)"));
            rec.Result = okResult; log.Save();
            return true;
        }
        static void Logs(Job j, SshClient ssh, ServiceDef d)
        {
            if (string.IsNullOrEmpty(d.Container)) return;
            var r = ssh.Exec(Allow.Logs(d.Container, 60, ssh.S.DockerSudo), 60000);
            var t = Tail(r.All, 40);
            if (t.Length > 0) j.LogTail = (string.IsNullOrEmpty(j.LogTail) ? "" : j.LogTail + "\n\n") + "docker logs --tail 60 " + d.Container + ":\n" + t;
        }

        // ================================================================ rolling back
        public static RollbackPlan PrepareRollback(Job j, SshClient ssh, ServiceDef d, UpdateRecord rec)
        {
            var p = new RollbackPlan { Def = d, Record = rec, Stamp = Stamp() };
            var s = j.Add("Read the service's folder and its backup on the NAS");
            j.Begin(s);
            var backup = d.NasDir + "/" + Allow.Ns + "/backup-" + rec.Stamp;
            var r = ssh.Exec(Allow.Ls(d.NasDir), 30000);
            if (!r.Ok) { p.Error = Why(r, ssh); j.Fail(s, p.Error); return p; }
            var have = LsNames(r.Out);
            r = ssh.Exec(Allow.Ls(backup), 30000);
            if (!r.Ok) { p.Error = r.All.Contains("No such file") ? "The backup " + Allow.Ns + "/backup-" + rec.Stamp + " isn't on the NAS any more." : Why(r, ssh); j.Fail(s, p.Error); return p; }
            p.Restore = LsNames(r.Out).Where(n => !Allow.Protected(n)).ToList();
            if (p.Restore.Count == 0) { p.Error = "The backup is empty."; j.Fail(s, p.Error); return p; }
            p.Aside = rec.Names.Concat(p.Restore).Distinct().Where(have.Contains).Where(n => !Allow.Protected(n)).ToList();
            j.Ok(s, "backup of " + rec.From + " found (" + Fmt.Count(p.Restore.Count, "item") + ")");
            return p;
        }
        public static string RollbackText(RollbackPlan p)
        {
            var d = p.Def; var sb = new StringBuilder();
            sb.Append("Puts " + d.Name + " " + p.Record.From + " back (it's running " + p.Record.To + " now).\n\nIn " + d.NasDir + " on the NAS:\n");
            if (p.Aside.Count > 0) sb.Append("•  Moves aside into " + Allow.Ns + "/undone-" + p.Stamp + ": " + string.Join(", ", p.Aside) + "\n");
            sb.Append("•  Puts back from " + Allow.Ns + "/backup-" + p.Record.Stamp + ": " + string.Join(", ", p.Restore) + "\n");
            sb.Append("•  Leaves .env, the data and everything else as they are\n");
            sb.Append("•  Then runs docker compose up -d --build and checks " + d.HealthPath + "\n\nNothing is deleted.");
            return sb.ToString();
        }
        public static bool RunRollback(Job j, SshClient ssh, IHttp http, UpdateLog log, RollbackPlan p)
        {
            var d = p.Def; var D = d.NasDir; var backup = D + "/" + Allow.Ns + "/backup-" + p.Record.Stamp; var undone = D + "/" + Allow.Ns + "/undone-" + p.Stamp;
            var s1 = j.Add("Move " + p.Record.To + " aside and put " + p.Record.From + " back");
            var s2 = j.Add("Rebuild and restart it (docker compose up -d --build)");
            var s3 = j.Add("Check that it answers with " + p.Record.From);
            j.Begin(s1);
            var cmd = Allow.Mkdir(undone);
            if (p.Aside.Count > 0) cmd += " && " + Allow.Mv(p.Aside.Select(n => D + "/" + n), undone + "/");
            cmd += " && " + Allow.Mv(p.Restore.Select(n => backup + "/" + n), D + "/") + " && " + Allow.Rmdir(backup);
            var r = ssh.Exec(cmd, 120000);
            if (!r.Ok) return j.Fail(s1, Why(r, ssh));
            p.Record.Result = "rolled back"; log.Save(); j.Record = p.Record;
            j.Ok(s1, p.Record.To + " is kept in " + Allow.Ns + "/undone-" + p.Stamp);
            return Restart(j, ssh, http, d, s2, s3, Parse.Ver(p.Record.From), p.Record, log, "rolled back");
        }

        // ================================================================ a phone-app folder
        public static PhonePlan PreparePhone(Job j, IAppTarget target, ServiceDef d)
        {
            var p = new PhonePlan { Def = d, Target = target };
            var s1 = j.Add("Check the published copy on this PC (size and SHA-256 against its latest.json)");
            var s2 = j.Add("Read the phone-app folder on the NAS");
            j.Begin(s1);
            p.Local = Phone.ReadLocal(d.AppStaging, d.ApkPrefix, true);
            if (p.Local.Problem != null) { p.Error = p.Local.Problem; j.Fail(s1, p.Error); return p; }
            j.Ok(s1, p.Local.File + ", " + Fmt.Size(p.Local.Size));
            j.Begin(s2);
            bool missing; string err; var names = target.List(out missing, out err);
            if (names == null) { p.Error = err; j.Fail(s2, err); return p; }
            p.FolderMissing = missing;
            if (!missing) { var lj = target.LatestJson(); p.NasVersion = lj == null ? null : Parse.JsonString(lj, "version"); }
            p.Older = names.Where(n => Allow.Apk.IsMatch(n) && n.StartsWith(d.ApkPrefix, StringComparison.Ordinal) && n != p.Local.File).OrderBy(n => n, StringComparer.Ordinal).ToList();
            j.Ok(s2, missing ? "the folder isn't there yet - it will be made" : "has " + (p.NasVersion == null ? "no latest.json" : "version " + p.NasVersion));
            return p;
        }
        public static string PhoneText(PhonePlan p)
        {
            var sb = new StringBuilder();
            sb.Append(p.Def.AppName + " " + (p.NasVersion ?? "(none)") + " → " + p.Local.Version + " for phones that update from the NAS.\n\nIn " + p.Target.Where + ":\n");
            if (p.FolderMissing) sb.Append("•  Makes the folder\n");
            sb.Append("•  Copies " + p.Local.File + " (" + Fmt.Size(p.Local.Size) + "), then latest.json - last, so a phone never sees it without its APK\n");
            if (p.Older.Count > 0) sb.Append("•  Permanently removes the older " + (p.Older.Count == 1 ? "APK" : "APKs") + ": " + string.Join(", ", p.Older) + " (phones only use the newest; your published copy on this PC stays)\n");
            sb.Append("•  Touches nothing else in that folder");
            return sb.ToString();
        }
        public static bool RunPhone(Job j, PhonePlan p)
        {
            var t = p.Target;
            var s1 = j.Add("Copy " + p.Local.File); var s2 = j.Add("Copy latest.json"); Step s3 = p.Older.Count > 0 ? j.Add("Remove the older " + (p.Older.Count == 1 ? "APK" : "APKs")) : null;
            j.Begin(s1);
            if (p.FolderMissing) { var e0 = t.MakeDir(); if (e0 != null) return j.Fail(s1, e0); }
            var e = t.Put(p.Local.Path, p.Local.File); if (e != null) return j.Fail(s1, e + "\nlatest.json wasn't changed, so phones keep the version they have.");
            j.Ok(s1, Fmt.Size(p.Local.Size));
            j.Begin(s2);
            e = t.Put(Path.Combine(p.Def.AppStaging, "latest.json"), "latest.json"); if (e != null) return j.Fail(s2, e);
            j.Ok(s2, "phones now see " + p.Local.Version);
            if (s3 != null)
            {
                j.Begin(s3);
                foreach (var o in p.Older) { e = t.Remove(o); if (e != null) return j.Fail(s3, o + ": " + e); }
                j.Ok(s3, string.Join(", ", p.Older));
            }
            return true;
        }
    }
}
