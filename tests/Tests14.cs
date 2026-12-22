// Hallow NAS 1.4 tests: Hallow Places' android-app folder (Places14.cs) - the override file and how it's recognised, an older
// settings file, the allow-list's new commands (cat of the override, cp between phone-app folders) and what it still refuses, then
// on the made-up NAS of the ssh stand-ins: moving an install from the data volume (from the published copy; copied from the old
// folder; nothing to copy), the old folder kept, Settings switched only after Places serves the new folder, an update of Places
// keeping the override, a second run changing nothing, the check failing (the override goes aside), an override of your own left
// alone, the controller's dialog (declined / accepted), the status line, and every page building with it.
// Same strict rules as NasTests.cs: made-up data only, files only in the test folder, HTTP only to the stand-ins on 127.0.0.1.
// The health stand-in plays Places' server: /app/latest.json comes from APP_DIR when the last "docker compose" read an override
// that mounts ./android-app, else from the data volume's app folder - like server.js's appDir().
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace HallowNAS.Tests
{
    public static partial class Run
    {
        static string P14, Vol14, Stage14;   // the made-up NAS paths of the current case (NAS paths, /volumeN/...)

        static void Tests14()
        {
            var keep = PlacesHealth.Handle;
            PlacesHealth.Handle = path =>
            {
                if (path == "/app/latest.json" && P14 != null)
                {
                    var rec = Path.Combine(Replies, "deployed-hallow-places-override.txt");
                    var dir = File.Exists(rec) && File.ReadAllText(rec).Contains("./android-app:/app-updates") && File.ReadAllText(rec).Contains("APP_DIR") ? P14 + "/android-app" : Vol14;
                    var t = NasFile(dir + "/latest.json");
                    return t == null ? Tuple.Create(404, B("There is no Hallow Places app release on this server.")) : Tuple.Create(200, B(t));
                }
                return keep(path);
            };
            try { Unit14(); Settings14(); Allow14(); Move14(); Copy14(); Nothing14(); Fail14(); Own14(); Controller14(); View14(); }
            catch (Exception e) { fail++; Console.WriteLine("FAIL 1.4 exception: " + e); }
            PlacesHealth.Handle = keep; P14 = null; Ask.Answer = null;
            var r = Path.Combine(Replies, "deployed-hallow-places-override.txt"); if (File.Exists(r)) File.Delete(r);
            File.WriteAllText(Path.Combine(Replies, "deployed-hallow-places.txt"), "1.2.0");   // what EndToEnd left (Places 1.2)
        }

        static void Unit14()
        {
            var s = NasSettings.Fix(new NasSettings()); var pl = s.Service("places"); var asr = s.Service("assist");
            Ok(Places14.MountDir(pl) == "/volume1/docker/hallow-places/android-app" && Places14.MountDir(asr) == null, "1.4: Places gets android-app next to its docker-compose.yml; the Assist relay has its own already (none added)");
            var bad = new ServiceDef { Key = "x", NasDir = "/volume1", AppMount = "android-app" }; var bad2 = new ServiceDef { Key = "x", NasDir = "/volume1/docker/x", AppMount = "../etc" }; var bad3 = new ServiceDef { Key = "x", NasDir = "/volume1/docker/x", AppMount = "a/b" };
            Ok(Places14.MountDir(bad) == null && Places14.MountDir(bad2) == null && Places14.MountDir(bad3) == null && Places14.MountDir(new ServiceDef()) == null, "1.4: no android-app for a too-wide service folder or a strange folder name");
            var t = Places14.OverrideText(pl);
            Ok(t.Contains("services:\n  hallow-places:\n    environment:\n      APP_DIR: \"/app-updates\"\n    volumes:\n      - ./android-app:/app-updates:ro\n") && !t.Contains("\r") && t.Contains(Places14.Marker), "1.4: the override: APP_DIR=/app-updates and ./android-app read-only for the hallow-places service, LF endings, marked as Hallow NAS's");
            Ok(Places14.Kind(t, pl) == "ours" && Places14.Kind(t.Replace("\n", "\r\n"), pl) == "ours", "1.4: Hallow NAS recognises its own override (also with CRLF)");
            var mine = "services:\n  hallow-places:\n    environment:\n      - APP_DIR=/app-updates\n    volumes:\n      - \"./android-app:/app-updates:ro\"\n      - /volume1/Photos:/photos:ro\n";
            Ok(Places14.Kind(mine, pl) == "lines", "1.4: an override of your own that has the lines (list style, quotes) counts as set up");
            Ok(Places14.Kind("services:\n  hallow-places:\n    ports:\n      - \"9091:8080\"\n", pl) == "other" && Places14.Kind("services:\n  hallow-places:\n    volumes:\n      - ./android-app:/app-updates:ro\n", pl) == "other" && Places14.Kind("", pl) == "other",
                "1.4: an override without both lines (or only the mount, without APP_DIR) is someone else's");
            Ok(Places14.ServedUrl(new NasSettings { Host = "nas.local" }, pl) == "http://nas.local:8091/app/latest.json" && Places14.ServedUrl(new NasSettings { Host = "" }, pl) == null, "1.4: Places' own /app/latest.json on the home network");
        }

        static void Settings14()
        {
            var path = Path.Combine(Dir, "settings.json");
            File.WriteAllText(path, "{\"Host\":\"nas.test\",\"Services\":[{\"Key\":\"places\",\"NasDir\":\"/volume1/docker/hallow-places\",\"AppFolder\":\"/volume1/@docker/volumes/hallow-places-data/_data/app\"},{\"Key\":\"assist\",\"AppFolder\":\"/volume1/docker/hallow-assist/android-app\"},{\"Key\":\"mine\",\"Name\":\"Mine\"}]}");
            var s = NasSettings.Load(); File.Delete(path);
            Ok(s.Service("places").AppMount == "android-app" && s.Service("places").OldAppFolder == "" && s.Service("places").AppFolder == "/volume1/@docker/volumes/hallow-places-data/_data/app" && s.Service("assist").AppMount == "" && s.Service("mine").AppMount == "",
                "1.4: a 1.3 settings file loads: Places gets android-app as a choice, its current folder stays until the move is done");
        }

        static void Allow14()
        {
            var s = NasSettings.Fix(new NasSettings()); var P = "/volume1/docker/hallow-places"; var A = P + "/android-app"; var V = "/volume1/@docker/volumes/hallow-places-data/_data/app";
            s.Service("places").AppFolder = V;
            var c = Allow.Context(s); var I = P + "/.hallow-nas/incoming-20261201-101010"; var U = P + "/.hallow-nas/undone-20261201-101010";
            Ok(c.AppDirs.Contains(A) && c.AppDirs.Contains(V) && c.Roots.Contains(A) && !c.AppDirs.Contains("/volume1/docker/hallow-assist/android-app/android-app"), "1.4: android-app is a phone-app folder (next to the one in use)");
            var good = new[] { Allow.CatOverride(P), Allow.Cp(V, "HallowPlaces-1.1.apk", A) + " && " + Allow.Mv(new[] { A + "/.hallow-upload-HallowPlaces-1.1.apk" }, A + "/HallowPlaces-1.1.apk"), Allow.Cp(V, "latest.json", A),
                Allow.Mkdir(A), Allow.Ls(A), Allow.CatLatest(A), Allow.Mkdir(I), Allow.Mv(new[] { I + "/" + Places14.Override }, P + "/") + " && " + Allow.Rmdir(I), Allow.Mkdir(U) + " && " + Allow.Mv(new[] { P + "/" + Places14.Override }, U + "/"), Allow.RmApk(A, "HallowPlaces-1.1.apk") };
            var whyGood = good.Select(g => Allow.Check(g, c)).ToList();
            Ok(whyGood.All(w => w == null), "1.4: the commands for android-app are on the allow-list" + (whyGood.Any(w => w != null) ? ": " + whyGood.First(w => w != null) : ""));
            Ok(Allow.CheckUpload(A + "/.hallow-upload-latest.json", c) == null && Allow.CheckUpload(A + "/.hallow-upload-HallowPlaces-1.2.apk", c) == null && Allow.CheckUpload(I + "/", c) == null && Allow.CheckUpload(P + "/" + Places14.Override, c) != null && Allow.CheckUpload(A + "/latest.json", c) != null,
                "1.4: uploads into android-app's .hallow-upload-<file>, the override only through incoming-<time>/ (never straight onto it)");
            var bad = new Dictionary<string, string> {
                { "cp -r -- '" + V + "/latest.json' '" + A + "/.hallow-upload-latest.json'", "cp -r" }, { "cp -- '" + V + "' '" + A + "/.hallow-upload-latest.json'", "cp of the folder itself" },
                { "cp -- '" + A + "/latest.json' '" + A + "/.hallow-upload-latest.json'", "cp within one folder" }, { "cp -- '" + V + "/latest.json' '" + A + "/latest.json'", "cp straight onto latest.json" },
                { "cp -- '" + V + "/HallowPlaces-1.1.apk' '" + A + "/.hallow-upload-HallowPlaces-9.9.apk'", "cp onto another name" }, { "cp -- '" + P + "/.env' '" + A + "/.hallow-upload-.env'", "cp of .env" },
                { "cp -- '" + P + "/server.js' '" + A + "/.hallow-upload-server.js'", "cp from the service folder" }, { "cp -- '/etc/passwd' '" + A + "/.hallow-upload-latest.json'", "cp from outside" },
                { "cp -- '" + V + "/latest.json' '/tmp/.hallow-upload-latest.json'", "cp to outside" }, { "cp -- '" + V + "/latest.json' '" + V + "/x' '" + A + "/.hallow-upload-latest.json'", "cp of two files" },
                { "cp -- '" + V + "/latest.json' '" + P + "/.hallow-upload-latest.json'", "cp into the service folder" }, { "cat -- '" + P + "/docker-compose.yml' 2>&1", "cat of docker-compose.yml" },
                { "cat -- '" + A + "/" + Places14.Override + "' 2>&1", "cat of an override that isn't a service's" }, { "cat -- '" + P + "/.env' 2>&1", "cat .env" },
                { "mv -- '" + A + "' '" + U + "/'", "moving android-app aside" }, { "mv -- '" + I + "/x' '" + A + "'", "renaming onto android-app" }, { "rm -f -- '" + A + "/latest.json'", "rm -f of android-app's latest.json" },
                { "mv -- '" + P + "/android-app/latest.json' '" + U + "/'", "moving a file out of android-app into the service folder" } };
            var passed = bad.Where(kv => Allow.Check(kv.Key, c) == null).Select(kv => kv.Value).ToList();
            Ok(passed.Count == 0, "1.4: the allow-list still refuses " + bad.Count + " out-of-bounds cp / cat / mv / rm" + (passed.Count > 0 ? " - but let through: " + string.Join("; ", passed) : ""));
        }

        // a fresh made-up Places folder on the NAS: .env, compose, package.json; the data volume's app folder with 1.1 (+ someone's note)
        static NasSettings Case14(string vol, string volApp, bool publish, string publishVersion)
        {
            P14 = "/" + vol + "/docker/hallow-places"; Vol14 = volApp; Stage14 = Path.Combine(Dir, "staging14-" + vol);
            var P = Path.Combine(Nas, P14.TrimStart('/').Replace('/', '\\')); Directory.CreateDirectory(P);
            File.WriteAllText(Path.Combine(P, ".env"), "PUBLIC_URL=https://places.example.com\nADMIN_PASSWORD=keep-me\n"); File.WriteAllText(Path.Combine(P, "Dockerfile"), "FROM node:22-alpine");
            File.WriteAllText(Path.Combine(P, "docker-compose.yml"), "services:\n  hallow-places:\n    volumes:\n      - hallow-places-data:/data\n"); File.WriteAllText(Path.Combine(P, "package.json"), "{\"version\":\"1.2.0\"}");
            var V = Path.Combine(Nas, volApp.TrimStart('/').Replace('/', '\\'));
            if (!volApp.Contains("/unreadable")) { Directory.CreateDirectory(V); File.WriteAllBytes(Path.Combine(V, "HallowPlaces-1.1.apk"), Enumerable.Repeat((byte)11, 300).ToArray()); File.WriteAllText(Path.Combine(V, "latest.json"), "{\"platform\":\"android\",\"version\":\"1.1\",\"file\":\"HallowPlaces-1.1.apk\",\"size\":300,\"sha256\":\"x\",\"signature\":\"made-up\"}"); File.WriteAllText(Path.Combine(V, "notes.txt"), "someone else's file - must stay"); }
            Directory.CreateDirectory(Stage14);
            if (publish) Publish14(publishVersion);
            var s = TestSettings(); var d = s.Service("places"); d.NasDir = P14; d.AppFolder = volApp; d.AppStaging = publish ? Stage14 : "";
            return s;
        }
        static byte[] Publish14(string v)
        {
            foreach (var f in Directory.GetFiles(Stage14)) File.Delete(f);
            var apk = new byte[4000 + v.Length]; new Random(v.GetHashCode()).NextBytes(apk); File.WriteAllBytes(Path.Combine(Stage14, "HallowPlaces-" + v + ".apk"), apk);
            File.WriteAllText(Path.Combine(Stage14, "latest.json"), "{\"platform\":\"android\",\"version\":\"" + v + "\",\"file\":\"HallowPlaces-" + v + ".apk\",\"size\":" + apk.Length + ",\"sha256\":\"" + Sha(apk) + "\",\"signature\":\"made-up\"}");
            return apk;
        }
        static string Win14(string nasPath) { return Path.Combine(Nas, nasPath.TrimStart('/').Replace('/', '\\')); }
        static void Logged14(string what, AllowContext ctx)
        {
            var cmds = Logged().Where(l => l.StartsWith("ssh\t")).Select(l => l.Substring(4)).ToList();
            var bad = cmds.Where(x => Allow.Check(x, ctx) != null).ToList();
            var ups = Logged().Where(l => l.StartsWith("scp\t")).Select(l => l.Split('\t')).ToList();
            var badUp = ups.Where(u => Allow.CheckUpload(u[1], ctx) != null || u[2].Split('|').Any(n => Allow.Protected(n))).ToList();
            Ok(cmds.Count > 0 && bad.Count == 0 && badUp.Count == 0 && !cmds.Any(x => Regex.IsMatch(x, @"\brm\s+-[a-zA-Z]*r") || x.Contains("sudo -n cp") || Regex.IsMatch(x, @"'[^']*/\.env'")),
                what + ": all " + cmds.Count + " commands and " + ups.Count + " uploads were on the allow-list (no rm -r, no sudo, never .env)" + (bad.Count > 0 ? " - NOT: " + bad[0] : ""));
        }

        static void Move14()
        {
            var s = Case14("volume2", "/volume2/@docker/volumes/hallow-places-data/_data/app", true, "1.2");
            var ctx = Allow.Context(s); var d = s.Service("places");
            var c = new Controller(new RealRunner(), new RealHttp(), new FakeGames(), s, false); c.Ssh.TrustOverride = true;
            File.Delete(LogFile);
            // the status before: in the data volume, Set up offered; Places serves 1.1 from there
            var m0 = Places14.Read(c.Ssh, c.Http, s, d); var v0 = Places14.View(d, m0);
            Ok(m0 != null && m0.HasCompose && !m0.HasOverride && !m0.Mounted && m0.ServedChecked && m0.Served == "1.1" && v0.Offer && v0.Button == "Set up android-app" && v0.Text.Contains("belongs to root") && v0.Text.Contains("serves 1.1"),
                "1.4 status: the folder is in the data volume (root's), Set up android-app is offered, Places serves 1.1");
            Ok(Logged().All(l => l.StartsWith("ssh\tls -1Ap")), "1.4 status: a look only lists the service folder (no override to read yet)");
            // prepare: read only
            File.Delete(LogFile);
            var j = new Job { Kind = "mount" }; var p = Places14.Prepare(j, c.Ssh, d);
            Ok(p.Error == null && p.Source == "pc" && p.NeedDir && p.WriteOverride && p.Version == "1.2" && p.OldVersion == "1.1" && p.NewDir == P14 + "/android-app", "1.4 prepare: android-app gets the published 1.2 (newer than the volume's 1.1); the override is written" + (p.Error != null ? ": " + p.Error : ""));
            Ok(Logged().All(l => l.StartsWith("ssh\tls -1Ap") || l.StartsWith("ssh\tcat -- ")) && !Logged().Any(l => l.StartsWith("scp")), "1.4 prepare: only reads (ls, cat latest.json)");
            var text = Places14.PlanText(p);
            Ok(text.Contains("Makes the folder android-app") && text.Contains("Copies HallowPlaces-1.2.apk (1.2), then latest.json, from your published copy") && text.Contains("Writes docker-compose.override.yml") && text.Contains("APP_DIR=/app-updates")
                && text.Contains("docker compose up -d --build") && text.Contains("/app/latest.json answers 1.2") && text.Contains("Leaves the current folder in the data volume exactly as it is") && text.Contains("undone-" + p.Stamp) && text.Contains("Nothing is deleted"), "1.4 dialog: lists the folder, the copies, the override, the restart and check, the old folder kept and the undo");
            // run
            File.Delete(LogFile);
            var ok = Places14.Run(j, c.Ssh, c.Http, s, p);
            var A = P14 + "/android-app";
            Ok(ok && !j.Failed && p.Switched, "1.4 run: android-app set up to the end" + (j.Failed ? ": " + string.Join(" / ", j.Steps.Where(x => x.State == "failed").Select(x => x.Detail)) : ""));
            Ok(File.ReadAllBytes(Path.Combine(Win14(A), "HallowPlaces-1.2.apk")).SequenceEqual(File.ReadAllBytes(Path.Combine(Stage14, "HallowPlaces-1.2.apk"))) && NasFile(A + "/latest.json") == File.ReadAllText(Path.Combine(Stage14, "latest.json")), "1.4 run: the APK and latest.json in android-app are the published bytes");
            Ok(NasFile(P14 + "/" + Places14.Override) == Places14.OverrideText(d) && !NasHas(P14 + "/.hallow-nas/incoming-" + p.Stamp), "1.4 run: the override is next to docker-compose.yml, the incoming folder is gone");
            Ok(NasFile(P14 + "/.env").Contains("ADMIN_PASSWORD=keep-me") && NasFile(P14 + "/docker-compose.yml").Contains("hallow-places-data:/data"), "1.4 run: .env and docker-compose.yml untouched");
            Ok(NasFile(Vol14 + "/latest.json").Contains("\"1.1\"") && NasHas(Vol14 + "/HallowPlaces-1.1.apk") && NasFile(Vol14 + "/notes.txt") != null, "1.4 run: the old folder in the data volume is kept exactly as it was");
            var order = Logged().Where(l => l.StartsWith("scp\t")).Select(l => l.Split('\t')[1]).ToList();
            Ok(order.Count == 3 && order[0].EndsWith("/android-app/.hallow-upload-HallowPlaces-1.2.apk") && order[1].EndsWith("/android-app/.hallow-upload-latest.json") && order[2] == P14 + "/.hallow-nas/incoming-" + p.Stamp + "/", "1.4 run: the APK, then latest.json, then the override (through incoming-<time>/)");
            var compose = Logged().FindIndex(l => l.Contains("compose up -d --build")); var lastWrite = Logged().FindLastIndex(l => l.StartsWith("scp"));
            Ok(compose > lastWrite && Logged().Count(l => l.Contains("compose up")) == 1, "1.4 run: docker compose runs once, after everything is in place");
            Ok(d.AppFolder == A && d.OldAppFolder == Vol14 && j.Steps.Last().Detail.Contains("answers 1.2"), "1.4 run: Places serves 1.2 from android-app, so Settings switch to it (the old folder remembered)");
            Logged14("1.4 moving to android-app", ctx);
            // the status after
            var m1 = Places14.Read(c.Ssh, c.Http, s, d); var v1 = Places14.View(d, m1);
            Ok(m1.Mounted && m1.OverrideKind == "ours" && m1.HasFolder && m1.Served == "1.2" && !v1.Offer && v1.Text.Contains("android-app next to its docker-compose.yml") && v1.Text.Contains("serves 1.2") && v1.Text.Contains("left as it was (" + Vol14 + ")"), "1.4 status after: android-app in use, Places serves 1.2, the old folder is said to be kept");
            var rd = c.Read(true); var ps = rd.Services.First(x => x.Def.Key == "places");
            Ok(ps.Phone != null && ps.Phone.NasVersion == "1.2" && !ps.Phone.Newer && ps.Mount != null && ps.Mount.Mounted, "1.4: the next check reads the phone-app folder in android-app");
            // the next phone-app update goes into android-app (no root needed), the volume stays as it was
            File.Delete(LogFile);
            var apk13 = Publish14("1.3");
            var pp = Jobs.PreparePhone(new Job(), c.Target(d, true), d);
            var pok = pp.Error == null && Jobs.RunPhone(new Job(), pp);
            Ok(pok && File.ReadAllBytes(Path.Combine(Win14(A), "HallowPlaces-1.3.apk")).SequenceEqual(apk13) && !NasHas(A + "/HallowPlaces-1.2.apk") && NasFile(Vol14 + "/latest.json").Contains("\"1.1\"") && NasHas(Vol14 + "/HallowPlaces-1.1.apk"),
                "1.4: Update the NAS folder now writes android-app (the older APK there removed); the data volume isn't touched");
            Ok(Places14.Served(c.Http, s, d, out ok) == "1.3", "1.4: ...and Places serves 1.3 at once (no restart needed)");
            Logged14("1.4 the phone-app update into android-app", Allow.Context(s));
            // an update of Places itself: the override and android-app are left alone
            File.Delete(LogFile);
            var rel = Updater.Latest(c.Http, "Dom428/hallow-places");
            var uj = new Job { Kind = "update" }; var up = Jobs.PrepareUpdate(uj, c.Ssh, c.Http, d, new ReleaseInfo { Tag = rel.Tag, Zip = rel.Zip, Service = new Version(1, 3, 0) }, new Version(1, 2, 0));
            Ok(up.Error == null && up.KeepOnNas.Contains(Places14.Override) && up.KeepOnNas.Contains("android-app") && !up.Names.Contains(Places14.Override) && Jobs.PlanText(up).Contains("docker-compose.override.yml"), "1.4: an update of Places lists the override and android-app as left alone" + (up.Error != null ? ": " + up.Error : ""));
            var uok = Jobs.RunUpdate(uj, c.Ssh, c.Http, c.Log, up);
            Ok(uok && NasFile(P14 + "/" + Places14.Override) == Places14.OverrideText(d) && NasHas(A + "/HallowPlaces-1.3.apk") && NasHas(P14 + "/.hallow-nas/backup-" + up.Stamp + "/docker-compose.yml") && !NasHas(P14 + "/.hallow-nas/backup-" + up.Stamp + "/" + Places14.Override),
                "1.4: ...and after it the override and android-app are still there (docker-compose.yml replaced and backed up, the override not)");
            Ok(Places14.Served(c.Http, s, d, out ok) == "1.3", "1.4: ...so after its restart Places still serves android-app");
            // a second Set up changes nothing (the folder has the newest version, the override is ours)
            File.Delete(LogFile);
            var j2 = new Job(); var p2 = Places14.Prepare(j2, c.Ssh, d);
            Ok(p2.Error == null && p2.Source == "there" && !p2.WriteOverride && p2.OverrideThere && p2.OldDir == null && Places14.PlanText(p2).Contains("nothing is copied") && Places14.PlanText(p2).Contains("isn't changed"), "1.4: set up again - nothing to copy, the override isn't changed");
            var ok2 = Places14.Run(j2, c.Ssh, c.Http, s, p2);
            Ok(ok2 && !Logged().Any(l => l.StartsWith("scp") || l.Contains("mkdir") || l.Contains("mv --")), "1.4: ...it only restarts Places and checks it");
        }

        static void Copy14()
        {
            // no published copy on this PC: the old folder's files are copied once (APK first), the same bytes
            var s = Case14("volume3", "/volume3/@docker/volumes/hallow-places-data/_data/app", false, null); var d = s.Service("places"); var ctx = Allow.Context(s);
            var c = new Controller(new RealRunner(), new RealHttp(), new FakeGames(), s, false); c.Ssh.TrustOverride = true;
            File.Delete(LogFile);
            var j = new Job(); var p = Places14.Prepare(j, c.Ssh, d);
            Ok(p.Error == null && p.Source == "nas" && p.File == "HallowPlaces-1.1.apk" && p.Version == "1.1" && Places14.PlanText(p).Contains("from the current folder in the data volume"), "1.4 copy: without a published copy, the volume's 1.1 is copied" + (p.Error != null ? ": " + p.Error : ""));
            var ok = Places14.Run(j, c.Ssh, c.Http, s, p); var A = P14 + "/android-app";
            Ok(ok && File.ReadAllBytes(Path.Combine(Win14(A), "HallowPlaces-1.1.apk")).SequenceEqual(File.ReadAllBytes(Path.Combine(Win14(Vol14), "HallowPlaces-1.1.apk"))) && NasFile(A + "/latest.json") == NasFile(Vol14 + "/latest.json") && !NasHas(A + "/notes.txt"), "1.4 copy: android-app has the same APK and latest.json (nothing else)");
            var cps = Logged().Where(l => l.StartsWith("ssh\tcp -- ")).ToList();
            Ok(cps.Count == 2 && cps[0].Contains("HallowPlaces-1.1.apk") && cps[1].Contains("latest.json") && NasHas(Vol14 + "/HallowPlaces-1.1.apk") && NasHas(Vol14 + "/latest.json") && !Directory.GetFiles(Win14(A), ".hallow-upload-*").Any(), "1.4 copy: copied (not moved), the APK first; the old ones stay; no upload leftovers");
            Ok(d.AppFolder == A && j.Steps.Last().Detail.Contains("can't tell them apart"), "1.4 copy: switched; the check says the same version can't prove which folder answered");
            Logged14("1.4 copying from the data volume", ctx);
        }

        static void Nothing14()
        {
            // the data volume can't be read without root, and there's no published copy: refused, nothing changed
            var s = Case14("volume4", "/volume4/@docker/volumes/unreadable/_data/app", false, null); var d = s.Service("places");
            var c = new Controller(new RealRunner(), new RealHttp(), new FakeGames(), s, false); c.Ssh.TrustOverride = true;
            File.Delete(LogFile);
            var p = Places14.Prepare(new Job(), c.Ssh, d);
            Ok(p.Error != null && p.Error.Contains("nothing to put in android-app") && p.Error.Contains("can't be read without root") && p.Error.Contains("Publish Hallow Places for Android"), "1.4: nothing to copy (no published copy, the volume unreadable): said so" + (p.Error == null ? "" : ""));
            Ok(!NasHas(P14 + "/android-app") && !Logged().Any(l => l.Contains("mkdir") || l.StartsWith("scp")), "1.4: ...and nothing was made");
            // the published copy makes it work even though the volume can't be read
            Publish14("1.2"); d.AppStaging = Stage14;
            var j = new Job(); var p2 = Places14.Prepare(j, c.Ssh, d);
            Ok(p2.Error == null && p2.Source == "pc" && p2.OldNote.Contains("without root") && Places14.Run(j, c.Ssh, c.Http, s, p2) && d.AppFolder == P14 + "/android-app", "1.4: with a published copy it works even when the data volume can't be read (the common UGOS case)");
        }

        static void Fail14()
        {
            var s = Case14("volume5", "/volume5/@docker/volumes/hallow-places-data/_data/app", true, "1.2"); var d = s.Service("places"); var ctx = Allow.Context(s);
            var c = new Controller(new RealRunner(), new RealHttp(), new FakeGames(), s, false); c.Ssh.TrustOverride = true;
            // Places doesn't come back: the override goes aside, Places restarts on the old folder, Settings unchanged
            File.Delete(LogFile); Flag("fail-health", true);
            var j = new Job(); var p = Places14.Prepare(j, c.Ssh, d); var ok = Places14.Run(j, c.Ssh, c.Http, s, p);
            Flag("fail-health", false);
            Ok(!ok && j.Failed && !p.Switched && d.AppFolder == Vol14 && d.OldAppFolder == "", "1.4 failed check: Settings keep the old folder");
            Ok(!NasHas(P14 + "/" + Places14.Override) && NasFile(P14 + "/.hallow-nas/undone-" + p.Stamp + "/" + Places14.Override) == Places14.OverrideText(d) && Logged().Count(l => l.Contains("compose up")) == 2 && j.Steps.Last().State == "done" && j.Steps.Last().Text.Contains("back on its old folder"),
                "1.4 failed check: the override is moved aside into .hallow-nas/undone-<time> (not deleted) and Places restarted without it");
            Ok(Places14.Served(c.Http, s, d, out ok) == "1.1" && NasHas(P14 + "/android-app/HallowPlaces-1.2.apk") && NasHas(Vol14 + "/HallowPlaces-1.1.apk"), "1.4 failed check: Places serves the old folder again; android-app and the old folder both kept");
            // docker compose fails: the same undo, the output shown
            File.Delete(LogFile); Flag("fail-compose", true);
            var j2 = new Job(); var p2 = Places14.Prepare(j2, c.Ssh, d); var ok2 = Places14.Run(j2, c.Ssh, c.Http, s, p2);
            Flag("fail-compose", false);
            Ok(!ok2 && p2.Source == "there" && j2.LogTail.Contains("failed to solve") && !NasHas(P14 + "/" + Places14.Override) && NasHas(P14 + "/.hallow-nas/undone-" + p2.Stamp + "/" + Places14.Override) && d.AppFolder == Vol14,
                "1.4 compose fails: its output is shown, the override goes aside again, Settings unchanged (android-app already had 1.2: nothing copied)");
            Logged14("1.4 the failed set-ups and their undo", ctx);
        }

        static void Own14()
        {
            var s = Case14("volume6", "/volume6/@docker/volumes/hallow-places-data/_data/app", true, "1.2"); var d = s.Service("places");
            var own = "services:\n  hallow-places:\n    ports:\n      - \"9091:8080\"\n";
            File.WriteAllText(Path.Combine(Win14(P14), Places14.Override), own);
            var c = new Controller(new RealRunner(), new RealHttp(), new FakeGames(), s, false); c.Ssh.TrustOverride = true;
            File.Delete(LogFile);
            var m = Places14.Read(c.Ssh, c.Http, s, d); var v = Places14.View(d, m);
            Ok(m.OverrideKind == "other" && v.Warn && !v.Offer && v.Text.Contains("your own docker-compose.override.yml") && v.Text.Contains("README"), "1.4: an override of your own: the status says to add the lines by hand (no button)");
            var p = Places14.Prepare(new Job(), c.Ssh, d);
            Ok(p.Error != null && p.Error.Contains(Places14.ByHand(d)) && NasFile(P14 + "/" + Places14.Override) == own && !NasHas(P14 + "/android-app") && !Logged().Any(l => l.Contains("mkdir") || l.StartsWith("scp") || l.Contains("mv --")),
                "1.4: ...and Set up refuses, showing the exact lines; your file is untouched and nothing is made");
            // with the lines added by hand it counts as set up, and Set up only fills the folder and switches
            File.WriteAllText(Path.Combine(Win14(P14), Places14.Override), own + "    environment:\n      APP_DIR: /app-updates\n    volumes:\n      - ./android-app:/app-updates:ro\n");
            var j = new Job(); var p2 = Places14.Prepare(j, c.Ssh, d);
            var ok = p2.Error == null && !p2.WriteOverride && Places14.Run(j, c.Ssh, c.Http, s, p2);
            Ok(ok && NasFile(P14 + "/" + Places14.Override).Contains("9091:8080") && d.AppFolder == P14 + "/android-app", "1.4: an override of your own with the lines: android-app is filled and used, your file is never rewritten");
        }

        static void Controller14()
        {
            var s = Case14("volume7", "/volume7/@docker/volumes/hallow-places-data/_data/app", true, "1.2"); var d = s.Service("places");
            var c = new Controller(new RealRunner(), new RealHttp(), new FakeGames(), s, false); c.Ssh.TrustOverride = true;
            c.Apply(c.Read(true));
            var st = c.State("places");
            Ok(st.Mount != null && Places14.View(d, st.Mount).Offer, "1.4 controller: the check reads the android-app state");
            File.Delete(LogFile);
            AskSpec seen = null; Ask.Answer = a => { seen = a; return false; };
            Ok(c.StartMount("places") == null, "1.4 controller: Set up starts");
            Pump(() => !c.Busy, 30000);
            Ok(seen != null && seen.Title == "Give Hallow Places the android-app folder?" && seen.Text.Contains("Writes docker-compose.override.yml") && c.Job.Cancelled && !NasHas(P14 + "/android-app") && !Logged().Any(l => l.Contains("mkdir") || l.StartsWith("scp")), "1.4 controller: Not now - nothing is changed on the NAS");
            Pump(() => !c.Checking, 20000);
            Ask.Answer = a => true;
            c.StartMount("places"); Pump(() => !c.Busy, 60000); Pump(() => !c.Checking, 20000);
            var saved = File.Exists(Path.Combine(Dir, "settings.json")) ? File.ReadAllText(Path.Combine(Dir, "settings.json")) : "";
            Ok(c.Job.Kind == "mount" && c.Job.Done && !c.Job.Failed && d.AppFolder == P14 + "/android-app" && saved.Contains("\"AppFolder\":\"" + P14 + "/android-app\"") && saved.Contains("\"OldAppFolder\":\"" + Vol14 + "\"") && c.Job.Summary.Contains("from android-app"),
                "1.4 controller: Set it up - the whole job runs, Settings are saved with android-app (and the old folder)");
            Ok(c.StartMount("nope") != null, "1.4 controller: an unknown service is refused");
            Ask.Answer = null;
            File.Delete(Path.Combine(Dir, "settings.json"));
        }

        static void View14()
        {
            var d = NasSettings.Fix(new NasSettings()).Service("places");
            Ok(Places14.View(d, null) == null && Places14.View(d, new MountState()) == null && Places14.View(d, new MountState { Problem = "x" }).Warn, "1.4 status: nothing without SSH or a Places folder; a problem is shown");
            var mv = Places14.View(d, new MountState { HasCompose = true, HasOverride = true, OverrideKind = "ours", ServedChecked = true });
            Ok(mv.Offer && mv.Button == "Use android-app" && mv.Text.Contains("Settings point at another folder") && mv.Text.Contains("serves no app release yet"), "1.4 status: mounted, but Settings point elsewhere - Use android-app");
            // every page builds with the android-app states (light and dark)
            bool okAll = true; string where = null;
            foreach (var light in new[] { false, true })
            {
                Look.IsLight = light; Program.LoadTheme(System.Windows.Application.Current);
                foreach (var mounted in new[] { false, true })
                    foreach (var page in new[] { "services", "settings" })
                    {
                        try
                        {
                            var c = Demo.Make(DemoCase.Healthy); ((DemoRunner)c.Ssh.R).Mounted = mounted; var pd = c.S.Service("places");
                            if (mounted) { pd.OldAppFolder = pd.AppFolder; pd.AppFolder = Places14.MountDir(pd); }
                            c.Apply(c.Read(true));
                            var st = c.State("places"); if (st == null || st.Mount == null || st.Mount.Mounted != mounted) throw new Exception("the made-up NAS's android-app state wasn't read");
                            var w = new MainWindow(c); c.Win = w; w.Go(page); w.Content.ToString(); w.ClosingForQuit = true; w.Close();
                            var runner = (DemoRunner)c.Ssh.R; var ctx = Allow.Context(c.S);
                            if (runner.Commands.Any(x => Allow.Check(x, ctx) != null)) throw new Exception("--snap sent a command off the allow-list: " + runner.Commands.First(x => Allow.Check(x, ctx) != null));
                        }
                        catch (Exception e) { okAll = false; where = page + "/" + mounted + ": " + e.Message; }
                    }
            }
            Look.IsLight = false; Program.LoadTheme(System.Windows.Application.Current);
            Ok(okAll, "1.4: Services and Settings build with android-app set up or not, in light and dark (--snap's commands allowed)" + (where != null ? " - " + where : ""));
        }
    }
}
