// Hallow NAS - every command it ever sends to the NAS, and the allow-list that checks each one before ssh starts.
// The builders below make the commands; Allow.Check reads the finished text again on its own (it doesn't trust the builders), so a
// bug or a strange setting can't slip anything else through. The rules:
//   - only these commands: the read-only health probe, smartctl (through "sudo -n" - never a password), ls, cat latest.json,
//     mkdir -p, mv, rmdir (empty folders only), rm -f of ONE older phone-app APK, docker compose up -d --build (after cd into a
//     service folder), docker logs, docker volume inspect. No rm -r / rm -rf, no pipes, redirects (other than 2>&1), ; or $( ).
//   - every path is a plain absolute path in single quotes (letters, digits, . _ - @ + /, no ..) INSIDE one of the folders set in
//     Settings (each service's NAS folder and phone-app folder - at least three levels deep, never / or /volume1 itself)
//   - never a move of .env, deploy.env, *.env, data, the phone-app folder or Hallow NAS's own .hallow-nas folder; a move never
//     lands ON one of those names either, so .env files and data volumes are never overwritten
//   - 1.1: the Hallow NAS agent's folder (Settings > Phone access) is one more service folder; nothing else is added
//   - 1.2: removing an old copy Hallow NAS itself made: "rm -rf -- '<service folder>/.hallow-nas/<backup|undone|incoming>-<time>'" -
//     the ONE recursive delete, alone (never chained), only exactly two levels below a service folder, only those names; and its size
//     ("du -sk --" the same paths, read only). Nothing else can be removed.
//   - 1.4: <service folder>/android-app (Places14.cs) is one more phone-app folder; "cat" of a service folder's
//     docker-compose.override.yml (read only); "cp -- '<phone-app folder>/<latest.json|APK>' '<another phone-app folder>/.hallow-upload-<same>'"
//     (one file, no -r) for moving the phone app into android-app. The override itself arrives like an update: scp into
//     .hallow-nas/incoming-<time>/, then mv into the service folder (and aside into .hallow-nas/undone-<time> to undo it).
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace HallowNAS
{
    public class AllowContext
    {
        public List<string> Roots = new List<string>();       // service folders and phone-app folders
        public List<string> ServiceDirs = new List<string>(); // only these can be "cd"-ed into for docker compose
        public List<string> AppDirs = new List<string>();     // only here: cat latest.json, rm -f one APK, rename onto latest.json / an APK
        public List<string> Containers = new List<string>(), Volumes = new List<string>();
        public bool DockerSudo, SmartSudo;
    }

    public static class Allow
    {
        public const string Ns = ".hallow-nas";   // Hallow NAS's own folder inside each service folder (incoming / backup / undone copies)
        static readonly Regex SafePath = new Regex(@"^/[A-Za-z0-9._@+/-]+$");
        static readonly Regex SafeName = new Regex(@"^[A-Za-z0-9._-]{1,100}$");
        public static readonly Regex Apk = new Regex(@"^Hallow[A-Za-z]{1,30}-\d{1,4}(\.\d{1,4}){1,2}\.apk$");
        static readonly Regex Container = new Regex(@"^[a-z0-9][a-z0-9_.-]{0,62}$");

        // a folder that may be set as a service / app folder: absolute, safe characters, at least three levels, no . or ..
        public static bool ValidRoot(string p)
        {
            if (string.IsNullOrEmpty(p) || !SafePath.IsMatch(p) || p.EndsWith("/")) return false;
            var seg = p.Split('/').Skip(1).ToList();
            if (seg.Count < 3 || seg.Any(s => s.Length == 0 || s == "." || s == "..")) return false;
            return true;
        }
        // never copied, moved onto or removed: settings, secrets and data
        public static bool Protected(string name)
        {
            if (string.IsNullOrEmpty(name)) return true;
            var n = name.ToLowerInvariant();
            return n == ".env" || n.EndsWith(".env") || n == "deploy.env" || n == "data" || n == "_data" || n == "android-app" || n == "app" || n == Ns || n == ".ssh";
        }
        public static AllowContext Context(NasSettings s)
        {
            var c = new AllowContext { DockerSudo = s.DockerSudo, SmartSudo = s.SmartSudo };
            foreach (var x in s.Services.Where(v => v.Enabled))
            {
                if (ValidRoot(x.NasDir)) { c.Roots.Add(x.NasDir); c.ServiceDirs.Add(x.NasDir); }
                if (!string.IsNullOrEmpty(x.AppFolder) && x.AppFolder.StartsWith("/") && ValidRoot(x.AppFolder)) { c.Roots.Add(x.AppFolder); c.AppDirs.Add(x.AppFolder); }
                // 1.4: the android-app folder next to the service's docker-compose.yml (Places14.cs) is a phone-app folder too
                var md = Places14.MountDir(x);
                if (md != null && !c.AppDirs.Contains(md)) { c.Roots.Add(md); c.AppDirs.Add(md); }
                if (!string.IsNullOrEmpty(x.Container) && Container.IsMatch(x.Container)) c.Containers.Add(x.Container);
                if (!string.IsNullOrEmpty(x.Volume) && Container.IsMatch(x.Volume)) c.Volumes.Add(x.Volume);
            }
            // 1.1: the Hallow NAS agent's folder - installed and updated the same way (ls / mkdir / mv / docker compose / its log)
            var ag = s.AgentService();
            if (s.AgentEnabled && ValidRoot(ag.NasDir) && !c.Roots.Contains(ag.NasDir)) { c.Roots.Add(ag.NasDir); c.ServiceDirs.Add(ag.NasDir); c.Containers.Add(ag.Container); }
            return c;
        }
        static bool Under(string p, string root) { return p == root || p.StartsWith(root + "/"); }
        static string RootOf(string p, AllowContext c) { return c.Roots.Where(r => Under(p, r)).OrderByDescending(r => r.Length).FirstOrDefault(); }
        static bool CleanPath(string p) { return p != null && SafePath.IsMatch(p.TrimEnd('/').Length == 0 ? "x" : p) && !p.Split('/').Any(s => s == "." || s == "..") && !p.Contains("//"); }
        static string Last(string p) { var t = p.TrimEnd('/'); return t.Substring(t.LastIndexOf('/') + 1); }
        // the path's parts below its root (e.g. ".hallow-nas", "backup-x", "server.js")
        static string[] Below(string p, string root) { var rest = p.TrimEnd('/').Substring(root.Length).Trim('/'); return rest.Length == 0 ? new string[0] : rest.Split('/'); }

        public static string Probe(bool dockerSudo)
        {
            return "echo '##df'; df -kP 2>/dev/null; echo '##uptime'; cat /proc/uptime; echo '##load'; cat /proc/loadavg; echo '##cpu'; nproc; " +
                "echo '##mem'; grep -E '^(MemTotal|MemAvailable):' /proc/meminfo; echo '##temp'; cat /sys/class/thermal/thermal_zone*/temp /sys/class/hwmon/hwmon*/temp1_input 2>/dev/null; " +
                "echo '##docker'; " + (dockerSudo ? "sudo -n docker" : "docker") + " ps -a --format '{{.Names}}|{{.State}}|{{.Status}}|{{.Image}}|{{.RunningFor}}' 2>&1; echo '##end'";
        }

        // null = allowed; else why not
        public static string Check(string cmd, AllowContext c)
        {
            if (string.IsNullOrEmpty(cmd)) return "empty command";
            if (cmd == Probe(c.DockerSudo)) return null;   // the fixed read-only health probe, exactly as written above
            if (cmd.IndexOfAny(new[] { '\n', '\r', ';', '|', '`', '$', '<', '\\', '*', '?', '"' }) >= 0) return "characters that could chain or hide commands";
            var rm = Regex.Match(cmd, @"^rm -rf -- '([^']+)'$");   // 1.2: an old copy in .hallow-nas - checked before the recursive-delete rule
            if (rm.Success) return OldCopy(rm.Groups[1].Value, c);
            if (Regex.IsMatch(cmd, @"\brm\s+(-[a-zA-Z]*[rR]|--recursive)", RegexOptions.IgnoreCase)) return "recursive delete";
            var stripped = cmd.Replace(" 2>&1", " ").Replace(" && ", " ");
            if (stripped.Contains("&") || stripped.Contains(">")) return "a redirect or background command";
            var parts = Regex.Split(cmd, " && ");
            string cdInto = null;
            for (int i = 0; i < parts.Length; i++)
            {
                var part = parts[i];
                var why = Part(part, c, cdInto, i == parts.Length - 1);
                if (why != null) return why;
                var m = Regex.Match(part, "^cd -- '([^']+)'$");
                cdInto = m.Success ? m.Groups[1].Value : null;
            }
            if (cdInto != null) return "cd with nothing after it";
            return null;
        }
        static readonly string DockerPre = @"^(sudo -n )?docker ";
        static string Part(string part, AllowContext c, string cdInto, bool last)
        {
            Match m;
            if (part == (c.SmartSudo ? "sudo -n " : "") + "smartctl --scan 2>&1") return null;
            m = Regex.Match(part, @"^(sudo -n )?smartctl -H -A -i( -d (sat|nvme|scsi|ata|auto))? (/dev/(sd[a-z]{1,2}|nvme\d{1,2}(n\d{1,2})?|sata\d{1,2}|sg\d{1,2})) 2>&1$");
            if (m.Success) return (m.Groups[1].Success != c.SmartSudo) ? "smartctl must match the sudo setting" : null;
            m = Regex.Match(part, @"^du -sk -- '([^']+)' 2>&1$");
            if (m.Success) return OldCopy(m.Groups[1].Value, c);
            m = Regex.Match(part, @"^ls -1Ap -- '([^']+)' 2>&1$");
            if (m.Success) return InRoot(m.Groups[1].Value, c, false);
            m = Regex.Match(part, @"^cat -- '([^']+)'( 2>&1)?$");
            if (m.Success)
            {
                var p = m.Groups[1].Value; var w = InRoot(p, c, true); if (w != null) return w; var parent = p.Substring(0, p.LastIndexOf('/'));
                if (Last(p) == Places14.Override && c.ServiceDirs.Contains(parent)) return null;   // 1.4: a service's docker-compose.override.yml (read only)
                if (Last(p) != "latest.json" || !c.AppDirs.Contains(parent)) return "cat is only for a phone-app folder's latest.json or a service's " + Places14.Override; return null;
            }
            // 1.4: one file copied from one phone-app folder to another (moving to android-app): only latest.json or an APK, and only onto
            // the other folder's .hallow-upload-<the same name> (then renamed like an upload) - never -r, never onto anything else
            m = Regex.Match(part, @"^cp -- '([^']+)' '([^']+)'$");
            if (m.Success)
            {
                var src = m.Groups[1].Value; var dst = m.Groups[2].Value;
                var w = InRoot(src, c, true) ?? InRoot(dst, c, true); if (w != null) return w;
                var sd = src.Substring(0, src.LastIndexOf('/')); var dd = dst.Substring(0, dst.LastIndexOf('/')); var n = Last(src);
                if (!c.AppDirs.Contains(sd) || !c.AppDirs.Contains(dd) || sd == dd) return "cp is only from one phone-app folder to another";
                if (!(n == "latest.json" || Apk.IsMatch(n)) || Last(dst) != ".hallow-upload-" + n) return "cp is only of latest.json or an APK, onto .hallow-upload-<the same name>";
                return null;
            }
            m = Regex.Match(part, @"^mkdir -p -- '([^']+)'$");
            if (m.Success) { var p = m.Groups[1].Value; var w = InRoot(p, c, false); if (w != null) return w; return null; }
            m = Regex.Match(part, @"^rmdir -- '([^']+)'$");
            if (m.Success)
            {
                var p = m.Groups[1].Value; var w = InRoot(p, c, true); if (w != null) return w;
                var b = Below(p, RootOf(p, c)); if (b.Length != 2 || b[0] != Ns) return "rmdir only inside " + Ns; return null;
            }
            m = Regex.Match(part, @"^rm -f -- '([^']+)'$");
            if (m.Success)
            {
                var p = m.Groups[1].Value; var w = InRoot(p, c, true); if (w != null) return w;
                var dir = p.Substring(0, p.LastIndexOf('/'));
                if (!c.AppDirs.Contains(dir) || !Apk.IsMatch(Last(p))) return "rm -f is only for one older phone-app APK in a phone-app folder";
                return null;
            }
            m = Regex.Match(part, @"^mv -- ('[^']+'( '[^']+')+)$");
            if (m.Success) return Move(Regex.Matches(m.Groups[1].Value, "'([^']+)'").Cast<Match>().Select(x => x.Groups[1].Value).ToList(), c);
            m = Regex.Match(part, "^cd -- '([^']+)'$");
            if (m.Success) { if (last) return "cd with nothing after it"; return c.ServiceDirs.Contains(m.Groups[1].Value) ? null : "cd only into a service folder"; }
            m = Regex.Match(part, DockerPre + @"compose up -d --build 2>&1$");
            if (m.Success) { if (cdInto == null) return "docker compose only right after cd into a service folder"; return m.Groups[1].Success != c.DockerSudo ? "docker must match the sudo setting" : null; }
            m = Regex.Match(part, DockerPre + @"logs --tail (\d{1,3}) -- '([^']+)' 2>&1$");
            if (m.Success) { if (m.Groups[1].Success != c.DockerSudo) return "docker must match the sudo setting"; return c.Containers.Contains(m.Groups[3].Value) ? null : "logs only for a Hallow service's container"; }
            m = Regex.Match(part, DockerPre + @"volume inspect --format '\{\{ \.Mountpoint \}\}' -- '([^']+)'$");
            if (m.Success) { if (m.Groups[1].Success != c.DockerSudo) return "docker must match the sudo setting"; return c.Volumes.Contains(m.Groups[2].Value) ? null : "only a Hallow service's volume"; }
            return "not on the allow-list: " + (part.Length > 60 ? part.Substring(0, 60) + "..." : part);
        }
        // 1.2: <service folder>/.hallow-nas/<backup|undone|incoming>-<yyyyMMdd>-<HHmmss>, nothing else
        public static readonly Regex OldName = new Regex(@"^(backup|undone|incoming)-\d{8}-\d{6}$");
        public static string OldCopy(string p, AllowContext c)
        {
            var w = InRoot(p, c, true); if (w != null) return w;
            if (p.EndsWith("/")) return "an old copy is named without a trailing /";
            var root = RootOf(p, c); if (!c.ServiceDirs.Contains(root)) return "old copies are only in a service folder's " + Ns;
            var b = Below(p, root);
            if (b.Length != 2 || b[0] != Ns || !OldName.IsMatch(b[1])) return "only " + Ns + "/backup-, undone- or incoming-<time> can be removed";
            return null;
        }
        static string InRoot(string p, AllowContext c, bool strictlyBelow)
        {
            if (!CleanPath(p)) return "not a plain absolute path";
            var r = RootOf(p, c); if (r == null) return "outside the folders set in Settings";
            if (strictlyBelow && p.TrimEnd('/') == r) return "the folder itself";
            return null;
        }
        // mv -- src... dest : all inside ONE root; nothing protected moves; a destination folder ends with "/", else one file renamed onto
        // latest.json / an APK (phone-app folder) or within .hallow-nas
        static string Move(List<string> paths, AllowContext c)
        {
            var dest = paths.Last(); var src = paths.Take(paths.Count - 1).ToList();
            foreach (var p in paths) { var w = InRoot(p, c, p != dest); if (w != null) return w; }
            var root = RootOf(dest, c);
            if (src.Any(p => RootOf(p, c) != root)) return "a move between different folders";
            foreach (var p in src)
            {
                var b = Below(p, root);
                if (b.Length == 0) return "the folder itself";
                if (Protected(b[0]) && b[0] != Ns) return b[0] + " is never moved";
                if (b[0] == Ns && b.Length < 3) return Ns + " itself is never moved";
                if (Protected(Last(p))) return Last(p) + " is never moved";
            }
            var db = Below(dest, root);
            if (db.Length > 0 && Protected(db[0]) && db[0] != Ns) return "nothing is moved into " + db[0];
            if (dest.EndsWith("/"))
            {
                if (db.Length > 2) return "too deep";
                if (db.Length == 1 || db.Length == 2 && db[0] != Ns) return "only into the folder itself or " + Ns + "/<one folder>";
                return null;
            }
            if (src.Count != 1) return "several files onto one name";
            var name = Last(dest);
            if (Protected(name)) return name + " is never overwritten";
            var ddir = dest.Substring(0, dest.LastIndexOf('/'));
            if (c.AppDirs.Contains(ddir) && (name == "latest.json" || Apk.IsMatch(name))) return null;
            return "a rename is only onto a phone-app folder's latest.json or APK";
        }

        // scp targets: a service's .hallow-nas/incoming-<stamp>/ folder, or one .hallow-upload-<name> file in a phone-app folder
        public static string CheckUpload(string target, AllowContext c)
        {
            if (string.IsNullOrEmpty(target)) return "no target";
            var w = InRoot(target, c, true); if (w != null) return w;
            var root = RootOf(target, c); var b = Below(target, root);
            if (c.ServiceDirs.Contains(root) && target.EndsWith("/") && b.Length == 2 && b[0] == Ns && Regex.IsMatch(b[1], @"^incoming-\d{8}-\d{6}$")) return null;
            if (c.AppDirs.Contains(root) && b.Length == 1 && (b[0] == ".hallow-upload-latest.json" || b[0].StartsWith(".hallow-upload-") && Apk.IsMatch(b[0].Substring(15)))) return null;
            return "uploads go only into " + Ns + "/incoming-<time>/ or a phone-app folder's .hallow-upload-<file>";
        }

        // ================================================================ the builders
        public static string Q(string p) { return "'" + p + "'"; }
        public static string D(AllowContext c) { return c.DockerSudo ? "sudo -n docker" : "docker"; }
        public static string Ls(string dir) { return "ls -1Ap -- " + Q(dir) + " 2>&1"; }
        public static string Mkdir(string dir) { return "mkdir -p -- " + Q(dir); }
        public static string Mv(IEnumerable<string> src, string dest) { return "mv -- " + string.Join(" ", src.Select(Q)) + " " + Q(dest); }
        public static string Rmdir(string dir) { return "rmdir -- " + Q(dir); }
        public static string Compose(string dir, bool sudo) { return "cd -- " + Q(dir) + " && " + (sudo ? "sudo -n docker" : "docker") + " compose up -d --build 2>&1"; }
        public static string Logs(string container, int n, bool sudo) { return (sudo ? "sudo -n docker" : "docker") + " logs --tail " + Math.Max(1, Math.Min(500, n)) + " -- " + Q(container) + " 2>&1"; }
        public static string VolumeDir(string volume, bool sudo) { return (sudo ? "sudo -n docker" : "docker") + " volume inspect --format '{{ .Mountpoint }}' -- " + Q(volume); }
        public static string CatLatest(string appDir) { return "cat -- " + Q(appDir + "/latest.json") + " 2>&1"; }
        public static string Du(string path) { return "du -sk -- " + Q(path) + " 2>&1"; }
        public static string RmOld(string path) { return "rm -rf -- " + Q(path); }
        public static string RmApk(string appDir, string apk) { return "rm -f -- " + Q(appDir + "/" + apk); }
        public static string Cp(string fromDir, string name, string toDir) { return "cp -- " + Q(fromDir + "/" + name) + " " + Q(toDir + "/.hallow-upload-" + name); }   // 1.4
        public static string CatOverride(string serviceDir) { return "cat -- " + Q(serviceDir + "/" + Places14.Override) + " 2>&1"; }   // 1.4
        public static string SmartScan(bool sudo) { return (sudo ? "sudo -n " : "") + "smartctl --scan 2>&1"; }
        public static string SmartDev(string dev, string type, bool sudo) { return (sudo ? "sudo -n " : "") + "smartctl -H -A -i" + (string.IsNullOrEmpty(type) ? "" : " -d " + type) + " " + dev + " 2>&1"; }
    }
}
