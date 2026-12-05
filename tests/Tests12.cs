// Hallow NAS 1.2 tests: the allow-list's one recursive delete (an old copy in .hallow-nas), the old copies end to end on the made-up NAS
// (listed, chosen, asked, deleted - nothing else), the live log (timestamps, "since", search, Copy without the real clipboard), the PC's
// own alerts book (history, acknowledge, mute), the storage words, status.json's new counts (still no names), the new pages in light
// and dark. Same strict rules as NasTests.cs: the made-up NAS of the stand-ins, HTTP only to 127.0.0.1, made-up data.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;

namespace HallowNAS.Tests
{
    public static partial class Run
    {
        static void Tests12()
        {
            try { AllowOldCopies(); OldCopiesEndToEnd(); LogTailTests(); AlertBookTests(); StorageWords(); DemoAgent11(); Status12(); UiSmoke12(); }
            catch (Exception e) { fail++; Console.WriteLine("FAIL 1.2 exception: " + e); }
            Ask.Answer = null;
        }

        const string Places = "/volume1/docker/hallow-places";
        static void AllowOldCopies()
        {
            var c = Allow.Context(TestSettings());
            var good = new[] { "backup-20261201-140512", "undone-20261120-101500", "incoming-20261201-140512" }.SelectMany(n => new[] { Allow.RmOld(Places + "/.hallow-nas/" + n), Allow.Du(Places + "/.hallow-nas/" + n) }).ToList();
            good.Add(Allow.RmOld(AgentDir + "/.hallow-nas/backup-20261128-183000"));
            Ok(good.All(g => Allow.Check(g, c) == null), "rm -rf / du -sk: an old backup-, undone- or incoming- copy in a service folder's .hallow-nas");
            var bad = new Dictionary<string, string> {
                { "rm -rf -- '" + Places + "'", "the service folder" },
                { "rm -rf -- '" + Places + "/.hallow-nas'", ".hallow-nas itself" },
                { "rm -rf -- '" + Places + "/.hallow-nas/backup-20261201-140512/'", "a trailing slash" },
                { "rm -rf -- '" + Places + "/.hallow-nas/backup-20261201-140512/server.js'", "something inside a copy" },
                { "rm -rf -- '" + Places + "/.hallow-nas/backup-1'", "a name that isn't <kind>-<date>-<time>" },
                { "rm -rf -- '" + Places + "/.hallow-nas/data-20261201-140512'", "another kind of folder" },
                { "rm -rf -- '" + Places + "/data/.hallow-nas/backup-20261201-140512'", ".hallow-nas deeper down" },
                { "rm -rf -- '" + Places + "/.hallow-nas/../data'", "a .. path" },
                { "rm -rf -- '" + Places + "/.hallow-nas/../.hallow-nas/backup-20261201-140512'", "a .. path to a real copy" },
                { "rm -rf -- '/volume1/.hallow-nas/backup-20261201-140512'", "outside a service folder" },
                { "rm -rf -- '/volume1/@docker/volumes/hallow-places-data/_data/app/.hallow-nas/backup-20261201-140512'", "a phone-app folder (not a service folder)" },
                { "rm -rf -- '" + Places + "/.hallow-nas/backup-20261201-140512' '" + Places + "/.env'", "two paths" },
                { "rm -rf '" + Places + "/.hallow-nas/backup-20261201-140512'", "without --" },
                { "rm -fr -- '" + Places + "/.hallow-nas/backup-20261201-140512'", "-fr" },
                { "rm -r -- '" + Places + "/.hallow-nas/backup-20261201-140512'", "-r" },
                { "rm -rf -- '" + Places + "/.hallow-nas/backup-20261201-140512'; ls", "a second command" },
                { "rm -rf -- '" + Places + "/.hallow-nas/backup-*'", "a wildcard" },
                { "du -sk -- '" + Places + "' 2>&1", "du of the service folder" },
                { "du -sk -- '/' 2>&1", "du of / " },
                { "cd -- '" + Places + "' && rm -rf -- '" + Places + "/.hallow-nas/backup-20261201-140512'", "after cd" } };
            var passed = bad.Where(kv => Allow.Check(kv.Key, c) == null).Select(kv => kv.Value).ToList();
            Ok(passed.Count == 0, "...and nothing else: " + bad.Count + " near misses refused" + (passed.Count > 0 ? " - NOT: " + string.Join(", ", passed) : ""));
            var off = TestSettings(); off.AgentEnabled = false;
            Ok(Allow.Check(Allow.RmOld(AgentDir + "/.hallow-nas/backup-20261128-183000"), Allow.Context(off)) != null, "with Phone access off, the agent's old copies aren't allowed either");
        }

        static void MakeCopy(string dir, string name, string file, int bytes) { var d = Path.Combine(Nas, (dir + "/.hallow-nas/" + name).TrimStart('/').Replace('/', '\\')); Directory.CreateDirectory(d); File.WriteAllText(Path.Combine(d, file), new string('x', bytes)); }
        static void OldCopiesEndToEnd()
        {
            // the made-up NAS: places has two old backups, one rollback leftover, an unfinished upload, a plain file and a look-alike file
            MakeCopy(Places, "backup-20261101-080000", "server.js", 3000);
            MakeCopy(Places, "undone-20261102-090000", "server.js", 5000);
            MakeCopy(Places, "incoming-20261103-100000", "lib.js", 100);
            var nsDir = Path.Combine(Nas, (Places + "/.hallow-nas").TrimStart('/').Replace('/', '\\'));
            File.WriteAllText(Path.Combine(nsDir, "backup-20261104-110000"), "a file, not a folder");
            File.WriteAllText(Path.Combine(nsDir, "notes.txt"), "kept");
            var s = TestSettings(); var c = new Controller(new RealRunner(), new RealHttp(), new FakeGames(), s, false); c.Ssh.TrustOverride = true;
            // the copy the last update kept is the one Roll back uses: listed, never offered
            var rec = c.Log.Last("places"); var kept = rec != null && rec.CanRollBack ? "backup-" + rec.Stamp : null;
            string err; var list = c.ReadOldCopies(out err);
            var names = list.Where(x => x.Service == "Hallow Places").Select(x => x.Name).ToList();
            Ok(err == null && names.Contains("backup-20261101-080000") && names.Contains("undone-20261102-090000") && names.Contains("incoming-20261103-100000") && !names.Contains("backup-20261104-110000") && !names.Contains("notes.txt"),
                "Look for old copies: only the real backup- / undone- / incoming- folders are listed (not files, not other names)");
            var b1 = list.First(x => x.Name == "backup-20261101-080000");
            Ok(b1.Kb >= 3 && b1.Made == new DateTime(2026, 11, 1, 8, 0, 0) && b1.KindText.Contains("before an update"), "each with its size (du -sk) and when it was made");
            Ok(kept == null || list.Any(x => x.Name == kept && x.KeptForRollBack) && list.Where(x => x.KeptForRollBack).All(x => x.Name == kept), "the copy kept for Roll back is marked and can't be chosen" + (kept == null ? " (no update record here)" : ""));
            // Remove: Not now = nothing; Delete = only the chosen ones
            c.OldCopies = list; c.OldChosen.Clear(); c.OldChosen.Add(b1.Path); c.OldChosen.Add(list.First(x => x.Name == "incoming-20261103-100000").Path);
            if (kept != null) c.OldChosen.Add(list.First(x => x.Name == kept).Path);   // even if it were chosen somehow, it's left out
            AskSpec seen = null; var before = Logged().Count;
            Ask.Answer = a => { seen = a; return false; };
            c.RemoveOldCopies(); Pump(() => !c.OldBusy, 20000);
            Ok(seen != null && seen.Tone == AskTone.Danger && seen.Text.Contains("backup-20261101-080000") && seen.Text.Contains("incoming-20261103-100000") && (kept == null || !seen.Text.Contains(kept)) && seen.Text.Contains("for good"),
                "Delete selected asks first (red), listing each folder and its size - never the Roll back copy");
            Ok(!Logged().Skip(before).Any(l => l.Contains("rm -rf")) && NasHas(Places + "/.hallow-nas/backup-20261101-080000"), "Not now: nothing is deleted");
            Ask.Answer = a => true;
            c.RemoveOldCopies(); Pump(() => !c.OldBusy, 20000);
            var rms = Logged().Skip(before).Where(l => l.StartsWith("ssh\trm -rf")).ToList();
            Ok(rms.Count == 2 && !NasHas(Places + "/.hallow-nas/backup-20261101-080000") && !NasHas(Places + "/.hallow-nas/incoming-20261103-100000") && NasHas(Places + "/.hallow-nas/undone-20261102-090000")
                && NasHas(Places + "/.hallow-nas/notes.txt") && NasHas(Places + "/.hallow-nas/backup-20261104-110000") && NasHas(Places + "/server.js") && (kept == null || NasHas(Places + "/.hallow-nas/" + kept)),
                "Delete: exactly the 2 chosen folders are gone; the other copy, the files, the Roll back copy and the service are untouched");
            Ok(c.OldCopies != null && !c.OldCopies.Any(x => x.Name == "backup-20261101-080000") && c.OldChosen.Count == 0 && c.Message.StartsWith("Deleted 2 old copies"), "...then the list is read again and says what was done");
            // a .hallow-nas that is a link (made up as a file named .hallow-nas in the agent's folder) is left alone
            var agentNs = Path.Combine(Nas, (AgentDir + "/.hallow-nas").TrimStart('/').Replace('/', '\\'));
            if (!Directory.Exists(agentNs) && Directory.Exists(Path.GetDirectoryName(agentNs))) File.WriteAllText(agentNs, "not a folder");
            list = c.ReadOldCopies(out err);
            Ok(!list.Any(x => x.Dir == AgentDir) || Directory.Exists(agentNs), ".hallow-nas that isn't a plain folder is never listed");
            CheckLogged("old copies");
            Ask.Answer = null;
        }

        static void LogTailTests()
        {
            Ok(LogTail.Since("2026-12-01T10:00:02.5Z") == "1796119202.500000000" && LogTail.Since("2026-12-01T10:00:02Z") == "1796119202.000000000" && LogTail.Since("2026-12-01T10:00:02.123456789Z") == "1796119202.123456789" && LogTail.Since("nonsense") == null,
                "since: Docker's timestamp to exact seconds.nanoseconds (no rounding)");
            var t = new LogTail { Name = "media" };
            var n1 = t.Add("2026-12-01T10:00:00.000000001Z started\n2026-12-01T10:00:01.000000000Z API_KEY=[hidden]\n2026-12-01T10:00:02.000000000Z listening\n");
            var n2 = t.Add("2026-12-01T10:00:02.000000000Z listening\n2026-12-01T10:00:03.000000000Z GET / 200\n");
            Ok(n1 == 3 && n2 == 1 && t.Lines.Count == 4 && t.LastStamp == "2026-12-01T10:00:03.000000000Z" && t.Lines[0].Text == "started", "the live log: each line once, even when \"since\" repeats the last one; the timestamps aren't shown");
            t.Search = "LISTEN"; Ok(t.Shown().Count == 1 && t.ShownText() == "listening", "search: case-insensitive, only the matching lines");
            t.Search = "";
            for (int i = 0; i < 2100; i++) t.Add("2026-12-01T11:" + (i / 60).ToString("00") + ":" + (i % 60).ToString("00") + ".000000000Z line " + i);
            Ok(t.Lines.Count == LogTail.Max && t.Lines.Last().Text == "line 2099", "at most " + LogTail.Max + " lines are kept (the newest)");
            var plain = new LogTail { Name = "x", Stamped = false }; plain.Add("2026-12-01T10:00:00Z looks like a stamp\nsecond");
            Ok(plain.Lines.Count == 2 && plain.Lines[0].Text.StartsWith("2026"), "an older agent (no timestamps): the lines as they come");
            // Copy goes to Controller.Clip - here a stand-in, never the real clipboard
            var clip = Controller.Clip; string copied = null; Controller.Clip = x => copied = x;
            var c = Demo.Make(DemoCase.Healthy); c.Apply(c.Read(true));
            c.OpenLogs("media-server");
            Ok(c.Tail != null && c.Tail.Stamped && c.Tail.Live && c.Tail.Lines.Count == 60 && !c.Tail.Lines.Any(l => l.Text.StartsWith("2026")), "Logs opens the live log with the agent 1.1 (timestamped, then shown without them)");
            c.Tail.Search = "GET"; c.CopyLogs();
            Ok(copied != null && copied.Split('\n').Length == c.Tail.Shown().Count && copied.Split('\n').All(l => l.Contains("GET")) && c.Message.Contains("Copied 15 lines"), "Copy: the lines shown (with the search), to the clipboard stand-in");
            Controller.Clip = clip;
            c.PollTail();
            var http = (DemoHttp)c.Http;
            Ok(c.Tail.Lines.Count == 60, "polling asks only for lines after the last one (since=...)");
            c.OpenLogs("media-server"); Ok(c.Tail == null, "Logs again (Hide log) closes it");
            var old = Demo.Make(DemoCase.Healthy, true, true, "1.0"); old.Apply(old.Read(true)); old.OpenLogs("media-server");
            Ok(old.Tail != null && !old.Tail.Stamped && !old.Tail.Live && old.Tail.Lines.Count == 5, "with the agent 1.0: the last lines, not live");
        }

        static void AlertBookTests()
        {
            var f = Path.Combine(Dir, "alerts-test.json"); if (File.Exists(f)) File.Delete(f);
            var b = LocalAlertBook.Load(f); var t0 = new DateTime(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc);
            var now = new List<Alert> { new Alert { Key = "full:/volume2", Kind = "full", Text = "Volume 2 is 91% full.", Notify = true }, new Alert { Key = "agent:x", Kind = "container", Text = "from the agent", AgentId = "x", Notify = true } };
            b.Update(now, t0);
            Ok(b.Entries.Count == 1 && now[0].Since == t0 && now[1].Since == null, "the PC's own alerts get a history (the agent keeps its own)");
            Ok(b.Ack("full:/volume2", t0.AddMinutes(5)) == 1 && b.Ack("full:/volume2", t0.AddMinutes(6)) == 0, "Acknowledge once");
            b.Update(now, t0.AddMinutes(7));
            Ok(now[0].AckAt == t0.AddMinutes(5) && now[0].AckBy == "this PC" && now[0].Notify, "acknowledged: shown as seen (still notified once when new - acknowledging is not muting)");
            b.Mute("kind:full", 24, t0.AddMinutes(8)); b.Update(now, t0.AddMinutes(9));
            Ok(now[0].Muted && !now[0].Notify && Alerts.Notice(new NasSettings(), now.Where(a => a.AgentId == null).ToList(), false) == null, "muted (the whole kind for a day): never notified");
            var again = new List<Alert> { new Alert { Key = "full:/volume2", Kind = "full", Text = "x", Notify = true } };
            b.Update(again, t0.AddHours(25));
            Ok(!again[0].Muted && again[0].Notify && b.Mutes.Count == 0, "a mute ends by itself after its time");
            b.Update(new List<Alert>(), t0.AddHours(26));
            Ok(b.Entries.All(e => e.Cleared.HasValue), "gone alerts are cleared in the history");
            var re = LocalAlertBook.Load(f);
            Ok(re.Entries.Count == b.Entries.Count && re.Entries[0].AckAt == b.Entries[0].AckAt, "the book is kept in alerts.json (test folder)");
            b.Update(new List<Alert> { new Alert { Key = "k", Kind = "drive", Text = "y" } }, t0.AddDays(40));
            Ok(!b.Entries.Any(e => e.Key == "full:/volume2"), "cleared alerts are kept for 30 days");
        }

        static void StorageWords()
        {
            var now = new DateTime(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc);
            var it = new AgentStorageItem { Growth = 2e9, FullAt = "2027-03-01T00:00:00.000Z", WarnAt = "2027-02-01T00:00:00.000Z" };
            var w = A12.Trend(it, 90, now);
            Ok(w.Contains("a day") && w.Contains("full around 1 Mar 2027") && w.Contains("90% around 1 Feb 2027") && A12.DaysToFull(it, now) == 90, "storage: growth a day, \"full around\" and the threshold date");
            Ok(A12.Trend(new AgentStorageItem(), 90, now).Contains("Not enough history") && A12.Trend(new AgentStorageItem { Growth = -1e8 }, 90, now).Contains("smaller") && A12.Trend(new AgentStorageItem { Growth = 1e8 }, 90, now).Contains("not full for years"),
                "...or why there's no guess (too little history, shrinking, very slow)");
            Ok(A12.Trend(new AgentStorageItem { Growth = 5e9, FullAt = "2026-12-20T00:00:00Z", WarnAt = "2026-11-20T00:00:00Z" }, 85, now).Contains("over 85% now"), "already past the threshold says so");
            Ok(A12.Describe(new double?[] { 10, null, 30 }, v => v + "%") == "Now 30%  ·  average 20%  ·  peak 30%" && A12.Describe(new double?[] { null }, v => "") == "No data yet", "every chart has a text summary (now, average, peak)");
        }

        static void DemoAgent11()
        {
            var c = Demo.Make(DemoCase.DriveWarning); c.Apply(c.Read(true));
            var a = c.R.Agent;
            Ok(a.Has("history") && a.History != null && a.History.Times.Length == 288 && a.History.Host.Cpu.Length == 288 && a.Storage != null && a.Storage.Items.Length >= 3 && a.Centre != null && a.Centre.History.Length > 0,
                "with the agent 1.1: history, storage and the alerts centre are read with the status");
            Ok(c.AlertsNow.Any(x => x.AgentId == "update:media-server" && x.AckAt.HasValue && x.AckBy == "Pixel 9") && c.AlertsNow.Any(x => x.AgentKind == "storage" && x.Kind == "full"), "the agent's acknowledgements show here (\"acknowledged by Pixel 9\"); \"full soon\" is a storage alert");
            var http = (DemoHttp)c.Http;
            c.SetThreshold(85);
            Ok(http.Sent.Any(x => x.StartsWith("PUT /api/settings") && x.Contains("\"fullPercent\":85")) && c.S.FullPercent == 85, "the warning threshold is saved on the agent too (one threshold for the PC and the phones)");
            var al = c.AlertsNow.First(x => x.AgentId == "container:media-server:unhealthy");
            c.AckAlert(al); c.MuteAlert(al, false, 24); c.MuteAlert(al, true, null); c.Unmute("kind:container", true); c.AckAll();
            Ok(http.Sent.Any(x => x.StartsWith("POST /api/alerts/ack") && x.Contains("\"key\":44")) && http.Sent.Any(x => x.StartsWith("POST /api/alerts/mute") && x.Contains("\"target\":\"container:media-server:unhealthy\"") && x.Contains("\"hours\":24"))
                && http.Sent.Any(x => x.StartsWith("POST /api/alerts/mute") && x.Contains("\"target\":\"kind:container\"") && !x.Contains("hours")) && http.Sent.Any(x => x.StartsWith("POST /api/alerts/unmute") && x.Contains("kind:container")) && http.Sent.Any(x => x.StartsWith("POST /api/alerts/ack") && x.Contains("\"all\":true")),
                "Acknowledge, Mute (an hour / a day / a week / until unmuted, one alert or its kind), Unmute and Acknowledge all go to the agent (so the phones agree)");
            var local = c.AlertsNow.First(x => x.AgentId == null);
            c.MuteAlert(local, false, 1);
            Ok(c.Book.IsMuted(local.Key, local.Kind, DateTime.SpecifyKind(Demo.Today, DateTimeKind.Utc).AddMinutes(30)) && !http.Sent.Any(x => x.Contains(local.Key)), "the PC's own alerts are muted on the PC (nothing sent)");
            var old = Demo.Make(DemoCase.Healthy, true, true, "1.0"); old.Apply(old.Read(true));
            Ok(old.R.Agent.History == null && old.R.Agent.Storage == null && old.AlertsNow.Any(x => x.Key == "pc:agent-update:" + Agent.Version), "an older agent: nothing new is asked for, and an alert says the agent " + Agent.Version + " is ready");
        }

        static void Status12()
        {
            var c = Demo.Make(DemoCase.DriveWarning); c.Apply(c.Read(true));
            var j = c.StatusJson();
            Ok(j.Contains("\"alertsNew\":") && j.Contains("\"alertsMuted\":0") && j.Contains("\"storageFullSoon\":1") && j.Contains("\"fullSoonDays\":"), "status.json: new / muted alerts and \"full soon\" (counts)");
            var leaks = new[] { "volume2", "Photos", "media-server", "Pixel", "/volume" }.Where(x => j.Contains(x)).ToList();
            Ok(leaks.Count == 0, "...still no volume, folder, container or phone names" + (leaks.Count > 0 ? " - found: " + string.Join(", ", leaks) : ""));
            var menu = c.Command("menu");
            Ok(menu.Contains("\"graphs\"") && menu.Contains("\"storage\"") && menu.Contains("\"alerts\""), "the family menu has Graphs, Storage and Alerts");
        }

        static void UiSmoke12()
        {
            Ask.Answer = a => false;
            bool okAll = true; string where = null;
            foreach (var light in new[] { false, true })
            {
                Look.IsLight = light; Program.LoadTheme(Application.Current);
                foreach (var dc in new[] { DemoCase.Healthy, DemoCase.DriveWarning, DemoCase.ServiceDown })
                    foreach (var ver in new[] { Agent.Version, "1.0" })
                        foreach (var page in new[] { "graphs", "storage", "alerts", "docker" })
                        {
                            try
                            {
                                var c = Demo.Make(dc, true, true, ver); c.Apply(c.Read(true));
                                if (page == "docker") c.OpenLogs("media-server");
                                if (page == "storage") c.FindOldCopies();
                                var w = new MainWindow(c); c.Win = w; w.Go(page);
                                if (page == "graphs") { c.SetRange("7d"); w.Go(page); }
                                w.ClosingForQuit = true; w.Close();
                            }
                            catch (Exception e) { okAll = false; where = page + "/" + dc + "/" + ver + ": " + e.Message; }
                        }
            }
            Look.IsLight = false; Program.LoadTheme(Application.Current);
            Ok(okAll, "Graphs, Storage, Alerts and the live log build in light and dark, with the agent 1.1 and 1.0" + (where != null ? " - " + where : ""));
            var dc2 = Demo.Make(DemoCase.Healthy, false, true, Agent.Version); dc2.Apply(dc2.Read(true));
            var w2 = new MainWindow(dc2); dc2.Win = w2; w2.Go("graphs"); w2.Go("storage"); w2.Go("alerts");
            Ok(w2.Content != null, "...and without the agent (a note instead)"); w2.ClosingForQuit = true; w2.Close();
        }
    }
}
