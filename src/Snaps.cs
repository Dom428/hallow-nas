// Hallow NAS - "--snap <folder>": every screen drawn to PNGs in dark and light, at 1100 and 760 px wide (760 = the narrowest window),
// from a made-up NAS (Demo.cs - in-process stand-ins: nothing is started, nothing is sent, nothing is saved, no pipe).
// 1.1: Phone access and Docker (agent installed / not / behind, read-only / actions on) and their dialogs.
// 1.2: Graphs (24 h, 7 days, an older agent), Storage with the old copies and their dialog, Alerts (muted, healthy), the live log.
// 1.3: graphs13-*: Drive temperature on the Overview and Service response on Services (24 h, 7 days, hot, down, not enough history).
// 1.4: mount14-*: Hallow Places' android-app folder on Services (before, after with the old folder kept, an override of your own), its
//      dialog, the job, Settings.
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
                    Make(DemoCase.DriveWarning, out c, out w); w.Go("backups"); Save(w, dir, "backups-" + tag, wide, h);
                    // 1.6: the smallest window with every page in the bar (a job too) and a message
                    if (wide == 760) { c.Job = j; c.Message = "Hallow NAS 1.7 is out. Settings > Check for updates installs it."; w.Go("backups"); Save(w, dir, "look16-smallest-" + look, w.MinWidth - 16, w.MinHeight - 39); }
                    Done(w);
                    Make(DemoCase.Healthy, out c, out w); w.Go("settings"); Save(w, dir, "settings-" + tag, wide, h); Save(w, dir, "settings-full-" + tag, wide, 0); Done(w);
                    // 1.1: Phone access - the agent running (a pairing code, two phones), not installed, behind; the install dialog and job
                    MakeAgent(DemoCase.Healthy, true, true, Agent.Version, out c, out w); c.GetPairCode(); w.Go("phone");
                    Save(w, dir, "phone-" + tag, wide, h); Save(w, dir, "phone-full-" + tag, wide, 0);
                    Ask.SnapOver(w, new AskSpec { Title = "Remove Pixel 9?", Text = "Pixel 9 can't reach the agent any more - at once, from anywhere. Pairing it again needs a new code from here.", Go = "Remove", Stay = "Not now", Tone = AskTone.Careful });
                    Save(w, dir, "dialog-remove-phone-" + tag, wide, h); Done(w);
                    MakeAgent(DemoCase.Healthy, false, true, Agent.Version, out c, out w); w.Go("phone"); Save(w, dir, "phone-not-installed-" + tag, wide, h);
                    var ap = new UpdatePlan { Def = c.S.AgentService(), Release = new ReleaseInfo { Tag = "agent " + Agent.Version, Service = Parse.Ver(Agent.Version) }, Stamp = "20261201-140512", IsAgent = true, Fresh = true, NewToken = "x",
                        Names = new List<string> { ".env.example", "Dockerfile", "config", "docker-compose.yml", "lib", "package.json", "server.js" } };
                    ap.Add = new List<string>(ap.Names);
                    Ask.SnapOver(w, new AskSpec { Title = "Install the Hallow NAS agent on the NAS?", Text = Agent.PlanText(ap), Go = "Install", Stay = "Not now", Tone = AskTone.Careful });
                    Save(w, dir, "dialog-agent-install-" + tag, wide, h); Done(w);
                    MakeAgent(DemoCase.Healthy, true, true, "0.9", out c, out w); w.Go("phone"); Save(w, dir, "phone-update-" + tag, wide, h); Done(w);
                    MakeAgent(DemoCase.Healthy, false, true, Agent.Version, out c, out w);
                    j = Job("agent", "Installing the Hallow NAS agent " + Agent.Version, new[] { "done:Unpack the Hallow NAS agent 1.0 that comes with Hallow NAS:.env.example, Dockerfile, docker-compose.yml, lib, package.json, server.js", "done:Read the agent's folder on the NAS:the folder isn't there yet - it will be made",
                        "done:Copy the new files to the NAS (.hallow-nas/incoming-20261201-140512):7 items copied", "done:Keep the current version as a backup and put the new one in place:in place (a first install - nothing to keep)", "done:Rebuild and restart it (docker compose up -d --build):the container was rebuilt", "done:Check that it answers with 1.0:answers with 1.0" });
                    j.ServiceKey = Agent.Key; j.Running = false; j.Done = true; j.Summary = "The Hallow NAS agent 1.0 is running. Phone access gives you a pairing code.";
                    c.Job = j; w.Go("progress"); Save(w, dir, "progress-agent-" + tag, wide, h); Done(w);
                    // 1.1: Docker - through the agent (with a log open), read-only, without the agent; the action dialogs
                    MakeAgent(DemoCase.DriveWarning, true, true, Agent.Version, out c, out w); c.ContainerLogs("media-server"); w.Go("docker");
                    Save(w, dir, "docker-" + tag, wide, h); Save(w, dir, "docker-full-" + tag, wide, 0);
                    var media = c.AgentContainers().First(x => x.Name == "media-server");
                    Ask.SnapOver(w, Controller.ActionAsk(media, "stop")); Save(w, dir, "dialog-container-stop-" + tag, wide, h);
                    Ask.SnapOver(w, Controller.ActionAsk(media, "update")); Save(w, dir, "dialog-container-update-" + tag, wide, h); Done(w);
                    MakeAgent(DemoCase.Healthy, true, false, Agent.Version, out c, out w); w.Go("docker"); Save(w, dir, "docker-readonly-" + tag, wide, h); Done(w);
                    MakeAgent(DemoCase.Healthy, false, true, Agent.Version, out c, out w); w.Go("docker"); Save(w, dir, "docker-no-agent-" + tag, wide, h); Done(w);
                    MakeAgent(DemoCase.ServiceDown, true, true, Agent.Version, out c, out w); w.Go("dashboard"); Save(w, dir, "dashboard-agent-alerts-" + tag, wide, h); Done(w);
                    // 1.2: Graphs (24 hours, 7 days, an older agent), Storage (trends, the old copies and their dialog), Alerts, the live log
                    MakeAgent(DemoCase.Healthy, true, true, Agent.Version, out c, out w); w.Go("graphs");
                    Save(w, dir, "graphs-" + tag, wide, h); Save(w, dir, "graphs-full-" + tag, wide, 0);
                    c.SetRange("7d"); w.Go("graphs"); Save(w, dir, "graphs-7d-full-" + tag, wide, 0); Done(w);
                    MakeAgent(DemoCase.Healthy, true, true, "1.0", out c, out w); w.Go("graphs"); Save(w, dir, "graphs-old-agent-" + tag, wide, h);
                    w.Go("storage"); Save(w, dir, "storage-old-agent-" + tag, wide, h); Done(w);
                    MakeAgent(DemoCase.DriveWarning, true, true, Agent.Version, out c, out w);
                    c.Log.Records.Add(new UpdateRecord { Service = "places", Stamp = "20261201-140512", From = "1.2", To = "1.3", Result = "ok", Names = new List<string> { "lib" }, Backed = new List<string> { "lib" } });
                    c.FindOldCopies(); c.OldChosen.Add("/volume1/docker/hallow-places/.hallow-nas/backup-20261115-090200"); c.OldChosen.Add("/volume1/docker/hallow-places/.hallow-nas/incoming-20261201-140512");
                    w.Go("storage"); Save(w, dir, "storage-" + tag, wide, h); Save(w, dir, "storage-full-" + tag, wide, 0);
                    Ask.SnapOver(w, new AskSpec { Title = "Delete 2 old copies?", Text = Controller.RemoveText(c.OldCopies.Where(x => c.OldChosen.Contains(x.Path)).ToList()), Go = "Delete", Stay = "Not now", Tone = AskTone.Danger });
                    Save(w, dir, "dialog-remove-copies-" + tag, wide, h); Done(w);
                    c = Demo.Make(DemoCase.DriveWarning); ((DemoHttp)c.Http).Muted = true; c.Apply(c.Read(true)); w = new MainWindow(c); c.Win = w;
                    w.Go("alerts"); Save(w, dir, "alerts-" + tag, wide, h); Save(w, dir, "alerts-full-" + tag, wide, 0); Done(w);
                    MakeAgent(DemoCase.Healthy, true, true, Agent.Version, out c, out w); w.Go("alerts"); Save(w, dir, "alerts-healthy-" + tag, wide, h); Done(w);
                    MakeAgent(DemoCase.Healthy, true, true, Agent.Version, out c, out w); c.OpenLogs("media-server"); w.Go("docker"); Save(w, dir, "docker-log-" + tag, wide, h);
                    c.Tail.Search = "GET"; w.Go("docker"); Save(w, dir, "docker-log-search-" + tag, wide, h); Done(w);
                    // drive health not readable (no sudo without a password)
                    Make(DemoCase.Healthy, out c, out w); c.R.DriveNote = Controller.DriveNote("sudo"); c.R.Drives.Clear(); c.R.DrivesKnown = false; w.Go("dashboard");
                    Save(w, dir, "dashboard-no-smart-" + tag, wide, h); Done(w);
                    // 1.3: drive temperature (Overview) and service response (Services) - 24 hours, 7 days, a hot drive, a service down,
                    // and a first day with one check only ("Not enough history yet")
                    Make(DemoCase.Healthy, out c, out w); w.Go("dashboard"); Save(w, dir, "graphs13-dashboard-full-" + tag, wide, 0);
                    w.Go("services"); Save(w, dir, "graphs13-services-full-" + tag, wide, 0);
                    c.SetPcRange("7d"); w.Go("dashboard"); Save(w, dir, "graphs13-dashboard-7d-full-" + tag, wide, 0);
                    w.Go("services"); Save(w, dir, "graphs13-services-7d-full-" + tag, wide, 0); Done(w);
                    Make(DemoCase.DriveWarning, out c, out w); c.SetPcRange("7d"); w.Go("dashboard"); Save(w, dir, "graphs13-dashboard-hot-7d-full-" + tag, wide, 0); Done(w);
                    Make(DemoCase.ServiceDown, out c, out w); w.Go("services"); Save(w, dir, "graphs13-services-down-full-" + tag, wide, 0); Done(w);
                    Make(DemoCase.Healthy, out c, out w); c.PcHist = new PcHistory(null); c.PcHist.Add(c.PcHist.Drives, "sata1", c.NowMs, 36); w.Go("dashboard");
                    Save(w, dir, "graphs13-dashboard-new-full-" + tag, wide, 0); w.Go("services"); Save(w, dir, "graphs13-services-new-full-" + tag, wide, 0); Done(w);
                    // 1.4: Hallow Places' android-app folder - before (in the data volume, Set up offered), the dialog, the job, after
                    // (with the old folder kept), an override of the user's own, and Settings
                    Make(DemoCase.UpdateAvailable, out c, out w); w.Go("services"); Save(w, dir, "mount14-services-before-full-" + tag, wide, 0);
                    var md = c.S.Service("places");
                    var mp = new MountPlan { Def = md, Stamp = "20261201-140512", NewDir = Places14.MountDir(md), OldDir = md.AppFolder, Source = "pc", File = "HallowPlaces-1.2.apk", Version = "1.2", NeedDir = true, WriteOverride = true };
                    Ask.SnapOver(w, new AskSpec { Title = "Give Hallow Places the android-app folder?", Text = Places14.PlanText(mp), Go = "Set it up", Stay = "Not now", Tone = AskTone.Careful });
                    Save(w, dir, "mount14-dialog-" + tag, wide, h); Done(w);
                    Make(DemoCase.Healthy, out c, out w);
                    j = Job("mount", "Setting up the android-app folder for Hallow Places", new[] { "done:Read the service's folder on the NAS:no docker-compose.override.yml yet, android-app isn't there yet", "done:Choose what goes into android-app:HallowPlaces-1.2.apk 1.2 from the published copy on this PC (SHA-256 checked)",
                        "done:Make android-app and copy HallowPlaces-1.2.apk, then latest.json:HallowPlaces-1.2.apk and latest.json are in android-app", "done:Write docker-compose.override.yml next to docker-compose.yml:APP_DIR=/app-updates, ./android-app read-only",
                        "done:Restart Hallow Places with it (docker compose up -d --build):the container was rebuilt", "done:Check that Hallow Places serves 1.2 from android-app:/app/latest.json answers 1.2" });
                    j.Running = false; j.Done = true; j.Summary = "Hallow Places serves Hallow Places for Android from android-app now; Update the NAS folder writes there.";
                    c.Job = j; w.Go("progress"); Save(w, dir, "mount14-progress-" + tag, wide, h); Done(w);
                    c = Demo.Make(DemoCase.Healthy); ((DemoRunner)c.Ssh.R).Mounted = true; md = c.S.Service("places"); md.OldAppFolder = md.AppFolder; md.AppFolder = Places14.MountDir(md);
                    c.Apply(c.Read(true)); w = new MainWindow(c); c.Win = w;
                    w.Go("services"); Save(w, dir, "mount14-services-after-full-" + tag, wide, 0); w.Go("settings"); Save(w, dir, "mount14-settings-full-" + tag, wide, 0); Done(w);
                    Make(DemoCase.Healthy, out c, out w); var ps14 = c.R.Services.First(x => x.Def.Key == "places"); ps14.Mount = new MountState { HasCompose = true, HasOverride = true, OverrideKind = "other" };
                    w.Go("services"); Save(w, dir, "mount14-services-own-override-full-" + tag, wide, 0); Done(w);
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
        static void MakeAgent(DemoCase dc, bool installed, bool actions, string version, out Controller c, out MainWindow w)
        {
            c = Demo.Make(dc, installed, actions, version);
            c.Apply(c.Read(true));
            w = new MainWindow(c); c.Win = w;
        }
    }
}
