// Hallow NAS 1.2 - what the Hallow NAS agent 1.1 adds, read here: history for the graphs (24 h / 7 days), storage over time with its
// growth trend and the warning threshold, the alerts centre (history, acknowledge, mute) and container logs since a time (the live
// tail). Also the PC's own side of the alerts centre (LocalAlertBook: the alerts Hallow NAS finds itself over SSH - their history,
// acknowledgements and mutes, kept in %APPDATA%\HallowNAS\alerts.json) and the old copies in .hallow-nas that Storage can remove.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace HallowNAS
{
    [DataContract] public class AgentHistory
    {
        [DataMember(Name = "range")] public string Range; [DataMember(Name = "stepSeconds")] public int StepSeconds; [DataMember(Name = "times")] public long[] Times;
        [DataMember(Name = "host")] public AgentHostSeries Host; [DataMember(Name = "containers")] public AgentContSeries[] Containers;
    }
    [DataContract] public class AgentHostSeries { [DataMember(Name = "cpu")] public double?[] Cpu; [DataMember(Name = "mem")] public double?[] Mem; [DataMember(Name = "rxBps")] public double?[] Rx; [DataMember(Name = "txBps")] public double?[] Tx; }
    [DataContract] public class AgentContSeries { [DataMember(Name = "name")] public string Name; [DataMember(Name = "cpu")] public double?[] Cpu; [DataMember(Name = "memBytes")] public double?[] Mem; }
    [DataContract] public class AgentStorage
    {
        [DataMember(Name = "fullPercent")] public int FullPercent; [DataMember(Name = "soonDays")] public int SoonDays; [DataMember(Name = "foldersMeasuredAt")] public string FoldersMeasuredAt;
        [DataMember(Name = "items")] public AgentStorageItem[] Items;
    }
    [DataContract] public class AgentStorageItem
    {
        [DataMember(Name = "name")] public string Name; [DataMember(Name = "kind")] public string Kind; [DataMember(Name = "usedBytes")] public double? Used; [DataMember(Name = "totalBytes")] public double? Total;
        [DataMember(Name = "percent")] public double? Percent; [DataMember(Name = "growthBytesPerDay")] public double? Growth; [DataMember(Name = "fullAt")] public string FullAt; [DataMember(Name = "warnAt")] public string WarnAt;
        [DataMember(Name = "partial")] public bool Partial; [DataMember(Name = "measuredAt")] public string MeasuredAt; [DataMember(Name = "points")] public double[][] Points;
    }
    [DataContract] public class AgentCentre { [DataMember(Name = "open")] public AgentAlert[] Open; [DataMember(Name = "history")] public AgentAlertItem[] History; [DataMember(Name = "mutes")] public AgentMute[] Mutes; }
    [DataContract] public class AgentAlertItem
    {
        [DataMember(Name = "key")] public long Key; [DataMember(Name = "id")] public string Id; [DataMember(Name = "level")] public string Level; [DataMember(Name = "kind")] public string Kind; [DataMember(Name = "text")] public string Text;
        [DataMember(Name = "since")] public string Since; [DataMember(Name = "cleared")] public string Cleared; [DataMember(Name = "ack")] public AgentAck Ack; [DataMember(Name = "open")] public bool Open; [DataMember(Name = "muted")] public bool Muted;
    }
    [DataContract] public class AgentMute { [DataMember(Name = "target")] public string Target; [DataMember(Name = "until")] public string Until; [DataMember(Name = "by")] public string By; [DataMember(Name = "at")] public string At; }
    [DataContract] public class AgentSettings { [DataMember(Name = "fullPercent")] public int FullPercent; [DataMember(Name = "soonDays")] public int SoonDays; }
    [DataContract] public class AgentOk { [DataMember(Name = "ok")] public bool Ok; [DataMember(Name = "acked")] public int Acked; }

    public partial class AgentReading
    {
        public AgentHistory History; public AgentStorage Storage; public AgentCentre Centre;   // 1.2 (agent 1.1)
        public bool Has(string feature) { return Status != null && Status.Has(feature); }
    }

    public static class A12
    {
        public static DateTime? Iso(string s)
        {
            DateTime t; return DateTime.TryParse(s ?? "", CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out t) ? t : (DateTime?)null;
        }
        public static DateTime FromMs(long ms) { return new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddMilliseconds(ms); }
        public static string Rate(double bps) { return Fmt.Size((long)Math.Round(bps)) + "/s"; }
        // the words under a storage item: growth, "full around", "90% around" - or why there's no guess
        public static string Trend(AgentStorageItem it, int fullPercent, DateTime nowUtc)
        {
            if (it.Growth == null) return "Not enough history yet for a trend - the agent needs a couple of days.";
            if (it.FullAt == null)
                return it.Growth.Value <= 0 ? "Not growing - " + (it.Growth.Value < 0 ? "it got smaller" : "flat") + " over the last 30 days." : "Growing slowly (" + Fmt.Size((long)it.Growth.Value) + " a day) - not full for years.";
            var full = Iso(it.FullAt); var warn = Iso(it.WarnAt);
            var sb = new StringBuilder("Growing " + Fmt.Size((long)it.Growth.Value) + " a day");
            if (full.HasValue) sb.Append(full.Value <= nowUtc.AddHours(1) ? "  ·  full now" : "  ·  full around " + full.Value.ToString("d MMM yyyy", CultureInfo.InvariantCulture));
            if (warn.HasValue && (!full.HasValue || warn.Value < full.Value)) sb.Append(warn.Value <= nowUtc.AddHours(1) ? "  ·  over " + fullPercent + "% now" : "  ·  " + fullPercent + "% around " + warn.Value.ToString("d MMM yyyy", CultureInfo.InvariantCulture));
            return sb.ToString();
        }
        public static int? DaysToFull(AgentStorageItem it, DateTime nowUtc) { var f = Iso(it.FullAt); return f.HasValue ? (int?)Math.Max(0, (int)Math.Ceiling((f.Value - nowUtc).TotalDays)) : null; }
        public static string Describe(double?[] v, Func<double, string> fmt)
        {
            var have = (v ?? new double?[0]).Where(x => x.HasValue).Select(x => x.Value).ToList();
            if (have.Count == 0) return "No data yet";
            var last = (v ?? new double?[0]).LastOrDefault(x => x.HasValue);
            return "Now " + fmt(last ?? have.Last()) + "  ·  average " + fmt(have.Average()) + "  ·  peak " + fmt(have.Max());
        }
    }

    // ================================================================ the live tail of a container's log
    public class LogLine { public string Stamp, Text; }
    public class LogTail
    {
        public const int Max = 2000;
        public string Name, Error; public bool Live = true, Stamped = true; public string Search = "";
        public readonly List<LogLine> Lines = new List<LogLine>();
        readonly HashSet<string> seen = new HashSet<string>();
        static readonly Regex Ts = new Regex(@"^(\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d(?:\.(\d{1,9}))?Z) (.*)$");
        // adds the lines of one answer (with timestamps: each line once, even when "since" repeats the last one); returns how many are new
        public int Add(string text)
        {
            int n = 0;
            foreach (var raw in (text ?? "").Replace("\r\n", "\n").Split('\n'))
            {
                if (raw.Length == 0) continue;
                var m = Stamped ? Ts.Match(raw) : Match.Empty;
                var line = m.Success ? new LogLine { Stamp = m.Groups[1].Value, Text = m.Groups[3].Value } : new LogLine { Text = raw };
                if (line.Stamp != null && !seen.Add(line.Stamp + "\n" + line.Text)) continue;
                Lines.Add(line); n++;
            }
            if (Lines.Count > Max) Lines.RemoveRange(0, Lines.Count - Max);
            if (seen.Count > Max * 2) { seen.Clear(); foreach (var l in Lines) if (l.Stamp != null) seen.Add(l.Stamp + "\n" + l.Text); }
            return n;
        }
        public string LastStamp { get { var l = Lines.LastOrDefault(x => x.Stamp != null); return l == null ? null : l.Stamp; } }
        // "2026-12-01T10:00:02.5Z" -> "1796119202.500000000" (exact - no floating point)
        public static string Since(string stamp)
        {
            var m = Ts.Match((stamp ?? "") + " x"); if (!m.Success) return null;
            var whole = m.Groups[1].Value; var dot = whole.IndexOf('.'); var secPart = (dot < 0 ? whole.TrimEnd('Z') : whole.Substring(0, dot)) + "Z";
            DateTime t; if (!DateTime.TryParseExact(secPart, "yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out t)) return null;
            var secs = (long)(t - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds;
            return secs.ToString(CultureInfo.InvariantCulture) + "." + (m.Groups[2].Success ? m.Groups[2].Value : "").PadRight(9, '0');
        }
        public List<LogLine> Shown()
        {
            var q = (Search ?? "").Trim();
            return q.Length == 0 ? Lines.ToList() : Lines.Where(l => l.Text.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
        }
        public string ShownText() { return string.Join("\n", Shown().Select(l => l.Text)); }
    }

    // ================================================================ the PC's own alerts in the alerts centre
    public class LocalAlertBook
    {
        public class Entry { public string Key, Kind, Text; public bool Red; public DateTime Since; public DateTime? Cleared, AckAt; }
        public class MuteRule { public string Target; public DateTime? Until; }
        public List<Entry> Entries = new List<Entry>(); public List<MuteRule> Mutes = new List<MuteRule>();
        [ScriptIgnore] public string File;
        public static LocalAlertBook Load(string file)
        {
            LocalAlertBook b = null;
            try { if (file != null && System.IO.File.Exists(file)) b = new JavaScriptSerializer().Deserialize<LocalAlertBook>(System.IO.File.ReadAllText(file)); } catch { b = null; }
            b = b ?? new LocalAlertBook(); b.File = file;
            if (b.Entries == null) b.Entries = new List<Entry>(); if (b.Mutes == null) b.Mutes = new List<MuteRule>();
            return b;
        }
        public void Save()
        {
            if (File == null) return;
            try { Directory.CreateDirectory(Path.GetDirectoryName(File)); System.IO.File.WriteAllText(File, new JavaScriptSerializer().Serialize(this), new UTF8Encoding(false)); } catch { }
        }
        static bool Local(Alert a) { return a.AgentId == null; }
        public bool IsMuted(string key, string kind, DateTime now) { return Mutes.Any(m => (m.Target == key || m.Target == "kind:" + kind) && (!m.Until.HasValue || m.Until.Value > now)); }
        // what's true now (the PC's own alerts): new ones open, gone ones are cleared; 30 days / 300 kept; then each alert gets its
        // since / acknowledged / muted (muted ones are never notified)
        public void Update(List<Alert> now, DateTime t)
        {
            bool changed = false;
            var local = now.Where(Local).ToList();
            foreach (var a in local)
                if (!Entries.Any(e => e.Key == a.Key && !e.Cleared.HasValue)) { Entries.Add(new Entry { Key = a.Key, Kind = a.Kind, Text = a.Text, Red = a.Red, Since = t }); changed = true; }
            foreach (var e in Entries.Where(e => !e.Cleared.HasValue && !local.Any(a => a.Key == e.Key)).ToList()) { e.Cleared = t; changed = true; }
            int before = Entries.Count + Mutes.Count;
            Entries.RemoveAll(e => e.Cleared.HasValue && e.Cleared.Value < t.AddDays(-30));
            if (Entries.Count > 300) Entries.RemoveRange(0, Entries.Count - 300);
            Mutes.RemoveAll(m => m.Until.HasValue && m.Until.Value <= t);
            if (changed || before != Entries.Count + Mutes.Count) Save();
            foreach (var a in local)
            {
                var e = Entries.LastOrDefault(x => x.Key == a.Key && !x.Cleared.HasValue);
                if (e != null) { a.Since = e.Since; a.AckAt = e.AckAt; if (e.AckAt.HasValue) a.AckBy = "this PC"; }
                a.Muted = IsMuted(a.Key, a.Kind, t); if (a.Muted) a.Notify = false;
            }
        }
        public int Ack(string key, DateTime t)
        {
            int n = 0;
            foreach (var e in Entries.Where(e => !e.Cleared.HasValue && !e.AckAt.HasValue && (key == null || e.Key == key))) { e.AckAt = t; n++; }
            if (n > 0) Save();
            return n;
        }
        public void Mute(string target, double? hours, DateTime t) { Mutes.RemoveAll(m => m.Target == target); Mutes.Add(new MuteRule { Target = target, Until = hours.HasValue ? t.AddHours(hours.Value) : (DateTime?)null }); Save(); }
        public bool Unmute(string target) { var n = Mutes.RemoveAll(m => m.Target == target); if (n > 0) Save(); return n > 0; }
    }

    // ================================================================ old copies in .hallow-nas (Storage > Old update copies)
    public class OldCopy
    {
        public string Service, Dir, Name, Path; public long Kb = -1; public DateTime? Made; public bool KeptForRollBack;
        public string KindText { get { return Name.StartsWith("backup-") ? "the version before an update" : Name.StartsWith("undone-") ? "a version a rollback moved aside" : "an unfinished upload"; } }
        public static DateTime? Stamp(string name)
        {
            var m = Regex.Match(name ?? "", @"(\d{8}-\d{6})$"); DateTime t;
            return m.Success && DateTime.TryParseExact(m.Groups[1].Value, "yyyyMMdd-HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out t) ? t : (DateTime?)null;
        }
        // "4.2 MB", from du -sk's "<kb>\t<path>"
        public static long ParseDu(string text) { var m = Regex.Match(text ?? "", @"^(\d+)\s", RegexOptions.Multiline); long k; return m.Success && long.TryParse(m.Groups[1].Value, out k) ? k : -1; }
    }
}
