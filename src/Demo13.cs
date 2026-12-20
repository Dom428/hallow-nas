// Hallow NAS 1.3 - made-up history for --snap and the tests: four days of this PC's checks every 15 minutes (the PC asleep from
// 01:00 to 07:00 each night), three drives' temperatures and the two Hallow services' response times. All invented, always the
// same (no randomness), never written anywhere.
using System;
using System.Collections.Generic;
using System.Linq;

namespace HallowNAS
{
    public static class Demo13
    {
        static readonly DateTime Epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        static long Ms(DateTime t) { return (long)(DateTime.SpecifyKind(t, DateTimeKind.Utc) - Epoch).TotalMilliseconds; }

        public static PcHistory History(DemoCase c) { return History(c, 4); }
        public static PcHistory History(DemoCase c, int days)
        {
            var h = new PcHistory(null);
            var end = Demo.Today; int n = days * 24 * 4;
            for (int i = n - 1; i >= 0; i--)
            {
                var t = end.AddMinutes(-15 * i);
                if (t.Hour >= 1 && t.Hour < 7) continue;   // the PC was asleep
                var ms = Ms(t); double hr = t.Hour + t.Minute / 60.0, day = Math.Sin((hr - 14) / 24.0 * 2 * Math.PI), k = n - i;
                h.Add(h.Drives, "sata1", ms, (int)Math.Round(35 + 3 * day + Math.Sin(k / 7.0)));
                h.Add(h.Drives, "sata2", ms, (int)Math.Round(37 + 4 * day + Math.Sin(k / 5.0) + (c == DemoCase.DriveWarning ? 18.0 * i / n : 0)));
                h.Add(h.Drives, "nvme0", ms, (int)Math.Round(41 + 5 * day + (k % 23 == 3 ? 9 : 0)));
                // (the "drive warning" case: sata2 ran up to 18 °C warmer four days ago, cooling to today's 38 °C)
                // Places: a short outage two days ago (its update), Assist: down for the last hour in the "service down" case
                bool placesDown = i >= 192 && i < 195, assistDown = c == DemoCase.ServiceDown && i < 4;
                h.Add(h.Services, "places", ms, placesDown ? PcHistory.Down : (int)Math.Round(18 + 6 * day + 4 * Math.Sin(k / 3.0) + (k % 31 == 7 ? 140 : 0)));
                h.Add(h.Services, "assist", ms, assistDown ? PcHistory.Down : (int)Math.Round(34 + 8 * day + 5 * Math.Sin(k / 4.0) + (k % 41 == 9 ? 210 : 0)));
            }
            return h;
        }
    }
}
