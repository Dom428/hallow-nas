// Hallow NAS 1.3 tests: this PC's own history for the Drive temperature and Service response graphs (History13.cs) - recording, one
// sample per 5 minutes, the 7-day cap, gaps where a service was down, the file round trip (atomic, no .tmp left), a 1.2 data folder
// without graphs.json, nothing private in the file, and both charts built and drawn for 24 hours and 7 days from the made-up history.
// Same strict rules as NasTests.cs: made-up data only, files only in the test folder, HTTP only to the stand-ins on 127.0.0.1.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace HallowNAS.Tests
{
    public static partial class Run
    {
        static void Tests13()
        {
            try { Record13(); Thin13(); Cap13(); Gaps13(); File13(); Old12Folder13(); Private13(); Charts13(); UiSmoke13(); }
            catch (Exception e) { fail++; Console.WriteLine("FAIL 1.3 exception: " + e); }
            Ask.Answer = null;
        }

        const long Min = 60000L;
        static readonly long T0 = (long)(new DateTime(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc) - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds;

        // a made-up check: two drives over SSH (and one listed by a by-id path with a serial number in it), Places answering, Assist down,
        // a third service that isn't on the NAS
        static Reading Check13(int placesMs, bool assistDown)
        {
            var s = NasSettings.Fix(new NasSettings());
            var r = new Reading { Reached = true };
            r.Drives.Add(new DriveInfo2 { Device = "/dev/sata1", Model = "Made-up HDD 8TB", TempC = 36 });
            r.Drives.Add(new DriveInfo2 { Device = "/dev/nvme0", Model = "Made-up NVMe 1TB", TempC = 44 });
            r.Drives.Add(new DriveInfo2 { Device = "/dev/disk/by-id/ata-MADEUP_HDD_WD-SERIAL1234567", TempC = 39 });
            r.Drives.Add(new DriveInfo2 { Device = "/dev/sata2", TempC = -1 });   // no temperature: no sample
            var running = new ContainerInfo { Name = "x", State = "running" };
            r.Services.Add(new ServiceState { Def = s.Service("places"), Container = running, DockerKnown = true, Local = new HealthResult { Ok = true, Version = "1.3", Ms = placesMs } });
            r.Services.Add(new ServiceState { Def = s.Service("assist"), Container = running, DockerKnown = true, Local = assistDown ? new HealthResult { Error = "no answer", Ms = 6000 } : new HealthResult { Ok = true, Ms = 30 } });
            r.Services.Add(new ServiceState { Def = new ServiceDef { Key = "later", Name = "Not there yet" }, DockerKnown = true, Local = new HealthResult { Error = "no answer" } });
            return r;
        }
        static PcSeries Ser(List<PcSeries> g, string k) { return g.FirstOrDefault(x => x.Key == k); }

        static void Record13()
        {
            var h = new PcHistory(null);
            var n = h.Record(Check13(21, true), T0);
            Ok(n == 4 && h.Drives.Select(x => x.Key).OrderBy(x => x).SequenceEqual(new[] { "nvme0", "sata1" }) && Ser(h.Drives, "sata1").V.Single() == 36 && Ser(h.Drives, "nvme0").V.Single() == 44,
                "1.3 recording: each drive's temperature by its name (sata1, nvme0) - not one listed by a serial-number path, not one without a temperature");
            Ok(Ser(h.Services, "places").V.Single() == 21 && Ser(h.Services, "assist").V.Single() == PcHistory.Down && Ser(h.Services, "later") == null,
                "1.3 recording: Places' response time in ms, Assist down (-1), a service that isn't on the NAS not kept");
            var a = new Reading { Agent = new AgentReading { Status = new AgentStatus { Drives = new[] { new AgentDrive { Name = "sata1", Temp = 37 }, new AgentDrive { Name = "sda", Temp = null } } } } };
            var h2 = new PcHistory(null); h2.Record(a, T0);
            Ok(h2.Drives.Count == 1 && Ser(h2.Drives, "sata1").V.Single() == 37, "1.3 recording: without smartctl over SSH, the agent's drive temperatures");
            Ok(PcHistory.DriveKey("/dev/sata1") == "sata1" && PcHistory.DriveKey("/dev/nvme0n1") == "nvme0n1" && PcHistory.DriveKey("sda") == "sda" && PcHistory.DriveKey("/dev/disk/by-id/ata-X_WD-ABC123") == null && PcHistory.DriveKey("192.168.1.20") == null,
                "1.3 drive names: sata1, nvme0n1, sda kept; a by-id name or an address refused");
        }

        static void Thin13()
        {
            var h = new PcHistory(null);
            h.Record(Check13(20, false), T0);
            var n2 = h.Record(Check13(25, false), T0 + 2 * Min);
            var n3 = h.Record(Check13(30, false), T0 + 4 * Min + 59000);
            var n4 = h.Record(Check13(35, false), T0 + 5 * Min);
            var pl = Ser(h.Services, "places");
            Ok(n2 == 0 && n3 == 0 && n4 == 4 && pl.T.SequenceEqual(new[] { T0, T0 + 5 * Min }) && pl.V.SequenceEqual(new[] { 20, 35 }), "1.3 thinning: at most one sample per 5 minutes per series (2 and 4:59 later kept nothing, 5 minutes later one)");
            h.Record(Check13(40, false), T0 - 60 * Min);   // the PC's clock went back an hour
            Ok(pl.T.Count == 1 && pl.T[0] == T0 - 60 * Min, "1.3 thinning: when the clock goes back, the samples 'from the future' go");
        }

        static void Cap13()
        {
            var h = new PcHistory(null);
            long now = T0 + 9 * 1440 * Min;
            for (long t = T0; t <= now; t += 5 * Min) h.Add(h.Services, "places", t, 20);
            h.Add(h.Drives, "sata9", T0, 30);   // a drive that went away 9 days ago
            h.Trim(now);
            var pl = Ser(h.Services, "places");
            Ok(pl.T.First() >= now - 7 * 1440 * Min && pl.T.Count <= 7 * 288 + 1 && pl.T.Count <= PcHistory.MaxPoints && Ser(h.Drives, "sata9") == null, "1.3 cap: 7 days (" + pl.T.Count + " samples), a series with nothing in 7 days removed");
            var big = new PcHistory(null); for (int i = 0; i < 40; i++) big.Add(big.Drives, "sd" + (char)('a' + i % 26) + (i / 26), T0, 30);
            Ok(big.Drives.Count == PcHistory.MaxSeries, "1.3 cap: at most " + PcHistory.MaxSeries + " drives / services");
            var many = new PcHistory(null); for (int i = 0; i < 2500; i++) { var s = Ser(many.Services, "places"); if (s == null) { many.Add(many.Services, "places", T0, 1); s = Ser(many.Services, "places"); } else { s.T.Add(T0 + i * Min); s.V.Add(1); } }
            many.Trim(T0 + 2500 * Min);
            Ok(Ser(many.Services, "places").T.Count == PcHistory.MaxPoints, "1.3 cap: at most " + PcHistory.MaxPoints + " samples per series (even from a hand-made file)");
        }

        static void Gaps13()
        {
            var h = new PcHistory(null);
            // Places every 15 minutes for 3 hours, down for the 2 checks at 1:00 and 1:15
            for (int i = 0; i <= 12; i++) h.Add(h.Services, "places", T0 + i * 15 * Min, i == 4 || i == 5 ? PcHistory.Down : 20 + i);
            var c = PcHistory.Build(h.Services, "24h", T0 + 180 * Min);
            var v = c.Values[0]; Func<int, int> at = m => (int)((T0 + m * Min - c.Times[0]) / (5 * Min));
            Ok(c.Enough && c.Times[0] == T0 && v[at(0)] == 20 && v[at(5)].HasValue && v[at(10)].HasValue && v[at(30)].HasValue, "1.3 graph: starts at the first sample; checks 15 minutes apart are joined into one line");
            Ok(!v[at(60)].HasValue && !v[at(70)].HasValue && !v[at(80)].HasValue && v[at(90)].HasValue && c.Downs[0] == 2, "1.3 graph: a gap where Places was down (and up to the next check), 'down in 2 checks'");
            var g = new PcHistory(null); g.Add(g.Drives, "sata1", T0, 30); g.Add(g.Drives, "sata1", T0 + 8 * 60 * Min, 34);
            var gc = PcHistory.Build(g.Drives, "24h", T0 + 8 * 60 * Min);
            Ok(gc.Values[0].Count(x => x.HasValue) == 2, "1.3 graph: 8 hours without checks (the PC was off) is a gap, not a made-up line");
            var w = PcHistory.Build(h.Services, "7d", T0 + 180 * Min);
            Ok(w.Times.Length == 4 && !w.Values[0][1].HasValue && w.Values[0][0].HasValue, "1.3 graph, 7 days: hourly steps, the hour with the outage is a gap");
        }

        static void File13()
        {
            var f = Path.Combine(Dir, "graphs13", "graphs.json");
            var h = new PcHistory(f); h.Record(Check13(21, true), T0); h.Record(Check13(23, false), T0 + 5 * Min);
            var back = PcHistory.Load(f);
            Ok(File.Exists(f) && !File.Exists(f + ".tmp") && Ser(back.Services, "places").V.SequenceEqual(new[] { 21, 23 }) && Ser(back.Services, "assist").V.SequenceEqual(new[] { PcHistory.Down, 30 }) && Ser(back.Drives, "sata1").T.SequenceEqual(new[] { T0, T0 + 5 * Min }),
                "1.3 file: graphs.json written (a .tmp, then replaced - none left) and read back the same");
            h.Record(Check13(25, false), T0 + 10 * Min);
            Ok(PcHistory.Load(f).Services.First(x => x.Key == "places").V.Count == 3 && !File.Exists(f + ".tmp"), "1.3 file: replaced on the next check");
            File.WriteAllText(f, "{ not json");
            var broken = PcHistory.Load(f);
            Ok(broken.Drives.Count == 0 && broken.Services.Count == 0, "1.3 file: a broken file starts again (it's only graphs)");
            File.WriteAllText(f, "{\"Format\":1,\"Drives\":[{\"Key\":\"192.168.1.20\",\"T\":[1],\"V\":[30]},{\"Key\":\"sata1\",\"T\":[5,3,9],\"V\":[30,31]}],\"Services\":null}");
            var hand = PcHistory.Load(f);
            Ok(hand.Drives.Count == 1 && hand.Drives[0].T.SequenceEqual(new long[] { 5 }) && hand.Services.Count == 0, "1.3 file: a hand-edited file is cleaned (no odd names, times in order, no extra times)");
            var frozen = new PcHistory(Path.Combine(Dir, "graphs13", "frozen.json")); NasSettings.Frozen = true;
            try { frozen.Record(Check13(20, false), T0); } finally { NasSettings.Frozen = false; }
            Ok(!File.Exists(Path.Combine(Dir, "graphs13", "frozen.json")), "1.3 file: nothing written while frozen (--snap)");
        }

        static void Old12Folder13()
        {
            // a 1.2 folder: settings.json and alerts.json, no graphs.json
            var d = Path.Combine(Dir, "old12"); Directory.CreateDirectory(d);
            File.WriteAllText(Path.Combine(d, "settings.json"), "{\"NasName\":\"Old NAS\",\"CheckMinutes\":15}");
            var h = PcHistory.Load(Path.Combine(d, "graphs.json"));
            var c = PcHistory.Build(h.Drives, "24h", T0);
            Ok(h.Drives.Count == 0 && h.Services.Count == 0 && !c.Enough && c.Times.Length == 0, "1.3 a 1.2 data folder without graphs.json: no history, 'Not enough history yet'");
            h.Record(Check13(20, false), T0);
            Ok(File.Exists(Path.Combine(d, "graphs.json")) && !PcHistory.Build(h.Drives, "24h", T0).Enough, "...the first check makes graphs.json; one sample is still not enough");
            h.Record(Check13(22, false), T0 + 15 * Min);
            Ok(PcHistory.Build(h.Drives, "24h", T0 + 15 * Min).Enough && PcHistory.Build(h.Services, "7d", T0 + 15 * Min).Times.Length >= 1, "...two checks make a graph");
        }

        static void Private13()
        {
            var f = Path.Combine(Dir, "graphs13", "private.json");
            var h = new PcHistory(f); var r = Check13(20, true);
            r.Agent = new AgentReading { Status = new AgentStatus { Drives = new[] { new AgentDrive { Name = "ata-MADEUP_WD-SERIAL7654321", Model = "Made-up", Temp = 40 } } } };
            h.Record(r, T0);
            var text = File.ReadAllText(f);
            var lower = text.Replace("\"Key\"", "").ToLowerInvariant();   // the field name "Key" is a series name, not a key
            var bad = new[] { "192.168", "127.0.0.1", "serial", "made-up", "password", "key", "tester", "token", "http", "@" }.Where(x => lower.Contains(x)).ToList();
            Ok(bad.Count == 0 && text.Contains("sata1") && text.Contains("places"), "1.3 file: only names, times and numbers - no address, serial number, model, password, key or token" + (bad.Count > 0 ? " - found: " + string.Join(", ", bad) : ""));
            // the app's own graphs.json from the end-to-end checks above (the made-up NAS at 127.0.0.1, account tester, a key file)
            var app = Path.Combine(Dir, "graphs.json");
            var at = File.Exists(app) ? File.ReadAllText(app) : null;
            Ok(at != null && at.Contains("places") && !at.Contains("127.0.0.1") && !at.Contains("tester") && !at.Contains("test_key") && !at.Contains(Dir.Replace("\\", "\\\\")), "1.3 the checks in this test run kept history in the test folder's graphs.json - without the address, account or key file");
        }

        static void Charts13()
        {
            var demo = Demo13.History(DemoCase.Healthy); var c = Demo.Make(DemoCase.Healthy); var now = c.NowMs;
            var d24 = PcHistory.Build(demo.Drives, "24h", now); var d7 = PcHistory.Build(demo.Drives, "7d", now);
            var s24 = PcHistory.Build(demo.Services, "24h", now); var s7 = PcHistory.Build(demo.Services, "7d", now);
            Ok(d24.Enough && d24.Keys.SequenceEqual(new[] { "nvme0", "sata1", "sata2" }) && d24.Times.Length == 289 && d24.Values.All(v => v.Length == 289 && v.Count(x => x.HasValue) > 150),
                "1.3 chart from the made-up history, 24 hours: 3 drives, 5-minute steps, a line most of the day (" + (d24.Values.Count == 0 ? 0 : d24.Values[0].Count(x => x.HasValue)) + " of 289)");
            Ok(d7.Enough && d7.Times.Length >= 90 && d7.Times.Length <= 98 && d7.Times[1] - d7.Times[0] == 3600000L && d7.Values.All(v => v.Any(x => !x.HasValue)), "1.3 chart, 7 days: hourly steps from the first of the 4 days, gaps for the nights the PC slept");
            Ok(s24.Enough && s7.Enough && s7.Keys.SequenceEqual(new[] { "assist", "places" }) && s7.Downs[1] == 3 && s7.Downs[0] == 0, "1.3 Service response, 7 days: Assist and Places, Places' outage counted");
            var down = PcHistory.Build(Demo13.History(DemoCase.ServiceDown).Services, "24h", now);
            Ok(down.Downs[0] == 4 && !down.Values[0][down.Values[0].Length - 1].HasValue, "1.3 Service response with Assist down: its line ends in a gap");
            // drawn: the 1.2 line chart with these values, a threshold at the warning temperature
            foreach (var pc in new[] { d24, d7 })
            {
                var ch = new LineChart { Times = pc.Times, Threshold = PcHistory.HotC, ThresholdLabel = "hot", LongRange = pc == d7, Local = false, Width = 600, Height = 150 };
                for (int i = 0; i < pc.Keys.Count; i++) ch.Series.Add(new ChartSeries { Name = pc.Keys[i], Values = pc.Values[i] });
                ch.Measure(new Size(600, 150)); ch.Arrange(new Rect(0, 0, 600, 150));
                var bmp = new RenderTargetBitmap(600, 150, 96, 96, PixelFormats.Pbgra32); bmp.Render(ch);
                var px = new byte[600 * 150 * 4]; bmp.CopyPixels(px, 600 * 4, 0); int lit = 0; for (int i = 3; i < px.Length; i += 4) if (px[i] > 0) lit++;
                Ok(lit > 2000 && ch.Top() >= PcHistory.HotC, "1.3 Drive temperature chart draws (" + (pc == d24 ? "24 hours" : "7 days") + ", " + lit + " pixels), its scale reaches the " + PcHistory.HotC + " °C line");
            }
            Ok(DriveInfo2.HotC == 60 && new DriveInfo2 { TempC = 60 }.Warning && !new DriveInfo2 { TempC = 59 }.Warning, "1.3 the graph's warning line is the drive list's own 'hot': 60 °C");
        }

        static List<object> Tree(object o)
        {
            var l = new List<object> { o }; var d = o as DependencyObject;
            if (d != null) foreach (var ch in LogicalTreeHelper.GetChildren(d)) l.AddRange(Tree(ch));
            return l;
        }
        static bool HasText(object root, string s) { return Tree(root).OfType<TextBlock>().Any(t => (t.Text ?? "").Contains(s) || t.Inlines.OfType<System.Windows.Documents.Run>().Any(r => (r.Text ?? "").Contains(s))); }

        static void UiSmoke13()
        {
            Ask.Answer = a => false;
            bool okAll = true; string where = null;
            foreach (var light in new[] { false, true })
            {
                Look.IsLight = light; Program.LoadTheme(Application.Current);
                foreach (var dc in new[] { DemoCase.Healthy, DemoCase.DriveWarning, DemoCase.ServiceDown })
                    foreach (var range in new[] { "24h", "7d" })
                        foreach (var page in new[] { "dashboard", "services" })
                        {
                            try
                            {
                                var c = Demo.Make(dc); c.Apply(c.Read(true)); c.SetPcRange(range);
                                var w = new MainWindow(c); c.Win = w; w.Go(page);
                                var charts = Tree(w.Content).OfType<LineChart>().ToList();
                                var title = page == "dashboard" ? "DRIVE TEMPERATURE" : "SERVICE RESPONSE";
                                if (charts.Count != 1 || !HasText(w.Content, title) || page == "dashboard" && charts[0].Threshold != PcHistory.HotC || charts[0].LongRange != (range == "7d") || charts[0].Series.Count != (page == "dashboard" ? 3 : 2))
                                { okAll = false; where = page + "/" + dc + "/" + range + ": " + charts.Count + " charts"; }
                                w.ClosingForQuit = true; w.Close();
                            }
                            catch (Exception e) { okAll = false; where = page + "/" + dc + "/" + range + ": " + e.Message; }
                        }
            }
            Look.IsLight = false; Program.LoadTheme(Application.Current);
            Ok(okAll, "1.3 the Overview's Drive temperature and the Services page's Service response build in light and dark, 24 hours and 7 days" + (where != null ? " - " + where : ""));
            var n = Demo.Make(DemoCase.Healthy); n.Apply(n.Read(true)); n.PcHist = new PcHistory(null); n.PcHist.Add(n.PcHist.Drives, "sata1", n.NowMs, 36);
            var nw = new MainWindow(n); n.Win = nw; nw.Go("dashboard"); var okA = HasText(nw.Content, "Not enough history yet") && Tree(nw.Content).OfType<LineChart>().Count() == 0;
            nw.Go("services"); var okB = HasText(nw.Content, "Not enough history yet");
            Ok(okA && okB, "1.3 with one check only: 'Not enough history yet' on both pages, no empty chart"); nw.ClosingForQuit = true; nw.Close();
            var m = Demo.Make(DemoCase.Healthy); m.Apply(m.Read(true)); var before = m.PcHist.Services.First(x => x.Key == "places").T.Count; m.Apply(m.Read(true));
            Ok(m.PcHist.Services.First(x => x.Key == "places").T.Count == before, "1.3 --snap keeps nothing (its history is made up)");
        }
    }
}
