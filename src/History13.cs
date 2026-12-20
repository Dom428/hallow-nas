// Hallow NAS 1.3 - this PC's own history for two graphs: each drive's temperature and each Hallow service's response time.
// Every check Hallow NAS already does (smartctl over SSH, or the agent's drives; the services' /healthz) keeps one sample per series:
//   %APPDATA%\HallowNAS\graphs.json   on this PC only, written atomically (a .tmp, then replaced), never sent anywhere
// Capped: 7 days, at most one sample per 5 minutes per series, at most 2100 samples per series and 24 series per kind.
// What's in it: a drive's name as the NAS calls it (sata1, nvme0 - its slot, never its serial number or model), a service's key
// (places, assist), times and numbers. Never a password, a key, an address or a serial number.
// A service that was down is kept as -1, so its line has a gap there.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace HallowNAS
{
    public class PcSeries { public string Key; public List<long> T = new List<long>(); public List<int> V = new List<int>(); }   // V: °C or ms; -1 = down

    public class PcHistoryFile { public int Format = 1; public List<PcSeries> Drives = new List<PcSeries>(), Services = new List<PcSeries>(); }

    // what a chart draws: one shared time axis and one row of values per series (null = a gap)
    public class PcChart { public long[] Times; public List<string> Keys = new List<string>(); public List<double?[]> Values = new List<double?[]>(); public List<int> Downs = new List<int>(); public int MostSamples; public bool Enough { get { return MostSamples >= 2 && Times != null && Times.Length >= 2; } } }

    public class PcHistory
    {
        public const int StepMinutes = 5, KeepDays = 7, MaxPoints = 2100, MaxSeries = 24, Down = -1;
        public const int HotC = DriveInfo2.HotC;   // the same warning temperature the drive list uses
        static readonly long StepMs = StepMinutes * 60000L, KeepMs = KeepDays * 86400000L;
        readonly string file;
        public List<PcSeries> Drives = new List<PcSeries>(), Services = new List<PcSeries>();
        public PcHistory(string path) { file = path; }
        public string FilePath { get { return file; } }

        public static PcHistory Load(string path)
        {
            var h = new PcHistory(path);
            try
            {
                if (path != null && File.Exists(path))
                {
                    var f = new JavaScriptSerializer { MaxJsonLength = 32 * 1024 * 1024 }.Deserialize<PcHistoryFile>(File.ReadAllText(path));
                    if (f != null) { h.Drives = Clean(f.Drives); h.Services = Clean(f.Services); }
                }
            }
            catch { h.Drives = new List<PcSeries>(); h.Services = new List<PcSeries>(); }   // a broken file: start again (it's only graphs)
            return h;
        }
        static List<PcSeries> Clean(List<PcSeries> l)
        {
            var o = new List<PcSeries>();
            foreach (var s in l ?? new List<PcSeries>())
            {
                if (s == null || !ValidKey(s.Key) || s.T == null || s.V == null || o.Any(x => x.Key == s.Key)) continue;
                var n = Math.Min(s.T.Count, s.V.Count); var c = new PcSeries { Key = s.Key };
                for (int i = 0; i < n; i++) if (c.T.Count == 0 || s.T[i] > c.T[c.T.Count - 1]) { c.T.Add(s.T[i]); c.V.Add(s.V[i]); }
                o.Add(c);
            }
            return o.Take(MaxSeries).ToList();
        }
        public void Save()
        {
            if (file == null || NasSettings.Frozen) return;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                var tmp = file + ".tmp";
                var f = new PcHistoryFile { Drives = Drives, Services = Services };
                File.WriteAllText(tmp, new JavaScriptSerializer { MaxJsonLength = 32 * 1024 * 1024 }.Serialize(f), new UTF8Encoding(false));
                if (File.Exists(file)) File.Replace(tmp, file, null); else File.Move(tmp, file);
            }
            catch { }
        }

        // a key is a short plain name: a drive's slot as the NAS calls it, or a service's key - nothing longer, nothing with dots or colons
        public static bool ValidKey(string k) { return k != null && Regex.IsMatch(k, @"^[a-z][a-z0-9_-]{0,23}$"); }
        // "/dev/sata1" -> "sata1", "/dev/nvme0n1" -> "nvme0n1"; anything else (a by-id path with a serial number in it) -> null
        public static string DriveKey(string device)
        {
            var n = (device ?? "").Trim(); var slash = n.LastIndexOf('/'); if (slash >= 0) n = n.Substring(slash + 1);
            n = n.ToLowerInvariant();
            return Regex.IsMatch(n, @"^[a-z]{2,8}[0-9]{0,3}(n[0-9]{1,2})?[a-z]?$") ? n : null;
        }

        // one sample; false if the series had one less than 5 minutes ago (or the key isn't a plain name)
        public bool Add(List<PcSeries> group, string key, long t, int v)
        {
            if (!ValidKey(key)) return false;
            var s = group.FirstOrDefault(x => x.Key == key);
            if (s == null) { if (group.Count >= MaxSeries) return false; s = new PcSeries { Key = key }; group.Add(s); }
            if (s.T.Count > 0)
            {
                var last = s.T[s.T.Count - 1];
                if (t < last - StepMs) { while (s.T.Count > 0 && s.T[s.T.Count - 1] >= t) { s.T.RemoveAt(s.T.Count - 1); s.V.RemoveAt(s.V.Count - 1); } }   // the clock went back
                else if (t - last < StepMs) return false;
            }
            s.T.Add(t); s.V.Add(v);
            return true;
        }
        public void Trim(long now)
        {
            foreach (var g in new[] { Drives, Services })
            {
                foreach (var s in g)
                {
                    int old = 0; while (old < s.T.Count && s.T[old] < now - KeepMs) old++;
                    int over = Math.Max(0, s.T.Count - old - MaxPoints); old += over;
                    if (old > 0) { s.T.RemoveRange(0, old); s.V.RemoveRange(0, old); }
                }
                g.RemoveAll(s => s.T.Count == 0);
            }
        }

        // what a check read: the drives' temperatures (smartctl, else the agent's) and each installed service's response time or down
        public int Record(Reading r, long now)
        {
            if (r == null) return 0;
            int added = 0;
            var temps = new List<Tuple<string, int>>();
            foreach (var d in r.Drives ?? new List<DriveInfo2>()) if (d.TempC > 0 && d.TempC < 120) temps.Add(Tuple.Create(DriveKey(d.Device), d.TempC));
            if (temps.Count == 0 && r.Agent != null && r.Agent.Status != null && r.Agent.Status.Drives != null)
                foreach (var d in r.Agent.Status.Drives) if (d != null && d.Temp.HasValue && d.Temp.Value > 0 && d.Temp.Value < 120) temps.Add(Tuple.Create(DriveKey(d.Name), d.Temp.Value));
            foreach (var t in temps) if (t.Item1 != null && Add(Drives, t.Item1, now, t.Item2)) added++;
            foreach (var st in r.Services ?? new List<ServiceState>())
            {
                if (st == null || st.Def == null || !st.Installed) continue;
                int v;
                if (st.Down) v = Down;
                else
                {
                    var h = st.Local != null && st.Local.Ok ? st.Local : st.Public != null && st.Public.Ok ? st.Public : null;
                    if (h == null || h.Ms < 0) continue;   // running, but its health page wasn't asked
                    v = (int)Math.Min(60000, h.Ms);
                }
                if (Add(Services, st.Def.Key, now, v)) added++;
            }
            Trim(now);
            if (added > 0) Save();
            return added;
        }

        // the chart for 24 hours (5-minute steps) or 7 days (1-hour steps). It starts at the first sample if that is later, so a
        // short history fills the width. A step without a sample joins its neighbours when they are close (checks run every
        // 15 minutes by default); a down sample, or a longer pause, is a gap.
        public static PcChart Build(List<PcSeries> group, string range, long now)
        {
            bool week = range == "7d";
            long step = week ? 3600000L : StepMs, span = week ? KeepMs : 86400000L, join = week ? 3 * 3600000L : 65 * 60000L;
            var c = new PcChart();
            long from = now - span;
            var inRange = (group ?? new List<PcSeries>()).Where(s => s.T.Any(t => t >= from && t <= now)).OrderBy(s => s.Key, StringComparer.Ordinal).ToList();
            if (inRange.Count == 0) { c.Times = new long[0]; return c; }
            long first = inRange.Min(s => s.T.First(t => t >= from));
            long end = now - now % step, start = Math.Max(from, first); start -= start % step;
            int n = (int)((end - start) / step) + 1;
            c.Times = Enumerable.Range(0, n).Select(i => start + i * step).ToArray();
            foreach (var s in inRange)
            {
                var vals = new double?[n];
                var idx = Enumerable.Range(0, s.T.Count).Where(i => s.T[i] >= from && s.T[i] <= now).ToList();
                c.MostSamples = Math.Max(c.MostSamples, idx.Count);
                c.Downs.Add(idx.Count(i => s.V[i] < 0));
                int p = 0;   // idx is in time order: the first sample at or after this step
                for (int b = 0; b < n; b++)
                {
                    long b0 = c.Times[b], b1 = b0 + step;
                    while (p < idx.Count && s.T[idx[p]] < b0) p++;
                    int q = p; double sum = 0; bool down = false;
                    while (q < idx.Count && s.T[idx[q]] < b1) { if (s.V[idx[q]] < 0) down = true; else sum += s.V[idx[q]]; q++; }
                    if (q > p) { vals[b] = down ? (double?)null : sum / (q - p); continue; }
                    // no sample in this step: join the samples on either side if both were up and close enough
                    int prev = p > 0 ? idx[p - 1] : -1, next = p < idx.Count ? idx[p] : -1;
                    if (prev < 0 || next < 0 || s.V[prev] < 0 || s.V[next] < 0 || s.T[next] - s.T[prev] > join) continue;
                    double mid = b0 + step / 2.0, f = (mid - s.T[prev]) / (double)(s.T[next] - s.T[prev]);
                    vals[b] = s.V[prev] + (s.V[next] - s.V[prev]) * Math.Max(0, Math.Min(1, f));
                }
                c.Keys.Add(s.Key); c.Values.Add(vals);
            }
            return c;
        }
    }
}

namespace HallowNAS
{
    public partial class Controller
    {
        // 1.3: the drive temperature and service response graphs (PcHistory) - 24 hours or 7 days, for both
        public string PcRange = "24h";
        PcHistory pcHist;
        public PcHistory PcHist { get { return pcHist ?? (pcHist = PcHistory.Load(SnapMode ? null : Path.Combine(Paths.Dir, "graphs.json"))); } set { pcHist = value; } }
        public long NowMs { get { return (long)(UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds; } }
        public void SetPcRange(string range) { if (range != "24h" && range != "7d" || range == PcRange) return; PcRange = range; Fire(); }
        // every check keeps a sample (--snap keeps nothing: its history is made up, Demo13)
        void RecordHistory(Reading r) { if (SnapMode) return; try { PcHist.Record(r, NowMs); } catch { } }
    }
}
