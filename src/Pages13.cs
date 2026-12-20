// Hallow NAS 1.3 - two graphs from this PC's own history (History13.cs), drawn with the 1.2 line chart (Chart12.cs):
//   Drive temperature   on the Overview under Drives: one line per drive, the dashed warning line at 60 °C (where the drive list
//                       says "hot")
//   Service response    on Services under the services: one line per Hallow service (its /healthz), a gap where it was down
// Both with a 24 hours / 7 days switch, a legend with words and numbers (never colour only), and "Not enough history yet" until a
// series has two samples.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace HallowNAS
{
    public partial class MainWindow
    {
        static string Deg(double v) { return Math.Round(v).ToString(CultureInfo.InvariantCulture) + " °C"; }
        static string Millis(double v) { return v >= 1000 ? (v / 1000).ToString("0.#", CultureInfo.InvariantCulture) + " s" : Math.Round(v).ToString(CultureInfo.InvariantCulture) + " ms"; }

        UIElement PcRangeSwitch()
        {
            var range = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top };
            foreach (var r in new[] { new[] { "24h", "24 hours" }, new[] { "7d", "7 days" } })
            {
                var key = r[0]; var b = new ToggleButton { Content = r[1], Style = Ui.St("Ghost"), IsChecked = C.PcRange == key, Margin = new Thickness(4, 0, 0, 0), Padding = new Thickness(10, 4, 10, 4), FontSize = 11.5 };
                b.Click += (s, e) => C.SetPcRange(key); AName(b, "Show " + r[1]); range.Children.Add(b);
            }
            return range;
        }
        // a card: title + the range switch, then the chart and its legend, or "Not enough history yet"
        Border PcChartCard(string title, string what, PcChart ch, Func<string, string> name, Func<int, string> extra, Func<double, string> fmt, double? max, double? threshold, string thresholdLabel)
        {
            var st = new StackPanel();
            var head = new DockPanel(); var sw = PcRangeSwitch(); DockPanel.SetDock(sw, Dock.Right); head.Children.Add(sw);
            head.Children.Add(Ui.Label(title)); st.Children.Add(head);
            var days = C.PcRange == "7d" ? "7 days (hourly)" : "24 hours";
            if (!ch.Enough)
            {
                var t = WrapMuted("Not enough history yet. Hallow NAS keeps " + what + " each time it looks at the NAS (on this PC only, for 7 days) - the graph starts after two checks.");
                t.Margin = new Thickness(0, 4, 0, 0); st.Children.Add(t);
                return Card(st);
            }
            var c = new LineChart { Times = ch.Times, Max = max, YFormat = fmt, LongRange = C.PcRange == "7d", Local = !C.SnapMode, Threshold = threshold, ThresholdLabel = thresholdLabel, Margin = new Thickness(0, 6, 0, 4) };
            var legend = new List<Tuple<ChartSeries, string>>();
            for (int i = 0; i < ch.Keys.Count; i++)
            {
                var s = new ChartSeries { Name = name(ch.Keys[i]), Values = ch.Values[i], Stroke = SeriesBrush(i), Dashed = i >= SeriesHex.Length };
                c.Series.Add(s);
                var e = extra(i); legend.Add(Tuple.Create(s, A12.Describe(s.Values, fmt) + (string.IsNullOrEmpty(e) ? "" : "  ·  " + e)));
            }
            st.Children.Add(c);
            foreach (var l in legend) st.Children.Add(Legend(l.Item1.Stroke, l.Item1.Dashed, l.Item1.Name, l.Item2));
            var note = WrapMuted("The last " + days + ", from this PC's own checks." + (threshold.HasValue ? " Dashed: " + thresholdLabel + "." : "")); note.Margin = new Thickness(0, 6, 0, 0); st.Children.Add(note);
            AName(c, title + " over the last " + days + ": " + string.Join("; ", legend.Select(l => l.Item1.Name + " " + l.Item2)));
            return Card(st);
        }

        UIElement DriveTempCard()
        {
            var ch = PcHistory.Build(C.PcHist.Drives, C.PcRange, C.NowMs);
            var models = new Dictionary<string, string>();
            foreach (var d in C.R.Drives) { var k = PcHistory.DriveKey(d.Device); if (k != null && !string.IsNullOrEmpty(d.Model)) models[k] = d.Model; }
            var peak = ch.Values.SelectMany(v => v).Where(v => v.HasValue).Select(v => v.Value).DefaultIfEmpty(0).Max();
            return PcChartCard("Drive temperature", "each drive's temperature", ch, k => models.ContainsKey(k) ? k + "  ·  " + models[k] : k, i => null, Deg,
                peak > PcHistory.HotC + 12 ? (double?)null : PcHistory.HotC + 20, PcHistory.HotC, "hot from " + PcHistory.HotC + " °C");
        }

        UIElement ServiceResponseCard()
        {
            var ch = PcHistory.Build(C.PcHist.Services, C.PcRange, C.NowMs);
            Func<string, string> name = k => { var d = C.S.Service(k); return d != null && !string.IsNullOrEmpty(d.Name) ? d.Name : k; };
            return PcChartCard("Service response", "each Hallow service's response time", ch, name, i => ch.Downs[i] > 0 ? "down in " + Fmt.Count(ch.Downs[i], "check") : null, Millis, null, null, null);
        }
    }
}
