// Hallow NAS - reading what the NAS answered: the health probe (df, uptime, load, CPU count, memory, temperatures, docker ps) and
// smartctl. Pure text in, numbers out - tested on made-up outputs in the shapes these tools print.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace HallowNAS
{
    public class VolumeInfo
    {
        public string Name, Mount; public long SizeKb, UsedKb, FreeKb;
        public double Percent { get { return SizeKb <= 0 ? 0 : 100.0 * UsedKb / SizeKb; } }
    }
    public class ContainerInfo
    {
        public string Name, State, Status, Image, Started;
        public bool Running { get { return State == "running"; } }
        public string Health
        {
            get
            {
                var s = Status ?? "";
                if (s.Contains("(unhealthy)")) return "unhealthy"; if (s.Contains("(healthy)")) return "healthy";
                if (s.Contains("health: starting")) return "starting"; return null;
            }
        }
        public bool IsHallow { get { return (Name ?? "").StartsWith("hallow", StringComparison.OrdinalIgnoreCase) || (Image ?? "").StartsWith("hallow", StringComparison.OrdinalIgnoreCase); } }
        public bool Bad { get { return Health == "unhealthy" || State == "restarting" || State == "dead" || IsHallow && !Running; } }
    }
    public class DriveInfo2
    {
        public string Device, Model, Health;   // Health: "PASSED" / "FAILED" / "OK" / null
        public long Reallocated = -1, Pending = -1, Uncorrectable = -1, MediaErrors = -1; public int TempC = -1, WearPercent = -1;
        public const int HotC = 60;            // "hot" from here on - the warning temperature (1.3: also the line on the Drive temperature graph)
        public bool Failed { get { return Health == "FAILED"; } }
        public List<string> Problems
        {
            get
            {
                var l = new List<string>();
                if (Failed) l.Add("the drive's own health check says FAILED");
                if (Reallocated > 0) l.Add(Reallocated + " reallocated sector" + (Reallocated == 1 ? "" : "s"));
                if (Pending > 0) l.Add(Pending + " sector" + (Pending == 1 ? "" : "s") + " waiting to be reallocated");
                if (Uncorrectable > 0) l.Add(Uncorrectable + " unreadable sector" + (Uncorrectable == 1 ? "" : "s"));
                if (MediaErrors > 0) l.Add(MediaErrors + " media error" + (MediaErrors == 1 ? "" : "s"));
                if (WearPercent >= 90) l.Add(WearPercent + "% of its rated wear used");
                if (TempC >= HotC) l.Add("hot (" + TempC + " °C)");
                return l;
            }
        }
        public bool Warning { get { return Problems.Count > 0; } }
    }

    public class Probe
    {
        public List<VolumeInfo> Volumes = new List<VolumeInfo>();
        public List<ContainerInfo> Containers = new List<ContainerInfo>();
        public double UptimeSec = -1, Load1 = -1; public int Cpus = -1; public long MemTotalKb = -1, MemAvailKb = -1; public double TempC = -1;
        public string DockerProblem;   // docker ps didn't work (not installed / needs sudo)
        public bool Complete;          // the probe ran to its end marker
        public double CpuPercent { get { return Load1 < 0 || Cpus <= 0 ? -1 : Math.Min(100, 100.0 * Load1 / Cpus); } }
        public double MemPercent { get { return MemTotalKb <= 0 || MemAvailKb < 0 ? -1 : 100.0 * (MemTotalKb - MemAvailKb) / MemTotalKb; } }
    }

    public static class Parse
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        public static Dictionary<string, List<string>> Sections(string text)
        {
            var d = new Dictionary<string, List<string>>(); List<string> cur = null;
            foreach (var raw in (text ?? "").Replace("\r", "").Split('\n'))
            {
                var m = Regex.Match(raw.Trim(), "^##([a-z]+)$");
                if (m.Success) { cur = new List<string>(); d[m.Groups[1].Value] = cur; continue; }
                if (cur != null && raw.Trim().Length > 0) cur.Add(raw);
            }
            return d;
        }
        public static Probe ProbeOutput(string text)
        {
            var p = new Probe(); var s = Sections(text); List<string> l;
            p.Complete = s.ContainsKey("end");
            if (s.TryGetValue("df", out l)) p.Volumes = Df(l);
            if (s.TryGetValue("uptime", out l) && l.Count > 0) { double v; if (double.TryParse(l[0].Trim().Split(' ')[0], NumberStyles.Float, Inv, out v)) p.UptimeSec = v; }
            if (s.TryGetValue("load", out l) && l.Count > 0) { double v; if (double.TryParse(l[0].Trim().Split(' ')[0], NumberStyles.Float, Inv, out v)) p.Load1 = v; }
            if (s.TryGetValue("cpu", out l) && l.Count > 0) { int v; if (int.TryParse(l[0].Trim(), out v)) p.Cpus = v; }
            if (s.TryGetValue("mem", out l))
                foreach (var x in l)
                {
                    var m = Regex.Match(x, @"^(MemTotal|MemAvailable):\s+(\d+)\s*kB");
                    if (!m.Success) continue; var v = long.Parse(m.Groups[2].Value, Inv);
                    if (m.Groups[1].Value == "MemTotal") p.MemTotalKb = v; else p.MemAvailKb = v;
                }
            if (s.TryGetValue("temp", out l))
            {
                // millidegrees from thermal zones / hwmon; the hottest sensible one (0-120 °C)
                var t = l.Select(x => { long v; return long.TryParse(x.Trim(), out v) ? v / 1000.0 : -1; }).Where(v => v > 0 && v < 120).ToList();
                if (t.Count > 0) p.TempC = t.Max();
            }
            if (s.TryGetValue("docker", out l)) { string prob; p.Containers = DockerPs(l, out prob); p.DockerProblem = prob; }
            return p;
        }
        // df -kP: "Filesystem 1024-blocks Used Available Capacity Mounted on". UGOS storage pools are /volume1, /volume2 ...
        public static List<VolumeInfo> Df(IEnumerable<string> lines)
        {
            var all = new List<VolumeInfo>();
            foreach (var x in lines)
            {
                var m = Regex.Match(x.Trim(), @"^(\S+)\s+(\d+)\s+(\d+)\s+(\d+)\s+(\d+)%\s+(/.*)$");
                if (!m.Success) continue;
                var fs = m.Groups[1].Value; var mount = m.Groups[6].Value.Trim();
                all.Add(new VolumeInfo { Mount = mount, SizeKb = long.Parse(m.Groups[2].Value, Inv), UsedKb = long.Parse(m.Groups[3].Value, Inv), FreeKb = long.Parse(m.Groups[4].Value, Inv), Name = fs });
            }
            var vols = all.Where(v => Regex.IsMatch(v.Mount, @"^/volume\d+$")).GroupBy(v => v.Mount).Select(g => g.First()).ToList();
            if (vols.Count == 0) vols = all.Where(v => v.Name.StartsWith("/dev/") && !v.Mount.StartsWith("/boot") && !v.Mount.StartsWith("/rom") && v.SizeKb > 1024 * 1024).GroupBy(v => v.Mount).Select(g => g.First()).ToList();
            foreach (var v in vols) { var m = Regex.Match(v.Mount, @"^/volume(\d+)$"); v.Name = m.Success ? "Volume " + m.Groups[1].Value : v.Mount == "/" ? "System" : v.Mount; }
            return vols.OrderBy(v => v.Mount, StringComparer.Ordinal).ToList();
        }
        // docker ps -a --format '{{.Names}}|{{.State}}|{{.Status}}|{{.Image}}|{{.RunningFor}}'
        public static List<ContainerInfo> DockerPs(IEnumerable<string> lines, out string problem)
        {
            problem = null; var l = new List<ContainerInfo>();
            foreach (var x in lines)
            {
                var t = x.Trim();
                if (t.Contains("a password is required") || t.Contains("a terminal is required")) { problem = "sudo"; continue; }
                if (t.Contains("permission denied") && t.Contains("docker")) { problem = "permission"; continue; }
                if (t.Contains("command not found") || t.Contains("not found") && t.StartsWith("sh:")) { problem = "missing"; continue; }
                if (t.StartsWith("Cannot connect to the Docker daemon")) { problem = "daemon"; continue; }
                var p = t.Split('|'); if (p.Length < 5) continue;
                l.Add(new ContainerInfo { Name = p[0], State = p[1].ToLowerInvariant(), Status = p[2], Image = p[3], Started = p[4] });
            }
            return l.OrderByDescending(c => c.IsHallow).ThenBy(c => c.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }
        // smartctl --scan: "/dev/sda -d sat # /dev/sda [SAT], ATA device"
        public static List<KeyValuePair<string, string>> SmartScan(string text, out string problem)
        {
            problem = SmartProblem(text);
            var l = new List<KeyValuePair<string, string>>();
            foreach (var x in (text ?? "").Replace("\r", "").Split('\n'))
            {
                var m = Regex.Match(x.Trim(), @"^(/dev/(sd[a-z]{1,2}|nvme\d{1,2}(n\d{1,2})?|sata\d{1,2}|sg\d{1,2}))(\s+-d\s+(sat|nvme|scsi|ata|auto))?");
                if (m.Success && !l.Any(k => k.Key == m.Groups[1].Value)) l.Add(new KeyValuePair<string, string>(m.Groups[1].Value, m.Groups[5].Success ? m.Groups[5].Value : null));
            }
            return l;
        }
        // why drive health can't be read (null = it can)
        public static string SmartProblem(string text)
        {
            var t = text ?? "";
            if (t.Contains("a password is required") || t.Contains("a terminal is required") || t.Contains("may not run sudo") || t.Contains("is not in the sudoers")) return "sudo";
            if (t.Contains("command not found") || t.Contains("smartctl: not found")) return "missing";
            if (t.Contains("Permission denied") || t.Contains("Operation not permitted")) return "permission";
            return null;
        }
        public static DriveInfo2 Smart(string dev, string text)
        {
            var d = new DriveInfo2 { Device = dev };
            foreach (var raw in (text ?? "").Replace("\r", "").Split('\n'))
            {
                var x = raw.Trim(); Match m;
                if ((m = Regex.Match(x, @"^(Device Model|Model Number|Product):\s+(.+)$")).Success && d.Model == null) d.Model = m.Groups[2].Value.Trim();
                else if ((m = Regex.Match(x, @"self-assessment test result:\s+(\w+)")).Success) d.Health = m.Groups[1].Value.ToUpperInvariant() == "PASSED" ? "PASSED" : "FAILED";
                else if ((m = Regex.Match(x, @"^SMART Health Status:\s+(\w+)")).Success) d.Health = m.Groups[1].Value.ToUpperInvariant() == "OK" ? "OK" : "FAILED";
                else if ((m = Regex.Match(x, @"^\s*(5|196|197|198|194|190)\s+\S+\s+0x[0-9a-fA-F]+(\s+\S+){6}\s+(\d+)")).Success)
                {
                    var id = m.Groups[1].Value; var v = long.Parse(m.Groups[3].Value, Inv);
                    if (id == "5") d.Reallocated = v; else if (id == "197") d.Pending = v; else if (id == "198") d.Uncorrectable = v;
                    else if ((id == "194" || id == "190") && d.TempC < 0 && v > 0 && v < 120) d.TempC = (int)v;
                }
                else if ((m = Regex.Match(x, @"^Temperature:\s+(\d+)\s+Celsius")).Success) d.TempC = int.Parse(m.Groups[1].Value, Inv);
                else if ((m = Regex.Match(x, @"^Percentage Used:\s+(\d+)%")).Success) d.WearPercent = int.Parse(m.Groups[1].Value, Inv);
                else if ((m = Regex.Match(x, @"^Media and Data Integrity Errors:\s+([\d,]+)")).Success) d.MediaErrors = long.Parse(m.Groups[1].Value.Replace(",", ""), Inv);
            }
            return d;
        }
        // {"ok":true,"app":"Hallow Places","version":"1.2",...} -> "1.2"
        public static string JsonString(string json, string key)
        {
            var m = Regex.Match(json ?? "", "\"" + Regex.Escape(key) + "\"\\s*:\\s*\"([^\"]{0,200})\"");
            return m.Success ? m.Groups[1].Value : null;
        }
        public static bool JsonTrue(string json, string key) { return Regex.IsMatch(json ?? "", "\"" + Regex.Escape(key) + "\"\\s*:\\s*true"); }
        public static long JsonLong(string json, string key) { var m = Regex.Match(json ?? "", "\"" + Regex.Escape(key) + "\"\\s*:\\s*(\\d{1,15})"); return m.Success ? long.Parse(m.Groups[1].Value, Inv) : -1; }
        // "v1.3", "1.3.0", "1.3" -> 1.3.0 (null when it isn't a version)
        public static Version Ver(string s)
        {
            var m = Regex.Match((s ?? "").Trim(), @"^[vV]?(\d{1,5})\.(\d{1,5})(\.(\d{1,5}))?");
            if (!m.Success) return null;
            return new Version(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), m.Groups[4].Success ? int.Parse(m.Groups[4].Value) : 0);
        }
        public static string Show(Version v) { return v == null ? "?" : v.Build > 0 ? v.ToString(3) : v.ToString(2); }
    }
}
