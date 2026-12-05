// Hallow NAS 1.2 - the made-up agent 1.1's answers for --snap and the tests: history (24 h / 7 days), storage with its trend, the
// alerts centre and a timestamped log. All invented, always the same (no randomness), nothing is sent anywhere.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace HallowNAS
{
    public static class Demo12
    {
        static readonly DateTime Epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        static long Ms(DateTime t) { return (long)(DateTime.SpecifyKind(t, DateTimeKind.Utc) - Epoch).TotalMilliseconds; }
        static string Iso(DateTime t) { return DateTime.SpecifyKind(t, DateTimeKind.Utc).ToString("yyyy-MM-ddTHH:mm:ss.000Z", CultureInfo.InvariantCulture); }
        static string N(double? v) { return v.HasValue ? Math.Round(v.Value, 2).ToString(CultureInfo.InvariantCulture) : "null"; }
        static string Arr(IEnumerable<double?> v) { return "[" + string.Join(",", v.Select(N)) + "]"; }
        // a smooth made-up wave: base + daily rhythm + a slower one, never below 0
        static double Wave(int i, int n, double baseV, double day, double slow, double phase, double stepH)
        {
            var hours = (i - n) * stepH;
            return Math.Max(0, baseV + day * Math.Sin((hours / 24.0) * 2 * Math.PI + phase) + slow * Math.Sin(hours / 37.0 + phase * 2));
        }

        public static readonly string[] Containers = { "media-server", "photo-library", "hallow-places", "hallow-assist", "dns-filter", "cloudflared", "hallow-nas-agent" };

        public static string History(string range, DemoCase c)
        {
            bool week = range == "7d"; int n = week ? 168 : 288; double stepH = week ? 1 : 5 / 60.0; int stepS = week ? 3600 : 300;
            var end = week ? new DateTime(Demo.Today.Year, Demo.Today.Month, Demo.Today.Day, Demo.Today.Hour, 0, 0) : Demo.Today.AddMinutes(-(Demo.Today.Minute % 5));
            var times = Enumerable.Range(0, n).Select(i => Ms(end.AddSeconds(-(n - 1 - i) * (double)stepS))).ToList();
            // a short gap: the NAS restarted for an update (24 h: 40 minutes yesterday evening; 7 days: 3 hours on Thursday)
            Func<int, bool> gap = i => week ? i >= 80 && i < 83 : i >= 120 && i < 128;
            Func<Func<int, double>, IEnumerable<double?>> s = f => Enumerable.Range(0, n).Select(i => gap(i) ? (double?)null : f(i));
            var cpu = s(i => Math.Min(96, Wave(i, n, 18, 9, 4, 0.3, stepH) + (i % 37 == 5 ? 22 : 0)));
            var mem = s(i => Math.Min(95, Wave(i, n, 38, 2, 3, 1.1, stepH)));
            var rx = s(i => Wave(i, n, 900000, 700000, 250000, 2.0, stepH) + (i % 53 == 7 ? 6000000 : 0));
            var tx = s(i => Wave(i, n, 300000, 220000, 90000, 2.4, stepH) + (i % 61 == 11 ? 2500000 : 0));
            var conts = new List<string>();
            double[] cpuBase = { 6, 3, 0.6, 0.4, 0.8, 0.3, 0.2 }, memBase = { 820e6, 610e6, 92e6, 71e6, 140e6, 38e6, 46e6 };
            for (int k = 0; k < Containers.Length; k++)
            {
                var kk = k; var stopped = c == DemoCase.ServiceDown && Containers[k] == "hallow-assist";
                Func<int, bool> off = i => gap(i) || stopped && i >= n - (week ? 2 : 24);
                var cc = Enumerable.Range(0, n).Select(i => off(i) ? (double?)null : Wave(i, n, cpuBase[kk], cpuBase[kk] * 0.6, cpuBase[kk] * 0.2, kk, stepH));
                var mm = Enumerable.Range(0, n).Select(i => off(i) ? (double?)null : Wave(i, n, memBase[kk], memBase[kk] * 0.08, memBase[kk] * 0.05, kk * 0.7, stepH));
                conts.Add("{\"name\":\"" + Containers[k] + "\",\"cpu\":" + Arr(cc) + ",\"memBytes\":" + Arr(mm) + "}");
            }
            return "{\"range\":\"" + (week ? "7d" : "24h") + "\",\"stepSeconds\":" + stepS + ",\"times\":[" + string.Join(",", times) + "],\"host\":{\"cpu\":" + Arr(cpu) + ",\"mem\":" + Arr(mem) + ",\"rxBps\":" + Arr(rx) + ",\"txBps\":" + Arr(tx) + "},\"containers\":[" + string.Join(",", conts) + "]}";
        }

        // 30 days of points every 12 hours, growing by `perDay`, ending at `used`
        static string Points(double used, double perDay, double wobble)
        {
            var l = new List<string>();
            for (int i = 0; i < 60; i++)
            {
                var t = Demo.Today.AddHours(-(59 - i) * 12); var daysBack = (59 - i) / 2.0;
                var v = used - perDay * daysBack + wobble * Math.Sin(i * 1.3);
                l.Add("[" + Ms(t) + "," + Math.Round(v).ToString(CultureInfo.InvariantCulture) + "]");
            }
            return "[" + string.Join(",", l) + "]";
        }
        public static string Storage(DemoCase c, int fullPercent)
        {
            const double v1Total = 7752184832.0 * 1024, v1Used = 4496267202.0 * 1024, v2Total = 3876092416.0 * 1024;
            var v2Used = (c == DemoCase.DriveWarning ? 3510000000.0 : 1210000000.0) * 1024;
            var items = new List<string>();
            Func<string, string, double, double, double?, string, string, string, bool, string> item = (name, kind, used, total, growth, fullAt, warnAt, pts, partial) =>
                "{\"name\":\"" + name + "\",\"kind\":\"" + kind + "\",\"usedBytes\":" + N(used) + ",\"totalBytes\":" + N(total) + ",\"percent\":" + N(100 * used / total) + ",\"growthBytesPerDay\":" + N(growth) +
                ",\"fullAt\":" + (fullAt == null ? "null" : "\"" + fullAt + "\"") + ",\"warnAt\":" + (warnAt == null ? "null" : "\"" + warnAt + "\"") + ",\"partial\":" + (partial ? "true" : "false") + ",\"measuredAt\":\"" + Iso(Demo.Today.AddMinutes(-20)) + "\",\"points\":" + pts + "}";
            // volume1: grows 9 GB a day - full in about 11 months
            double g1 = 9e9; var full1 = Demo.Today.AddDays((v1Total - v1Used) / g1); var warn1 = Demo.Today.AddDays((v1Total * fullPercent / 100 - v1Used) / g1);
            items.Add(item("/volume1", "volume", v1Used, v1Total, g1, Iso(full1), Iso(warn1), Points(v1Used, g1, 2e9), false));
            if (c == DemoCase.DriveWarning)
            {   // volume2 nearly full and growing fast: full in about 3 weeks
                double g2 = 17e9; var full2 = Demo.Today.AddDays((v2Total - v2Used) / g2);
                items.Add(item("/volume2", "volume", v2Used, v2Total, g2, Iso(full2), Iso(Demo.Today.AddDays(-2)), Points(v2Used, g2, 3e9), false));
            }
            else items.Add(item("/volume2", "volume", v2Used, v2Total, -0.2e9, null, null, Points(v2Used, -0.2e9, 0.5e9), false));
            items.Add(item("Photos", "folder", 412316860416, v1Total, 3.1e9, null, null, Points(412316860416, 3.1e9, 0.3e9), false));
            items.Add(item("Media", "folder", 2.9e12, v1Total, null, null, null, "[[" + Ms(Demo.Today.AddHours(-3)) + ",2900000000000]]", true));
            return "{\"fullPercent\":" + fullPercent + ",\"soonDays\":30,\"foldersMeasuredAt\":\"" + Iso(Demo.Today.AddMinutes(-20)) + "\",\"items\":[" + string.Join(",", items) + "]}";
        }

        // the open alerts (with their keys and acknowledgements), the last 7 days, and the mutes
        public static List<string> OpenAlerts(DemoCase c, bool muted)
        {
            var l = new List<string> { "{\"key\":41,\"id\":\"update:media-server\",\"level\":\"info\",\"kind\":\"update\",\"text\":\"A newer example/media:10.9 image is available for media-server.\",\"since\":\"2026-12-01T06:00:00.000Z\",\"ack\":{\"at\":\"2026-12-01T07:12:00.000Z\",\"by\":\"Pixel 9\"},\"muted\":" + (muted ? "true" : "false") + "}" };
            if (c == DemoCase.DriveWarning)
            {
                l.Add("{\"key\":44,\"id\":\"container:media-server:unhealthy\",\"level\":\"warning\",\"kind\":\"container\",\"text\":\"media-server is unhealthy (its own health check fails).\",\"since\":\"2026-12-01T12:40:00.000Z\",\"ack\":null,\"muted\":" + (muted ? "true" : "false") + "}");
                l.Add("{\"key\":45,\"id\":\"storage:/volume2:soon\",\"level\":\"warning\",\"kind\":\"storage\",\"text\":\"/volume2 will be full around 22 Dec 2026 at its current growth (17 GB a day).\",\"since\":\"2026-12-01T09:00:00.000Z\",\"ack\":null,\"muted\":false}");
                l.Add("{\"key\":43,\"id\":\"volume:/volume2\",\"level\":\"warning\",\"kind\":\"volume\",\"text\":\"/volume2 is 90% full (380 GB free).\",\"since\":\"2026-11-29T16:00:00.000Z\",\"ack\":null,\"muted\":false}");
            }
            if (c == DemoCase.ServiceDown) l.Add("{\"key\":46,\"id\":\"container:hallow-assist:exited\",\"level\":\"critical\",\"kind\":\"container\",\"text\":\"hallow-assist stopped unexpectedly (exit code 1).\",\"since\":\"2026-12-01T12:05:00.000Z\",\"ack\":null,\"muted\":false}");
            return l;
        }
        public static string Centre(DemoCase c, bool muted)
        {
            var open = OpenAlerts(c, muted);
            var hist = new List<string>();
            foreach (var o in open) hist.Add(o.Replace("\"muted\":", "\"open\":true,\"cleared\":null,\"muted\":"));
            hist.Add("{\"key\":40,\"id\":\"container:photo-library:unhealthy\",\"level\":\"warning\",\"kind\":\"container\",\"text\":\"photo-library is unhealthy (its own health check fails).\",\"since\":\"2026-11-30T22:14:00.000Z\",\"cleared\":\"2026-11-30T22:31:00.000Z\",\"ack\":null,\"open\":false,\"muted\":false}");
            hist.Add("{\"key\":38,\"id\":\"container:hallow-places:exited\",\"level\":\"critical\",\"kind\":\"container\",\"text\":\"hallow-places stopped unexpectedly (exit code 137).\",\"since\":\"2026-11-28T03:02:00.000Z\",\"cleared\":\"2026-11-28T03:04:00.000Z\",\"ack\":{\"at\":\"2026-11-28T08:40:00.000Z\",\"by\":\"Pixel 9\"},\"open\":false,\"muted\":false}");
            hist.Add("{\"key\":35,\"id\":\"update:service:places\",\"level\":\"info\",\"kind\":\"update\",\"text\":\"Hallow Places 1.2 is out (the NAS runs 1.1).\",\"since\":\"2026-11-26T12:00:00.000Z\",\"cleared\":\"2026-11-26T19:30:00.000Z\",\"ack\":null,\"open\":false,\"muted\":false}");
            var mutes = muted ? "[{\"target\":\"container:media-server:unhealthy\",\"until\":\"2026-12-02T14:05:00.000Z\",\"by\":\"Hallow NAS (PC)\",\"at\":\"2026-12-01T14:05:00.000Z\"},{\"target\":\"kind:update\",\"until\":null,\"by\":\"Pixel 9\",\"at\":\"2026-11-30T10:00:00.000Z\"}]" : "[]";
            return "{\"open\":[" + string.Join(",", open) + "],\"history\":[" + string.Join(",", hist) + "],\"mutes\":" + mutes + "}";
        }

        // media-server's log with Docker's timestamps (one line a minute), the made-up secret masked like the agent does
        public static string StampedLog(int lines)
        {
            var words = new[] { "GET /web/index.html 200 4ms", "scanning library: 1,204 items", "DB_PASSWORD=[hidden]", "transcoder ready (2 threads)", "GET /api/items?limit=50 200 31ms", "warning: slow disk read on /media/films (812 ms)", "session started for living-room TV", "thumbnail cache: 98% hit rate" };
            var sb = new StringBuilder(); var start = Demo.Today.AddMinutes(-lines);
            for (int i = 0; i < lines; i++) sb.Append(start.AddMinutes(i).AddMilliseconds(i * 7).ToString("yyyy-MM-ddTHH:mm:ss.fff", CultureInfo.InvariantCulture) + "123456Z [made up] " + words[i % words.Length] + "\n");
            return sb.ToString();
        }
    }
}
