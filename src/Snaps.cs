// Hallow NAS - "--snap <folder>": every screen drawn to PNGs in dark and light, at 1100 and 760 px wide (760 = the narrowest window),
// from a made-up NAS (Demo.cs - in-process stand-ins: nothing is started, nothing is sent, nothing is saved, no pipe).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;

namespace HallowNAS
{
    public static class Snaps
    {
        public static void All(Application app, string dir)
        {
            Directory.CreateDirectory(dir);
            Ask.Answer = s => false;   // dialogs are drawn on purpose below, never shown
            Jobs.Now = () => Demo.Today;
            foreach (var light in new[] { false, true })
            {
                Look.IsLight = light; Accent.Hex = Accent.Own; Program.LoadTheme(app);
                var look = light ? "light" : "dark";
                foreach (var wide in new[] { 1100, 760 })
                {
                    double h = wide == 1100 ? 760 : 680; var tag = look + "-" + wide;
                    Controller c; MainWindow w;
                    // first start: not set up yet
                    c = new Controller(new DemoRunner(DemoCase.Healthy), new DemoHttp(DemoCase.Healthy), new FakeGames(), new NasSettings(), true); c.Now = () => Demo.Today;
                    w = new MainWindow(c); c.Win = w; w.Go("dashboard");
                    Save(w, dir, "setup-" + tag, wide, h); Save(w, dir, "setup-full-" + tag, wide, 0);
                    Ask.SnapOver(w, new AskSpec { Title = "Trust this NAS?", Tone = AskTone.Careful, Go = "Trust this NAS", Stay = "Cancel", Text = "This is the first connection to Demo NAS. Its SSH fingerprint is:\n\nSHA256:q8xvJ5dSe0B3sW2mDemoDemoDemoFingerprint0123  (ED25519)\n\nTo be sure it's your NAS, compare it with the one the NAS shows (README: Checking the fingerprint). Hallow NAS remembers it and stops if it ever changes." });
                    Save(w, dir, "dialog-fingerprint-" + tag, wide, h); Done(w);
                    // the overview in four states
                    foreach (var dc in new[] { DemoCase.Healthy, DemoCase.DriveWarning, DemoCase.ServiceDown, DemoCase.UpdateAvailable })
                    {
                        var name = dc == DemoCase.Healthy ? "healthy" : dc == DemoCase.DriveWarning ? "drive-warning" : dc == DemoCase.ServiceDown ? "service-down" : "update-available";
                        Make(dc, out c, out w); w.Go("dashboard");
                        Save(w, dir, "dashboard-" + name + "-" + tag, wide, h); Save(w, dir, "dashboard-" + name + "-full-" + tag, wide, 0);
                        w.Go("services"); Save(w, dir, "services-" + name + "-" + tag, wide, h);
                        if (dc == DemoCase.UpdateAvailable) Save(w, dir, "services-" + name + "-full-" + tag, wide, 0);
                        Done(w);
                    }
                    // the update dialog (what the real one lists after the download and the NAS folder were read)
                    Make(DemoCase.UpdateAvailable, out c, out w); w.Go("services");
                    var d = c.S.Service("places");
                    var plan = new UpdatePlan { Def = d, Release = new ReleaseInfo { Tag = "v1.3", Service = new Version(1, 3, 0) }, From = new Version(1, 2, 0), Stamp = "20261201-140512",
                        Names = new List<string> { "Dockerfile", "docker-compose.yml", "lib", "package.json", "public", "server.js" }, NasHasEnv = true, KeepOnNas = new List<string> { ".env" } };
                    plan.Replace = new List<string>(plan.Names);
                    Ask.SnapOver(w, new AskSpec { Title = "Update " + d.Name + " on the NAS?", Text = Jobs.PlanText(plan), Go = "Update now", Stay = "Not now", Tone = AskTone.Careful });
                    Save(w, dir, "dialog-update-" + tag, wide, h); Done(w);
                    // the phone-app folder dialog
                    Make(DemoCase.UpdateAvailable, out c, out w); w.Go("services");
                    var pp = new PhonePlan { Def = d, Local = new LocalPublish { Version = "1.2", File = "HallowPlaces-1.2.apk", Size = 14820352 }, Target = new WinAppTarget(d.AppFolder), NasVersion = "1.1", Older = new List<string> { "HallowPlaces-1.1.apk" } };
                    Ask.SnapOver(w, new AskSpec { Title = "Update " + d.AppName + " on the NAS?", Text = Jobs.PhoneText(pp), Go = "Update now", Stay = "Not now", Tone = AskTone.Careful });
                    Save(w, dir, "dialog-phone-" + tag, wide, h); Done(w);
                    // an update half-way
                    Make(DemoCase.UpdateAvailable, out c, out w);
                    var j = Job("update", "Updating Hallow Places to 1.3", new[] { "done:Download Hallow Places 1.3 from its release page and check its SHA-256:Release-v1.3.zip, 79 KB, SHA-256 matches", "done:Find its server folder:Dockerfile, docker-compose.yml, lib, package.json, public, server.js", "done:Read the service's folder on the NAS:9 items there, including .env (kept)",
                        "done:Copy the new files to the NAS (.hallow-nas/incoming-20261201-140512):6 items copied", "done:Keep the current version as a backup and put the new one in place:previous version in .hallow-nas/backup-20261201-140512", "running:Rebuild and restart it (docker compose up -d --build):", "waiting:Check that it answers with 1.3:" });
                    c.Job = j; w.Go("progress"); Save(w, dir, "progress-" + tag, wide, h); Done(w);
                    // ... and one that failed its health check, with the log and Roll back
                    Make(DemoCase.UpdateAvailable, out c, out w);
                    j = Job("update", "Updating Hallow Places to 1.3", new[] { "done:Download Hallow Places 1.3 from its release page and check its SHA-256:Release-v1.3.zip, 79 KB, SHA-256 matches", "done:Find its server folder:Dockerfile, docker-compose.yml, lib, package.json, public, server.js", "done:Read the service's folder on the NAS:9 items there, including .env (kept)",
                        "done:Copy the new files to the NAS (.hallow-nas/incoming-20261201-140512):6 items copied", "done:Keep the current version as a backup and put the new one in place:previous version in .hallow-nas/backup-20261201-140512", "done:Rebuild and restart it (docker compose up -d --build):the container was rebuilt", "failed:Check that it answers with 1.3:It didn't answer at /healthz (no answer). Its log is below." });
                    j.Running = false; j.Done = true; j.Failed = true; j.Summary = "Hallow Places didn't update cleanly - Roll back puts the previous version back.";
                    j.Record = new UpdateRecord { Service = "places", Stamp = "20261201-140512", From = "1.2", To = "1.3", Result = "failed", Names = new List<string>(plan.Names), Backed = new List<string>(plan.Names) };
                    j.LogTail = "docker logs --tail 60 hallow-places:\n" + Demo.LogText;
                    c.Job = j; w.Go("progress"); Save(w, dir, "progress-failed-" + tag, wide, h);
                    // the rollback dialog over it, then the rollback done
                    var rp = new RollbackPlan { Def = d, Record = j.Record, Stamp = "20261201-141020", Aside = new List<string>(plan.Names), Restore = new List<string>(plan.Names) };
                    Ask.SnapOver(w, new AskSpec { Title = "Roll Hallow Places back to 1.2?", Text = Jobs.RollbackText(rp), Go = "Roll back", Stay = "Not now", Tone = AskTone.Careful });
                    Save(w, dir, "dialog-rollback-" + tag, wide, h); Done(w);
                    Make(DemoCase.Healthy, out c, out w);
                    j = Job("rollback", "Rolling Hallow Places back to 1.2", new[] { "done:Read the service's folder and its backup on the NAS:backup of 1.2 found (6 items)", "done:Move 1.3 aside and put 1.2 back:1.3 is kept in .hallow-nas/undone-20261201-141020", "done:Rebuild and restart it (docker compose up -d --build):the container was rebuilt", "done:Check that it answers with 1.2:answers with 1.2, also at its public address" });
                    j.Running = false; j.Done = true; j.Summary = "Hallow Places 1.2 is running again.";
                    c.Job = j; w.Go("progress"); Save(w, dir, "rollback-" + tag, wide, h); Done(w);
                    // backups and settings
                    Make(DemoCase.DriveWarning, out c, out w); w.Go("backups"); Save(w, dir, "backups-" + tag, wide, h); Done(w);
                    Make(DemoCase.Healthy, out c, out w); w.Go("settings"); Save(w, dir, "settings-" + tag, wide, h); Save(w, dir, "settings-full-" + tag, wide, 0); Done(w);
                    // drive health not readable (no sudo without a password)
                    Make(DemoCase.Healthy, out c, out w); c.R.DriveNote = Controller.DriveNote("sudo"); c.R.Drives.Clear(); c.R.DrivesKnown = false; w.Go("dashboard");
                    Save(w, dir, "dashboard-no-smart-" + tag, wide, h); Done(w);
                }
            }
        }
        static Job Job(string kind, string title, string[] steps)
        {
            var j = new Job { Kind = kind, Title = title, Running = true, ServiceKey = "places" };
            foreach (var s in steps) { var p = s.Split(new[] { ':' }, 3); j.Steps.Add(new Step { State = p[0], Text = p[1], Detail = p.Length > 2 && p[2].Length > 0 ? p[2] : null }); }
            return j;
        }
        static void Save(MainWindow w, string dir, string name, double wide, double h) { Snap.Save(w, Path.Combine(dir, name + ".png"), wide, h); }
        static void Make(DemoCase dc, out Controller c, out MainWindow w)
        {
            c = Demo.Make(dc);
            c.Apply(c.Read(true));
            w = new MainWindow(c); c.Win = w;
        }
        static void Done(MainWindow w) { w.ClosingForQuit = true; w.Close(); }
    }
}
