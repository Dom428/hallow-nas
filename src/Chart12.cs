// Hallow NAS 1.2 - a small line chart for the graphs and the storage trends, drawn in code (no chart library): faint grid lines, the
// y scale on the left, a few times along the bottom, one line per series (a gap where there's no data), an optional dashed threshold.
// Colours come from the theme (light and dark); it is never colour-only - every chart has a legend with names and a text summary, and
// its accessible name says what it shows.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Media;

namespace HallowNAS
{
    public class ChartSeries { public string Name; public double?[] Values; public Brush Stroke; public bool Dashed; }

    public class LineChart : FrameworkElement
    {
        public List<ChartSeries> Series = new List<ChartSeries>();
        public long[] Times;                         // unix ms, one per value
        public double? Max;                          // fixed top (100 for percent); else from the data
        public double? Threshold; public string ThresholdLabel;
        public Func<double, string> YFormat = v => v.ToString("0", CultureInfo.InvariantCulture);
        public bool LongRange;                       // 7 days: dates along the bottom, else times
        public bool Local = true;                    // times shown in local time (--snap: as given)

        public LineChart() { Height = 150; SnapsToDevicePixels = true; }

        static double Nice(double v)
        {
            if (v <= 0) return 1;
            var p = Math.Pow(10, Math.Floor(Math.Log10(v))); var f = v / p;
            return (f <= 1 ? 1 : f <= 2 ? 2 : f <= 2.5 ? 2.5 : f <= 5 ? 5 : 10) * p;
        }
        public double Top()
        {
            if (Max.HasValue) return Max.Value;
            var all = Series.SelectMany(s => s.Values ?? new double?[0]).Where(x => x.HasValue).Select(x => x.Value).ToList();
            var m = all.Count == 0 ? 1 : all.Max(); if (Threshold.HasValue) m = Math.Max(m, Threshold.Value);
            return Nice(m * 1.1);
        }
        FormattedText Text(string s, Brush b, double size = 10.5)
        {
            return new FormattedText(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal), size, b, 1.0);
        }
        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight; if (w < 40 || h < 40) return;
            var muted = Ui.Res("Muted"); var line = Ui.Res("Line");
            var top = Top();
            var labels = new[] { top, top / 2, 0 }.Select(v => YFormat(v)).ToList();
            double left = Math.Max(28, labels.Max(l => Text(l, muted).Width) + 8), bottom = 18, right = 6, topPad = 6;
            double pw = w - left - right, ph = h - bottom - topPad;
            var grid = new Pen(line, 1); grid.Freeze();
            for (int i = 0; i < 3; i++)
            {
                double y = Math.Round(topPad + ph * i / 2.0) + 0.5;
                dc.DrawLine(grid, new Point(left, y), new Point(w - right, y));
                var t = Text(labels[i], muted); dc.DrawText(t, new Point(left - 6 - t.Width, y - t.Height / 2));
            }
            int n = Series.Count == 0 || Series[0].Values == null ? 0 : Series.Max(s => s.Values == null ? 0 : s.Values.Length);
            if (Times != null && Times.Length > 1)
            {
                foreach (var i in new[] { 0, Times.Length / 2, Times.Length - 1 })
                {
                    var d = A12.FromMs(Times[i]); if (Local) d = d.ToLocalTime();
                    var t = Text(LongRange ? d.ToString("ddd d MMM", CultureInfo.InvariantCulture) : d.ToString("HH:mm", CultureInfo.InvariantCulture), muted);
                    double x = left + pw * i / (Times.Length - 1.0) - (i == 0 ? 0 : i == Times.Length - 1 ? t.Width : t.Width / 2);
                    dc.DrawText(t, new Point(x, h - bottom + 3));
                }
            }
            if (Threshold.HasValue && top > 0)
            {
                double y = topPad + ph * (1 - Math.Min(1, Threshold.Value / top));
                var pen = new Pen(Pal.B("#E0A030"), 1.2) { DashStyle = new DashStyle(new double[] { 4, 3 }, 0) }; pen.Freeze();
                dc.DrawLine(pen, new Point(left, y), new Point(w - right, y));
                if (!string.IsNullOrEmpty(ThresholdLabel)) { var t = Text(ThresholdLabel, Pal.B("#E0A030"), 10); dc.DrawText(t, new Point(w - right - t.Width - 2, Math.Max(0, y - t.Height - 1))); }
            }
            if (n < 1) return;
            foreach (var s in Series)
            {
                if (s.Values == null) continue;
                var pen = new Pen(s.Stroke ?? Accent.Brush, 1.8) { LineJoin = PenLineJoin.Round }; if (s.Dashed) pen.DashStyle = new DashStyle(new double[] { 3, 2 }, 0); pen.Freeze();
                var geo = new StreamGeometry();
                using (var g = geo.Open())
                {
                    bool open = false;
                    for (int i = 0; i < s.Values.Length; i++)
                    {
                        var v = s.Values[i];
                        if (!v.HasValue) { open = false; continue; }
                        double x = left + (n == 1 ? pw : pw * i / (n - 1.0)), y = topPad + ph * (1 - Math.Max(0, Math.Min(1, v.Value / top)));
                        if (!open) { g.BeginFigure(new Point(x, y), false, false); open = true; bool lone = i + 1 >= s.Values.Length || !s.Values[i + 1].HasValue; if (lone) g.LineTo(new Point(x + 1.5, y), true, true); }
                        else g.LineTo(new Point(x, y), true, true);
                    }
                }
                geo.Freeze(); dc.DrawGeometry(null, pen, geo);
            }
        }
    }
}
