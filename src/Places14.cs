// Hallow NAS 1.4 - Hallow Places' phone-app folder next to its docker-compose.yml, like the Assist relay's android-app.
// Until now Places served Hallow Places for Android's updates (latest.json + the APK) from <its data volume>/app, which belongs to
// root on UGOS - so Hallow NAS (which never uses sudo) often couldn't write there. Places' server already reads APP_DIR; this gives
// it one: Hallow NAS writes a docker-compose.override.yml next to docker-compose.yml that mounts ./android-app read-only at
// /app-updates and sets APP_DIR=/app-updates. Docker Compose reads that file on its own, a Hallow Places update replaces
// docker-compose.yml but leaves it alone (Jobs.PrepareUpdate only touches the release's own names), and so does Places' own
// deploy script (it unpacks the release's files over the folder). No change to Hallow Places is needed.
// Moving an existing install (one click, its dialog first):
//   1. android-app is made and filled: from the published copy on this PC (size + SHA-256 checked), else copied once from the
//      current folder in the data volume (cp of latest.json + its APK, APK first), unless android-app already has that version;
//   2. the override arrives like an update (scp into .hallow-nas/incoming-<time>/, then mv in) - never over an override that is
//      already there: one Hallow NAS didn't write is left alone and the dialog / README say which lines to add by hand;
//   3. docker compose up -d --build, /healthz, then /app/latest.json must answer the version now in android-app;
//   4. only then Settings switch to android-app. The old folder in the data volume is left exactly as it was (shown as "kept").
//      When the check fails, the override goes aside into .hallow-nas/undone-<time> and Places restarts on the old folder.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace HallowNAS
{
    // what Hallow NAS saw of a service's own phone-app folder setup (read only, on each check)
    public class MountState
    {
        public string Problem;                 // the service folder couldn't be read
        public bool HasCompose, HasFolder, HasOverride;
        public string OverrideKind;            // null = no override; "ours" (Hallow NAS wrote it), "lines" (yours, with the lines), "other"
        public bool ServedChecked; public string Served;   // what the service answers at /app/latest.json (null = no release there)
        public bool Mounted { get { return OverrideKind == "ours" || OverrideKind == "lines"; } }
    }
    public class MountView { public string Text; public bool Offer, Warn; public string Button; }

    public class MountPlan
    {
        public ServiceDef Def; public string Stamp, NewDir, OldDir, Error;
        public string Source;                  // "pc" (the published copy), "nas" (copied from the old folder), "there" (android-app has it)
        public LocalPublish Local; public string OldVersion, OldFile, OldNote, NewVersion, Version, File;
        public bool NeedDir, WriteOverride, OverrideThere;
        public bool Switched;                  // Settings now point at android-app
        public string Incoming { get { return Def.NasDir + "/" + Allow.Ns + "/incoming-" + Stamp; } }
        public string Undone { get { return Def.NasDir + "/" + Allow.Ns + "/undone-" + Stamp; } }
    }

    public static class Places14
    {
        public const string Override = "docker-compose.override.yml", InContainer = "/app-updates", Marker = "hallow-nas: android-app";

        public static string MountDir(ServiceDef d)
        {
            if (d == null || string.IsNullOrEmpty(d.AppMount) || !System.Text.RegularExpressions.Regex.IsMatch(d.AppMount, @"^[a-z0-9][a-z0-9_-]{0,40}$")) return null;
            var nd = (d.NasDir ?? "").Trim().TrimEnd('/');
            return Allow.ValidRoot(nd) ? nd + "/" + d.AppMount : null;
        }
        public static bool InUse(ServiceDef d) { var m = MountDir(d); return m != null && (d.AppFolder ?? "").Trim().TrimEnd('/') == m; }

        // the file Hallow NAS writes (LF line endings; the service name is the container's, as in Places' docker-compose.yml)
        public static string OverrideText(ServiceDef d)
        {
            var lines = new[] {
                "# " + Marker + " - written by Hallow NAS " + Program.Version + ". Docker Compose reads this file together with docker-compose.yml.",
                "# " + d.Name + " serves " + d.AppName + "'s updates (/app/latest.json and the APK) from the " + d.AppMount + " folder",
                "# next to this file instead of its data volume, so Hallow NAS can put new versions there without root. An update of",
                "# " + d.Name + " replaces docker-compose.yml but leaves this file alone. To go back: move this file away, then docker compose up -d.",
                "services:",
                "  " + d.Container + ":",
                "    environment:",
                "      APP_DIR: \"" + InContainer + "\"",
                "    volumes:",
                "      - ./" + d.AppMount + ":" + InContainer + ":ro",
                "" };
            return string.Join("\n", lines);
        }
        // the two lines to add by hand to an override of your own (README: Hallow Places' phone-app folder)
        public static string ByHand(ServiceDef d)
        {
            return "services:\n  " + d.Container + ":\n    environment:\n      APP_DIR: \"" + InContainer + "\"\n    volumes:\n      - ./" + d.AppMount + ":" + InContainer + ":ro";
        }
        public static string Kind(string text, ServiceDef d)
        {
            if (text == null) return null;
            var t = text.Replace("\r", "");
            var has = t.Split('\n').Any(l => l.Trim().TrimStart('-').Trim().Trim('"', '\'') == "./" + d.AppMount + ":" + InContainer + ":ro" || l.Trim().TrimStart('-').Trim().Trim('"', '\'') == "./" + d.AppMount + ":" + InContainer)
                && System.Text.RegularExpressions.Regex.IsMatch(t, @"APP_DIR\s*[:=]\s*[""']?" + System.Text.RegularExpressions.Regex.Escape(InContainer) + @"[""']?\s*$", System.Text.RegularExpressions.RegexOptions.Multiline);
            if (!has) return "other";
            return t.Contains(Marker) ? "ours" : "lines";
        }
        public static string ServedUrl(NasSettings s, ServiceDef d)
        {
            var h = Health.LocalUrl(s, d); if (h == null) return null;
            return h.Substring(0, h.Length - (d.HealthPath ?? "").Length) + "/app/latest.json";
        }
        // what the service itself serves at /app/latest.json: its version, or null (no release there / no answer)
        public static string Served(IHttp http, NasSettings s, ServiceDef d, out bool answered)
        {
            answered = false; var u = ServedUrl(s, d); if (u == null) return null;
            int st; var body = http.Get(u, "application/json", 6000, out st);
            answered = st > 0;
            if (st != 200 || body == null) return null;
            return Parse.JsonString(body, "version");
        }

        public static MountState Read(SshClient ssh, IHttp http, NasSettings s, ServiceDef d)
        {
            if (MountDir(d) == null) return null;
            var m = new MountState();
            var r = ssh.Exec(Allow.Ls(d.NasDir), 30000);
            if (!r.Ok) { if (!r.All.Contains("No such file or directory")) m.Problem = Jobs.Why(r, ssh); return m; }
            var names = Jobs.LsNames(r.Out);
            m.HasCompose = names.Contains("docker-compose.yml"); m.HasFolder = names.Contains(d.AppMount); m.HasOverride = names.Contains(Override);
            if (m.HasOverride) { var c = ssh.Exec(Allow.CatOverride(d.NasDir), 30000); m.OverrideKind = c.Ok ? Kind(c.Out, d) : "other"; }
            bool ans; m.Served = Served(http, s, d, out ans); m.ServedChecked = ans;
            return m;
        }

        // the status line on Services > Phone-app update folders
        public static MountView View(ServiceDef d, MountState m)
        {
            if (m == null || MountDir(d) == null) return null;
            if (m.Problem != null) return new MountView { Text = "Its folder on the NAS couldn't be read: " + m.Problem, Warn = true };
            if (!m.HasCompose) return null;   // not set up there yet: the Services card says so
            var served = m.ServedChecked ? (m.Served != null ? d.Name + " serves " + m.Served + " at /app/latest.json." : d.Name + " serves no app release yet.") : "";
            if (m.OverrideKind == "other")
                return new MountView { Warn = true, Text = "Folder: your own " + Override + " is next to docker-compose.yml, so Hallow NAS doesn't write one. To use " + d.AppMount + ", add its lines by hand (README: Hallow Places' phone-app folder), then docker compose up -d." };
            if (m.Mounted && InUse(d))
            {
                var t = "Folder: " + d.AppMount + " next to its docker-compose.yml, read-only in the container at " + InContainer + " - no root needed. " + served;
                if (!string.IsNullOrWhiteSpace(d.OldAppFolder) && d.OldAppFolder != d.AppFolder) t += "\nThe old folder in its data volume isn't used any more and was left as it was (" + d.OldAppFolder + "); removing it needs root, and keeping it does no harm.";
                return new MountView { Text = t.Trim() };
            }
            if (m.Mounted)
                return new MountView { Offer = true, Button = "Use " + d.AppMount, Text = "Folder: " + d.Name + " reads " + d.AppMount + " (" + Override + "), but Settings point at another folder. " + served };
            return new MountView { Offer = true, Button = "Set up " + d.AppMount, Text = "Folder: inside its data volume, which belongs to root - copying there may be refused. Set up " + d.AppMount + " gives " + d.Name + " a folder next to its docker-compose.yml that Hallow NAS can write. " + served };
        }

        // ================================================================ moving to android-app (prepare: read only)
        public static MountPlan Prepare(Job j, SshClient ssh, ServiceDef d)
        {
            var p = new MountPlan { Def = d, Stamp = Jobs.Stamp(), NewDir = MountDir(d) };
            var s1 = j.Add("Read the service's folder on the NAS");
            var s2 = j.Add("Choose what goes into " + d.AppMount);
            j.Begin(s1);
            if (p.NewDir == null) { p.Error = "The NAS folder for " + d.Name + " isn't set (Settings > Services)."; j.Fail(s1, p.Error); return p; }
            var r = ssh.Exec(Allow.Ls(d.NasDir), 30000);
            if (!r.Ok) { p.Error = r.All.Contains("No such file or directory") ? d.NasDir + " isn't on the NAS." : Jobs.Why(r, ssh); j.Fail(s1, p.Error); return p; }
            var have = Jobs.LsNames(r.Out);
            if (!have.Contains("docker-compose.yml")) { p.Error = d.NasDir + " has no docker-compose.yml - it doesn't look like " + d.Name + "'s folder."; j.Fail(s1, p.Error); return p; }
            if (have.Contains(Override))
            {
                var c = ssh.Exec(Allow.CatOverride(d.NasDir), 30000);
                var k = c.Ok ? Kind(c.Out, d) : "other";
                if (k == "other") { p.Error = "There is a " + Override + " of your own in " + d.NasDir + ", and Hallow NAS doesn't change it. Add these lines to it by hand, then docker compose up -d:\n\n" + ByHand(d); j.Fail(s1, p.Error); return p; }
                p.OverrideThere = true;
            }
            p.WriteOverride = !p.OverrideThere;
            p.NeedDir = !have.Contains(d.AppMount);
            if (!p.NeedDir)
            {
                var c = ssh.Exec(Allow.CatLatest(p.NewDir), 30000);
                if (c.Ok) p.NewVersion = Parse.JsonString(c.Out, "version");
            }
            j.Ok(s1, (p.OverrideThere ? Override + " is there already" : "no " + Override + " yet") + ", " + (p.NeedDir ? d.AppMount + " isn't there yet" : d.AppMount + " has " + (p.NewVersion == null ? "no latest.json" : "version " + p.NewVersion)));

            j.Begin(s2);
            p.OldDir = (d.AppFolder ?? "").Trim().TrimEnd('/');
            if (p.OldDir == p.NewDir || !p.OldDir.StartsWith("/") || !Allow.ValidRoot(p.OldDir)) p.OldDir = null;
            if (p.OldDir != null)
            {
                var lr = ssh.Exec(Allow.Ls(p.OldDir), 30000);
                if (!lr.Ok) p.OldNote = lr.All.Contains("No such file or directory") ? "the folder in the data volume isn't there" : lr.All.Contains("Permission denied") ? "the folder in the data volume can't be read without root" : "the folder in the data volume couldn't be read";
                else
                {
                    var on = Jobs.LsNames(lr.Out);
                    var c = on.Contains("latest.json") ? ssh.Exec(Allow.CatLatest(p.OldDir), 30000) : null;
                    var f = c != null && c.Ok ? Parse.JsonString(c.Out, "file") : null;
                    if (f != null && Allow.Apk.IsMatch(f) && f.StartsWith(d.ApkPrefix ?? "", StringComparison.Ordinal) && on.Contains(f)) { p.OldVersion = Parse.JsonString(c.Out, "version"); p.OldFile = f; }
                    else p.OldNote = "the folder in the data volume has no app release";
                }
            }
            p.Local = Phone.ReadLocal(d.AppStaging, d.ApkPrefix, true);
            var lv = p.Local.Problem == null ? Parse.Ver(p.Local.Version) : null; var ov = p.OldFile != null ? Parse.Ver(p.OldVersion) : null; var nv = Parse.Ver(p.NewVersion);
            var best = lv != null && (ov == null || lv >= ov) ? lv : ov;
            if (nv != null && (best == null || nv >= best)) { p.Source = "there"; p.Version = p.NewVersion; }
            else if (lv != null && (ov == null || lv >= ov)) { p.Source = "pc"; p.Version = p.Local.Version; p.File = p.Local.File; }
            else if (ov != null) { p.Source = "nas"; p.Version = p.OldVersion; p.File = p.OldFile; }
            else
            {
                p.Error = "There's nothing to put in " + d.AppMount + " yet: " + (p.Local.Problem ?? "no published copy") + (p.OldNote != null ? " And " + p.OldNote + "." : "") +
                    " Publish " + d.AppName + " on this PC first (Settings > Services > Published copy), then try again.";
                j.Fail(s2, p.Error); return p;
            }
            j.Ok(s2, p.Source == "there" ? d.AppMount + " already has " + p.Version : p.Source == "pc" ? p.File + " " + p.Version + " from the published copy on this PC (SHA-256 checked)" : p.File + " " + p.Version + " copied from the folder in the data volume");
            return p;
        }
        public static string PlanText(MountPlan p)
        {
            var d = p.Def; var sb = new StringBuilder();
            sb.Append("Gives " + d.Name + " a phone-app folder Hallow NAS can write without root: " + p.NewDir + ", read-only in the container at " + InContainer + ". Phones keep the same address (/app/latest.json).\n\nOn the NAS:\n");
            if (p.Source != "there")
            {
                if (p.NeedDir) sb.Append("•  Makes the folder " + d.AppMount + " next to docker-compose.yml\n");
                sb.Append("•  Copies " + p.File + " (" + p.Version + "), then latest.json, " + (p.Source == "pc" ? "from your published copy on this PC" : "from the current folder in the data volume") + "\n");
            }
            else sb.Append("•  " + d.AppMount + " already has " + p.Version + " - nothing is copied\n");
            if (p.WriteOverride) sb.Append("•  Writes " + Override + " next to docker-compose.yml: APP_DIR=" + InContainer + " and ./" + d.AppMount + " mounted read-only (an update of " + d.Name + " leaves this file alone)\n");
            else sb.Append("•  " + Override + " already has the lines - it isn't changed\n");
            sb.Append("•  Then runs docker compose up -d --build and checks " + d.HealthPath + " and that /app/latest.json answers " + p.Version + "\n");
            if (p.OldDir != null) sb.Append("•  Leaves the current folder in the data volume exactly as it is; Settings switch to " + d.AppMount + " only after the check\n");
            sb.Append("\nIf the check fails, " + (p.WriteOverride ? Override + " is moved aside into " + Allow.Ns + "/undone-" + p.Stamp + " and " : "") + d.Name + " restarts " + (p.WriteOverride ? "on the old folder" : "as it is") + ". " + d.Name + " is offline for a moment while its container restarts. Nothing is deleted; .env and the data volume are untouched.");
            return sb.ToString();
        }

        // ================================================================ moving to android-app (run, after the dialog)
        public static bool Run(Job j, SshClient ssh, IHttp http, NasSettings s, MountPlan p)
        {
            var d = p.Def; var D = d.NasDir;
            var s1 = j.Add(p.Source == "there" ? d.AppMount + " already has " + p.Version : (p.NeedDir ? "Make " + d.AppMount + " and copy " : "Copy ") + p.File + ", then latest.json");
            var s2 = j.Add(p.WriteOverride ? "Write " + Override + " next to docker-compose.yml" : Override + " is there already");
            var s3 = j.Add("Restart " + d.Name + " with it (docker compose up -d --build)");
            var s4 = j.Add("Check that " + d.Name + " serves " + p.Version + " from " + d.AppMount);
            ProcResult r;
            j.Begin(s1);
            if (p.Source == "there") j.Ok(s1, "nothing to copy");
            else
            {
                if (p.NeedDir) { r = ssh.Exec(Allow.Mkdir(p.NewDir), 30000); if (!r.Ok) return j.Fail(s1, Jobs.Why(r, ssh) + "\nNothing else was changed."); }
                string e = null;
                if (p.Source == "pc")
                {
                    var t = new SshAppTarget(ssh, p.NewDir);
                    e = t.Put(p.Local.Path, p.Local.File); if (e == null) e = t.Put(Path.Combine(d.AppStaging, "latest.json"), "latest.json");
                }
                else
                {
                    foreach (var n in new[] { p.OldFile, "latest.json" })   // the APK first, latest.json last - like an update
                    {
                        r = ssh.Exec(Allow.Cp(p.OldDir, n, p.NewDir) + " && " + Allow.Mv(new[] { p.NewDir + "/.hallow-upload-" + n }, p.NewDir + "/" + n), 5 * 60000);
                        if (!r.Ok) { e = Jobs.Why(r, ssh); break; }
                    }
                }
                if (e != null) return j.Fail(s1, e + "\n" + d.Name + " still uses its old folder; nothing else was changed.");
                j.Ok(s1, p.File + " and latest.json are in " + d.AppMount);
            }
            j.Begin(s2);
            if (p.WriteOverride)
            {
                string local;
                try
                {
                    var dir = Path.Combine(Paths.Work, "mount-" + p.Stamp); Directory.CreateDirectory(dir); local = Path.Combine(dir, Override);
                    File.WriteAllText(local, OverrideText(d), new UTF8Encoding(false));
                }
                catch (Exception ex) { return j.Fail(s2, "Couldn't make the file on this PC: " + Crash.NoPaths(ex.Message)); }
                r = ssh.Exec(Allow.Mkdir(p.Incoming), 30000);
                if (r.Ok) r = ssh.Upload(new[] { local }, p.Incoming + "/", false, 5 * 60000);
                if (r.Ok) r = ssh.Exec(Allow.Mv(new[] { p.Incoming + "/" + Override }, D + "/") + " && " + Allow.Rmdir(p.Incoming), 60000);
                if (!r.Ok) return j.Fail(s2, Jobs.Why(r, ssh) + "\n" + d.Name + " still uses its old folder (it wasn't restarted).");
                j.Ok(s2, "APP_DIR=" + InContainer + ", ./" + d.AppMount + " read-only");
            }
            else j.Ok(s2, "not changed");
            j.Begin(s3);
            r = ssh.Exec(Allow.Compose(D, ssh.S.DockerSudo), 30 * 60000);
            if (!r.Ok) { j.LogTail = Jobs.Tail(r.All, 25); j.Fail(s3, r.All.Contains("a password is required") ? Jobs.Why(r, ssh) : "docker compose stopped with code " + r.Exit + " - the output is below."); Undo(j, ssh, p); return false; }
            j.Ok(s3, "the container was rebuilt");
            j.Begin(s4);
            var hu = Health.LocalUrl(s, d);
            if (hu == null) { j.Fail(s4, "There's no NAS address to check (Settings > Connection)."); Undo(j, ssh, p); return false; }
            HealthResult h = null; string served = null; bool ans = false;
            for (int i = 0; i < Jobs.HealthTries; i++)
            {
                if (i > 0) Jobs.Sleep(Jobs.HealthWaitMs);
                h = Health.Check(http, hu);
                if (h.Ok) { served = Served(http, s, d, out ans); if (Parse.Ver(served) != null && Parse.Ver(served) == Parse.Ver(p.Version)) break; }
            }
            if (h == null || !h.Ok || Parse.Ver(served) == null || Parse.Ver(served) != Parse.Ver(p.Version))
            {
                var why = h == null || !h.Ok ? "It didn't answer at " + d.HealthPath + " (" + (h == null ? "no answer" : h.Error) + ")." : served == null ? "/app/latest.json didn't answer with a release." : "/app/latest.json answers " + served + " instead of " + p.Version + ".";
                j.Fail(s4, why); Undo(j, ssh, p); return false;
            }
            var same = p.Source == "nas" || p.OldVersion != null && Parse.Ver(p.OldVersion) == Parse.Ver(p.Version);
            j.Ok(s4, "/app/latest.json answers " + served + (same ? " (the old folder holds the same version, so this answer can't tell them apart - " + Override + " is in place)" : ""));
            if (p.OldDir != null) d.OldAppFolder = p.OldDir;
            d.AppFolder = p.NewDir; p.Switched = true;
            return true;
        }
        // the check failed: the override Hallow NAS wrote in this run goes aside, and the service restarts on its old folder
        static void Undo(Job j, SshClient ssh, MountPlan p)
        {
            if (!p.WriteOverride) return;
            var d = p.Def; var s = j.Add("Put " + d.Name + " back on its old folder (" + Override + " aside into " + Allow.Ns + "/undone-" + p.Stamp + ")");
            j.Begin(s);
            var r = ssh.Exec(Allow.Mkdir(p.Undone) + " && " + Allow.Mv(new[] { d.NasDir + "/" + Override }, p.Undone + "/"), 60000);
            if (!r.Ok) { j.Fail(s, Jobs.Why(r, ssh)); return; }
            r = ssh.Exec(Allow.Compose(d.NasDir, ssh.S.DockerSudo), 30 * 60000);
            if (!r.Ok) { j.Fail(s, "The file is aside, but docker compose stopped with code " + r.Exit + "."); return; }
            j.Ok(s, d.Name + " uses its old folder again; " + d.AppMount + " is kept as it is");
        }
    }

    public partial class Controller
    {
        public string StartMount(string key)
        {
            if (Busy) return "Something is already running.";
            var d = S.Service(key); if (d == null || Places14.MountDir(d) == null) return "Unknown service.";
            if (!S.SshReady || !Ssh.Trusted) return "This needs SSH (Settings > Connection).";
            var j = NewJob("mount", "Setting up the " + d.AppMount + " folder for " + d.Name, key);
            Background(() =>
            {
                var plan = Places14.Prepare(j, Ssh, d);
                OnUi(() =>
                {
                    if (plan.Error != null) { Finish(j, "Nothing was changed on the NAS."); return; }
                    if (!Ask.Confirm(Win, "Give " + d.Name + " the " + d.AppMount + " folder?", Places14.PlanText(plan), "Set it up", "Not now", AskTone.Careful)) { j.Cancelled = true; Finish(j, "Not set up - nothing was changed on the NAS."); return; }
                    Background(() =>
                    {
                        var ok = Places14.Run(j, Ssh, Http, S, plan);
                        OnUi(() =>
                        {
                            if (plan.Switched) S.Save();
                            Finish(j, ok ? d.Name + " serves " + d.AppName + " from " + d.AppMount + " now; Update the NAS folder writes there." : d.Name + " still uses its old folder - see the step that failed.");
                        });
                    }, "mount");
                });
            }, "prepare mount");
            return null;
        }
    }
}
