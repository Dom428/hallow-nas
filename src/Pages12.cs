// Hallow NAS 1.2 - three new pages and the live log:
//   Graphs   CPU, memory, network and each container's CPU / memory over 24 hours or 7 days (the agent's history)
//   Storage  each volume and shared folder: used / free, its growth and "full around ...", the warning threshold (shared with the
//            agent and the phones), and the old copies Hallow NAS left in .hallow-nas - listed, chosen, asked, then deleted
//   Alerts   what needs a look now with Acknowledge and Mute, what's muted, and the last 7 days
//   Docker   a container's log as a live tail with search, Copy and Restart (asks first)
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;

namespace HallowNAS
{
    public partial class MainWindow
    {
        static readonly string[] SeriesHex = { null, "#4FB3D9", "#E0A030", "#6ED28C", "#C07AE0", "#E07A9A" };
        static Brush SeriesBrush(int i) { var h = SeriesHex[i % SeriesHex.Length]; return h == null ? (Brush)Accent.Brush : Pal.B(h); }
        static string Pct(double v) { return Math.Round(v).ToString(CultureInfo.InvariantCulture) + "%"; }
        static string Bytes(double v) { return v <= 0 ? "0" : Fmt.Size((long)Math.Round(v)); }
        static string Rate(double v) { return v <= 0 ? "0" : A12.Rate(v); }

        // a line swatch + name + summary (so a chart is never colour-only)
        static UIElement Legend(Brush b, bool dashed, string name, string summary)
        {
            var dp = new DockPanel { Margin = new Thickness(0, 3, 0, 0) };
            var sw = new Border { Width = 16, Height = 3, Background = dashed ? null : b, BorderBrush = b, BorderThickness = dashed ? new Thickness(0, 0, 0, 1.5) : new Thickness(0), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
            DockPanel.SetDock(sw, Dock.Left); dp.Children.Add(sw);
            var t = new TextBlock { FontSize = 11.5, Foreground = Ui.Res("Muted"), TextWrapping = TextWrapping.Wrap };
            t.Inlines.Add(new System.Windows.Documents.Run(name) { Foreground = Ui.Res("Text"), FontWeight = FontWeights.SemiBold });
            if (summary != null) t.Inlines.Add(new System.Windows.Documents.Run("   " + summary));
            dp.Children.Add(t);
            return dp;
        }
        LineChart Chart(AgentHistory h, double? max, Func<double, string> fmt, params ChartSeries[] series)
        {
            var c = new LineChart { Times = h.Times, Max = max, YFormat = fmt, LongRange = h.Range == "7d", Local = !C.SnapMode, Margin = new Thickness(0, 6, 0, 4) };
            c.Series.AddRange(series);
            return c;
        }
        UIElement ChartCard(string title, LineChart chart, List<Tuple<ChartSeries, string>> legend)
        {
            var st = new StackPanel(); st.Children.Add(Ui.Label(title)); st.Children.Add(chart);
            foreach (var l in legend) st.Children.Add(Legend(l.Item1.Stroke, l.Item1.Dashed, l.Item1.Name, l.Item2));
            AName(chart, title + ": " + string.Join("; ", legend.Select(l => l.Item1.Name + " " + l.Item2)));
            return Card(st);
        }
        static double Avg(double?[] v) { var x = (v ?? new double?[0]).Where(y => y.HasValue).Select(y => y.Value).ToList(); return x.Count == 0 ? 0 : x.Average(); }
        static double Peak(double?[] v) { var x = (v ?? new double?[0]).Where(y => y.HasValue).Select(y => y.Value).ToList(); return x.Count == 0 ? 0 : x.Max(); }
        static double? Last(double?[] v) { return (v ?? new double?[0]).LastOrDefault(y => y.HasValue); }

        UIElement NeedsAgent(StackPanel sp, string feature, string what)
        {
            var a = C.R.Agent; string msg;
            if (!C.S.AgentEnabled) msg = what + " come from the Hallow NAS agent, and Phone access is off in Settings.";
            else if (a == null || !a.Reachable) msg = what + " come from the Hallow NAS agent, which isn't running on the NAS yet. Phone access installs it.";
            else if (!a.KeyOk || a.Status == null) msg = a.KeyProblem ?? a.Error ?? "The agent didn't answer.";
            else if (!a.Has(feature)) msg = what + " need the Hallow NAS agent " + Agent.Version + " - the NAS runs " + (a.Version ?? "an older one") + ". Phone access updates it (your settings and paired phones stay).";
            else return null;
            var n = Notice("circle-info", Accent.Brush, WithButton(Wrap(msg, "Text"), Ui.Ghost("Open Phone access", null, () => Go("phone"))));
            sp.Children.Add(n); return n;
        }

        // ================================================================ Graphs
        UIElement GraphsPage()
        {
            var sp = PageStack();
            var range = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (var r in new[] { new[] { "24h", "24 hours" }, new[] { "7d", "7 days" } })
            {
                var key = r[0]; var b = new SwitchToggle { Content = r[1], Style = Ui.St("Ghost"), IsChecked = C.HistRange == key, Margin = new Thickness(4, 0, 0, 0), Padding = new Thickness(12, 6, 12, 6) };
                b.Click += (s, e) => C.SetRange(key); AName(b, "Show " + r[1]); range.Children.Add(b);
            }
            sp.Children.Add(Header("Graphs", "The NAS and its containers over the last " + (C.HistRange == "7d" ? "7 days (hourly averages)" : "24 hours (5-minute averages)") + ", kept by the Hallow NAS agent - it looks every minute.", range));
            if (NeedsAgent(sp, "history", "The graphs") != null) return Scroller(sp);
            var h = C.R.Agent.History;
            if (h == null || h.Host == null || h.Times == null || (C.HistRange != h.Range))
            {
                sp.Children.Add(Card(WrapMuted(h == null ? "The agent didn't give its history - Check now asks again." : "Getting the " + (C.HistRange == "7d" ? "7-day" : "24-hour") + " history...")));
                return Scroller(sp);
            }
            var cpu = new ChartSeries { Name = "CPU", Values = h.Host.Cpu, Stroke = SeriesBrush(0) };
            sp.Children.Add(ChartCard("CPU", Chart(h, 100, Pct, cpu), new List<Tuple<ChartSeries, string>> { Tuple.Create(cpu, A12.Describe(h.Host.Cpu, Pct)) }));
            var mem = new ChartSeries { Name = "Memory", Values = h.Host.Mem, Stroke = SeriesBrush(1) };
            sp.Children.Add(ChartCard("Memory", Chart(h, 100, Pct, mem), new List<Tuple<ChartSeries, string>> { Tuple.Create(mem, A12.Describe(h.Host.Mem, Pct)) }));
            var rx = new ChartSeries { Name = "Received", Values = h.Host.Rx, Stroke = SeriesBrush(0) }; var tx = new ChartSeries { Name = "Sent", Values = h.Host.Tx, Stroke = SeriesBrush(2), Dashed = true };
            sp.Children.Add(ChartCard("Network", Chart(h, null, Rate, rx, tx), new List<Tuple<ChartSeries, string>> { Tuple.Create(rx, A12.Describe(h.Host.Rx, Rate)), Tuple.Create(tx, A12.Describe(h.Host.Tx, Rate)) }));
            var conts = (h.Containers ?? new AgentContSeries[0]).ToList();
            if (conts.Count > 0)
            {
                var topCpu = conts.OrderByDescending(c => Avg(c.Cpu)).Take(5).Select((c, i) => new ChartSeries { Name = c.Name, Values = c.Cpu, Stroke = SeriesBrush(i) }).ToArray();
                sp.Children.Add(ChartCard("Containers - CPU" + (conts.Count > 5 ? " (the 5 busiest)" : ""), Chart(h, null, v => v < 10 && v > 0 ? v.ToString("0.#", CultureInfo.InvariantCulture) + "%" : Pct(v), topCpu),
                    topCpu.Select(s => Tuple.Create(s, A12.Describe(s.Values, v => v.ToString("0.#", CultureInfo.InvariantCulture) + "%"))).ToList()));
                var topMem = conts.OrderByDescending(c => Avg(c.Mem)).Take(5).Select((c, i) => new ChartSeries { Name = c.Name, Values = c.Mem, Stroke = SeriesBrush(i) }).ToArray();
                sp.Children.Add(ChartCard("Containers - memory" + (conts.Count > 5 ? " (the 5 biggest)" : ""), Chart(h, null, Bytes, topMem), topMem.Select(s => Tuple.Create(s, A12.Describe(s.Values, Bytes))).ToList()));
                // every container in numbers
                var tb = new StackPanel(); tb.Children.Add(Ui.Label("Every container"));
                var g = new Grid();
                foreach (var w in new[] { 2.2, 1, 1, 1, 1 }) g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(w, GridUnitType.Star) });
                Action<int, int, string, bool> cell = (row, col, text, head) =>
                {
                    var t = head ? T(text, 11, "Muted", FontWeights.SemiBold) : T(text, 12, col == 0 ? "Text" : "Muted", FontWeights.Normal);
                    t.Margin = new Thickness(0, 3, 8, 3); if (col > 0) t.HorizontalAlignment = HorizontalAlignment.Right;
                    Grid.SetRow(t, row); Grid.SetColumn(t, col); g.Children.Add(t);
                };
                g.RowDefinitions.Add(new RowDefinition());
                var heads = new[] { "CONTAINER", "CPU AVERAGE", "CPU PEAK", "MEMORY AVERAGE", "MEMORY NOW" };
                for (int i = 0; i < heads.Length; i++) cell(0, i, heads[i], true);
                int rowN = 1;
                foreach (var c in conts.OrderByDescending(c => Avg(c.Cpu)))
                {
                    g.RowDefinitions.Add(new RowDefinition());
                    Func<double, string> p = v => v.ToString("0.#", CultureInfo.InvariantCulture) + "%";
                    cell(rowN, 0, c.Name, false); cell(rowN, 1, p(Avg(c.Cpu)), false); cell(rowN, 2, p(Peak(c.Cpu)), false); cell(rowN, 3, Bytes(Avg(c.Mem)), false);
                    var l = Last(c.Mem); cell(rowN, 4, l.HasValue && Last(c.Cpu).HasValue && c.Mem.Length > 0 && c.Mem[c.Mem.Length - 1].HasValue ? Bytes(l.Value) : "stopped", false);
                    rowN++;
                }
                tb.Children.Add(g);
                sp.Children.Add(Card(tb));
            }
            var note = WrapMuted("CPU and memory in percent of the whole NAS; a container's memory without the cache Linux can free. Gaps: the agent wasn't looking then (stopped, or the NAS was off)."); note.Margin = new Thickness(4, 0, 0, 0); sp.Children.Add(note);
            return Scroller(sp);
        }

        // ================================================================ Storage
        UIElement StoragePage()
        {
            var sp = PageStack(); var S = C.S;
            var pick = new ComboBox { Style = Ui.St("Combo"), Width = 150 }; AName(pick, "Warning threshold");
            var opts = new List<int> { 70, 75, 80, 85, 90, 95 }; if (!opts.Contains(S.FullPercent)) { opts.Add(S.FullPercent); opts.Sort(); }
            foreach (var o in opts) pick.Items.Add(new ComboBoxItem { Content = "Warn at " + o + "%", Tag = o });
            pick.SelectedIndex = opts.IndexOf(S.FullPercent);
            pick.SelectionChanged += (s, e) => { var it = pick.SelectedItem as ComboBoxItem; if (it != null) C.SetThreshold((int)it.Tag); };
            sp.Children.Add(Header("Storage", "How full each volume and shared folder is, how fast it grows and when it would be full at that rate. The warning threshold is shared with the agent and your phones.", pick));
            var a = C.R.Agent; var stg = a != null ? a.Storage : null;
            if (stg == null)
            {
                NeedsAgent(sp, "storage", "Growth trends and \"full around\"");
                var vols = C.R.Probe != null ? C.R.Probe.Volumes : new List<VolumeInfo>();
                if (vols.Count > 0)
                {
                    var st = new StackPanel(); st.Children.Add(Ui.Label("Volumes (now, over SSH)"));
                    foreach (var v in vols) { var row = (FrameworkElement)StorageRow(v.Name, "Volume", v.UsedKb * 1024.0, v.SizeKb * 1024.0, null, null, false); row.Margin = new Thickness(0, 4, 0, 10); st.Children.Add(row); }
                    sp.Children.Add(Card(st));
                }
            }
            else
            {
                var items = (stg.Items ?? new AgentStorageItem[0]).ToList();
                if (items.Count == 0) sp.Children.Add(Card(WrapMuted("The agent has no volumes to show (VOLUMES in its .env).")));
                foreach (var it in items) sp.Children.Add(Card(StorageRow(it.Name, it.Kind == "folder" ? "Shared folder" : "Volume", it.Used ?? 0, it.Total ?? 0, it, stg, it.Partial)));
                if (!items.Any(i => i.Kind == "folder"))
                {
                    var n = WrapMuted("Shared folders can be listed here too: FOLDERS in the agent's .env, each folder mounted read-only (README: Storage)."); n.Margin = new Thickness(4, -6, 0, 14); sp.Children.Add(n);
                }
            }
            sp.Children.Add(Card(OldCopiesCard()));
            return Scroller(sp);
        }
        UIElement StorageRow(string name, string kind, double used, double total, AgentStorageItem it, AgentStorage stg, bool partial)
        {
            var st = new StackPanel();
            double pct = total > 0 ? 100 * used / total : 0; int thr = C.S.FullPercent; bool warn = total > 0 && pct >= thr, bad = pct >= 97;
            var head = new DockPanel();
            var p = T(total > 0 ? Math.Floor(pct) + "%" : "?", 15, "Text", FontWeights.SemiBold); if (warn) p.Foreground = bad ? Red : Amber; DockPanel.SetDock(p, Dock.Right); head.Children.Add(p);
            var left = new WrapPanel(); var nm = T(name, 13, "Text", FontWeights.SemiBold); nm.Margin = new Thickness(0, 0, 8, 0); left.Children.Add(nm); left.Children.Add(QuietChip(kind));
            head.Children.Add(left); st.Children.Add(head);
            st.Children.Add(Muted(total > 0 ? Fmt.Size((long)used) + " of " + Fmt.Size((long)total) + " used  ·  " + Fmt.Size((long)(total - used)) + " free" + (kind == "Shared folder" ? " on its volume" : "") : Fmt.Size((long)used) + " used"));
            st.Children.Add(Bar(pct, warn ? (bad ? Red : Amber) : (Brush)Accent.FillBrush));
            if (it != null)
            {
                var tr = WrapMuted(A12.Trend(it, thr, NowUtc) + (partial ? " The folder is so big that it was measured only in part." : "")); tr.Margin = new Thickness(0, 8, 0, 0);
                var days = A12.DaysToFull(it, NowUtc); if (days.HasValue && stg != null && days.Value <= stg.SoonDays) tr.Foreground = Amber;
                st.Children.Add(tr);
                var pts = it.Points ?? new double[0][];
                if (pts.Length >= 2 && total > 0)
                {
                    var ch = new LineChart { Height = 110, Times = pts.Select(x => (long)x[0]).ToArray(), Max = null, Threshold = kind == "Volume" ? total * thr / 100 : (double?)null, ThresholdLabel = thr + "%", YFormat = Bytes, LongRange = true, Local = !C.SnapMode, Margin = new Thickness(0, 8, 0, 0) };
                    ch.Series.Add(new ChartSeries { Name = name, Values = pts.Select(x => (double?)x[1]).ToArray(), Stroke = Accent.Brush });
                    AName(ch, name + " over the last 30 days: " + A12.Trend(it, thr, NowUtc));
                    st.Children.Add(ch);
                }
            }
            return st;
        }
        UIElement OldCopiesCard()
        {
            var st = new StackPanel(); st.Children.Add(Ui.Label("Old update copies"));
            st.Children.Add(WrapMuted("Each update keeps the version before it in the service's " + Allow.Ns + " folder on the NAS (backup-<time>), and a rollback keeps the one it moved aside (undone-<time>). Hallow NAS lists them here; you choose which to delete, and it asks first. The copy kept for Roll back and everything else on the NAS are never touched."));
            var row = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
            var look = Ui.Ghost(C.OldBusy ? "Looking..." : C.OldCopies == null ? "Look for old copies" : "Look again", "Lists " + Allow.Ns + " in each service folder over SSH (read only)", C.FindOldCopies);
            look.IsEnabled = !C.OldBusy && C.S.SshReady; look.Margin = new Thickness(0, 0, 8, 0); row.Children.Add(look);
            var del = new Button { Content = "Delete selected...", Style = Ui.St("Btn"), Padding = new Thickness(14, 7, 14, 7), IsEnabled = !C.OldBusy && !C.Busy && C.OldChosen.Count > 0, ToolTip = "Asks first, listing each folder" };
            del.Click += (s, e) => C.RemoveOldCopies(); row.Children.Add(del);
            if (!C.S.SshReady) { var n = WrapMuted("Needs SSH (Settings > Connection)."); n.Margin = new Thickness(0, 6, 0, 0); st.Children.Add(n); }
            if (C.OldError != null) { var n = WrapMuted(C.OldError); n.Margin = new Thickness(0, 6, 0, 0); n.Foreground = Amber; st.Children.Add(n); }
            if (C.OldCopies != null)
            {
                if (C.OldCopies.Count == 0) { var n = WrapMuted("No old copies - nothing to clean up."); n.Margin = new Thickness(0, 8, 0, 0); st.Children.Add(n); }
                foreach (var g in C.OldCopies.GroupBy(x => x.Service))
                {
                    var h = T(g.Key, 12.5, "Text", FontWeights.SemiBold); h.Margin = new Thickness(0, 10, 0, 2); st.Children.Add(h);
                    foreach (var c in g)
                    {
                        var path = c.Path;
                        var cb = new SwitchBox { IsChecked = C.OldChosen.Contains(path), IsEnabled = !c.KeptForRollBack && !C.OldBusy, Margin = new Thickness(0, 4, 0, 4), VerticalContentAlignment = VerticalAlignment.Top };
                        var txt = new StackPanel { Margin = new Thickness(6, 0, 0, 0) };
                        txt.Children.Add(T(c.Name + (c.Kb >= 0 ? "   " + Fmt.Size(c.Kb * 1024) : ""), 12.5, "Text", FontWeights.Normal));
                        txt.Children.Add(Muted((c.Made.HasValue ? c.Made.Value.ToString("d MMM yyyy, HH:mm", CultureInfo.InvariantCulture) + "  ·  " : "") + c.KindText + (c.KeptForRollBack ? "  ·  kept for Roll back" : "")));
                        cb.Content = txt; AName(cb, c.Service + " " + c.Name + (c.KeptForRollBack ? ", kept for Roll back" : ""));
                        cb.Checked += (s, e) => { C.OldChosen.Add(path); del.IsEnabled = !C.OldBusy && !C.Busy; };
                        cb.Unchecked += (s, e) => { C.OldChosen.Remove(path); del.IsEnabled = !C.OldBusy && !C.Busy && C.OldChosen.Count > 0; };
                        st.Children.Add(cb);
                    }
                }
            }
            st.Children.Add(row);
            return st;
        }

        // ================================================================ Alerts
        static string KindWord(string k)
        {
            switch (k) { case "container": return "container"; case "image": case "update": return "update"; case "full": case "volume": case "storage": return "storage"; case "drive": return "drive"; case "down": case "service": return "service"; case "backup": return "backup"; case "agent": return "agent"; }
            return k ?? "other";
        }
        FrameworkElement LevelIcon(bool red, string level, string kind)
        {
            return red || level == "critical" ? Ic("triangle-exclamation", 15, Red) : level == "info" || kind == "update" || kind == "image" ? Ic("circle-info", 15, Accent.Brush) : Ic("triangle-exclamation", 15, Amber);
        }
        UIElement AlertsPage()
        {
            var sp = PageStack();
            UIElement right = null;
            if (C.NewAlerts > 0) right = Ui.Ghost("Acknowledge all", "Mark every alert as seen (here, and on the agent for your phones)", C.AckAll);
            sp.Children.Add(Header("Alerts", "What needs a look, and the last 7 days. Acknowledge = you've seen it. Mute = no notifications for a while - for the agent's alerts on your phones too.", right == null ? new UIElement[0] : new[] { right }));
            var now = new StackPanel(); now.Children.Add(Ui.Label("Now" + (C.AlertsNow.Count > 0 ? "  ·  " + C.AlertsNow.Count + (C.NewAlerts > 0 ? ", " + C.NewAlerts + " new" : "") : "")));
            if (C.AlertsNow.Count == 0) now.Children.Add(Row(Ic("circle-check", 18, Green), "Nothing needs a look", C.LastCheck.HasValue ? "Checked " + Fmt.Time(C.LastCheck.Value) + "." : "Check now looks at the NAS.", null));
            foreach (var a in C.AlertsNow.OrderByDescending(x => x.Red).ThenBy(x => x.AckAt.HasValue))
            {
                var al = a;
                var bits = new List<string>();
                if (a.Since.HasValue) bits.Add("since " + Shown(a.Since.Value).ToString("d MMM, HH:mm", CultureInfo.InvariantCulture));
                bits.Add(a.AgentId != null ? "from the agent" : "found by this PC");
                if (a.AckAt.HasValue) bits.Add("acknowledged" + (a.AckBy != null ? " by " + a.AckBy : ""));
                if (a.Muted) bits.Add("muted");
                var btns = new StackPanel { Orientation = Orientation.Horizontal };
                if (!a.AckAt.HasValue) { var ack = Ui.Ghost("Acknowledge", "Mark it as seen", () => C.AckAlert(al)); ack.Margin = new Thickness(0, 0, 4, 0); btns.Children.Add(ack); }
                var mb = Ui.Ghost(a.Muted ? "Muted" : "Mute", "No notifications for this alert for a while", null); AName(mb, "Mute " + KindWord(a.AgentKind ?? a.Kind) + " alert");
                var menu = MuteMenu(al); mb.Click += (s, e) => { menu.PlacementTarget = mb; menu.Placement = PlacementMode.Bottom; menu.IsOpen = true; };
                btns.Children.Add(mb);
                var r = Row(LevelIcon(a.Red, a.Level, a.Kind), a.Text, string.Join("  ·  ", bits), btns);
                ((TextBlock)((StackPanel)r.Children[r.Children.Count - 1]).Children[0]).TextWrapping = TextWrapping.Wrap;
                ((TextBlock)((StackPanel)r.Children[r.Children.Count - 1]).Children[0]).FontWeight = a.AckAt.HasValue ? FontWeights.Normal : FontWeights.SemiBold;
                now.Children.Add(r);
            }
            sp.Children.Add(Card(now));
            // muted
            var mutes = new List<Tuple<string, string, bool>>();   // what, until, on the agent
            var centre = C.R.Agent != null ? C.R.Agent.Centre : null;
            if (centre != null && centre.Mutes != null) foreach (var m in centre.Mutes) mutes.Add(Tuple.Create(m.Target, m.Until, true));
            foreach (var m in C.Book.Mutes) mutes.Add(Tuple.Create(m.Target, m.Until.HasValue ? m.Until.Value.ToString("o") : null, false));
            if (mutes.Count > 0)
            {
                var mc = new StackPanel(); mc.Children.Add(Ui.Label("Muted"));
                foreach (var m in mutes)
                {
                    var target = m.Item1; var onAgent = m.Item3; var until = A12.Iso(m.Item2);
                    var what = target.StartsWith("kind:") ? "Every " + KindWord(target.Substring(5)) + " alert" : (C.AlertsNow.FirstOrDefault(x => x.AgentId == target || x.Key == target) ?? new Alert { Text = target }).Text;
                    mc.Children.Add(Row(Ic("bell", 15, Ui.Res("Muted")), what, (until.HasValue ? "until " + Shown(until.Value).ToString("d MMM, HH:mm", CultureInfo.InvariantCulture) : "until you unmute it") + "  ·  " + (onAgent ? "on the agent (phones too)" : "on this PC"),
                        Ui.Ghost("Unmute", null, () => C.Unmute(target, onAgent))));
                }
                sp.Children.Add(Card(mc));
            }
            // the last 7 days
            var hist = new List<Tuple<DateTime, DateTime?, string, string, bool, string>>();   // since, cleared, text, level, red, who acknowledged
            if (centre != null && centre.History != null)
                foreach (var x in centre.History) { var s0 = A12.Iso(x.Since); if (s0.HasValue) hist.Add(Tuple.Create(s0.Value, x.Open ? null : A12.Iso(x.Cleared), x.Text, x.Level, x.Level == "critical", x.Ack != null ? x.Ack.By : null)); }
            foreach (var e in C.Book.Entries) if (!e.Cleared.HasValue || e.Cleared.Value > NowUtc.AddDays(-7)) hist.Add(Tuple.Create(e.Since, e.Cleared, e.Text, e.Red ? "critical" : "warning", e.Red, e.AckAt.HasValue ? "this PC" : null));
            var hc = new StackPanel(); hc.Children.Add(Ui.Label("The last 7 days"));
            if (hist.Count == 0) hc.Children.Add(WrapMuted(centre == null ? "Nothing yet. With the Hallow NAS agent " + Agent.Version + ", its alerts are kept here too." : "Nothing in the last 7 days."));
            foreach (var x in hist.OrderByDescending(x => x.Item1).Take(60))
            {
                var dur = (x.Item2 ?? NowUtc) - x.Item1;
                var sub = Shown(x.Item1).ToString("ddd d MMM, HH:mm", CultureInfo.InvariantCulture) + (x.Item2.HasValue ? " - " + Shown(x.Item2.Value).ToString("HH:mm", CultureInfo.InvariantCulture) + " (" + Span(dur) + ")" : "  ·  still open") + (x.Item6 != null ? "  ·  acknowledged by " + x.Item6 : "");
                var r = Row(LevelIcon(x.Item5, x.Item4, null), x.Item3, sub, x.Item2.HasValue ? (UIElement)QuietChip("Cleared") : WarnChip("Open"));
                var tbk = (TextBlock)((StackPanel)r.Children[r.Children.Count - 1]).Children[0]; tbk.FontWeight = FontWeights.Normal; tbk.TextWrapping = TextWrapping.Wrap;
                hc.Children.Add(r);
            }
            sp.Children.Add(Card(hc));
            return Scroller(sp);
        }
        static string Span(TimeSpan t) { return t.TotalMinutes < 1 ? "under a minute" : t.TotalHours < 1 ? (int)t.TotalMinutes + " min" : t.TotalDays < 1 ? (int)t.TotalHours + " h " + t.Minutes + " min" : (int)t.TotalDays + " days"; }
        ContextMenu MuteMenu(Alert a)
        {
            var m = new ContextMenu(); var kw = KindWord(a.AgentKind ?? a.Kind);
            Action<string, bool, double?> add = (text, kind, hours) => { var mi = new MenuItem { Header = text }; mi.Click += (s, e) => C.MuteAlert(a, kind, hours); m.Items.Add(mi); };
            add("This alert for an hour", false, 1); add("This alert for a day", false, 24); add("This alert for a week", false, 168); add("This alert until I unmute it", false, null);
            m.Items.Add(new Separator());
            add("Every " + kw + " alert for a day", true, 24); add("Every " + kw + " alert until I unmute them", true, null);
            return m;
        }

        // ================================================================ the live log (on the Docker page)
        TextBox logBox; TextBlock logCount; DispatcherTimer tailTimer; bool logSearchFocus;
        void InitTail()
        {
            if (C.SnapMode) return;
            tailTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            tailTimer.Tick += (s, e) => { if (Page == "docker" && IsVisible && C.Tail != null && C.Tail.Live) C.PollTail(); };
            tailTimer.Start();
            C.TailChanged += () => FillLog(true);
        }
        void FillLog(bool follow)
        {
            var t = C.Tail; if (t == null || logBox == null) return;
            var shown = t.Shown();
            var atEnd = logBox.VerticalOffset + logBox.ViewportHeight >= logBox.ExtentHeight - 4;
            logBox.Text = string.Join("\n", shown.Select(l => l.Text));
            if (logCount != null) logCount.Text = (t.Search.Trim().Length > 0 ? shown.Count + " of " + Fmt.Count(t.Lines.Count, "line") + " with \"" + t.Search.Trim() + "\"" : Fmt.Count(t.Lines.Count, "line")) + (t.Live ? "  ·  live" : t.Stamped ? "  ·  paused" : "");
            if (follow && (atEnd || t.Live)) logBox.ScrollToEnd();
        }
        UIElement LogCard()
        {
            var t = C.Tail; var st = new StackPanel();
            var c = C.AgentContainers().FirstOrDefault(x => x.Name == t.Name);
            var head = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            var btns = new StackPanel { Orientation = Orientation.Horizontal };
            if (t.Stamped)
            {
                var live = new SwitchToggle { Content = t.Live ? "Live" : "Paused", Style = Ui.St("Ghost"), IsChecked = t.Live, Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(0, 0, 4, 0), ToolTip = "New lines every few seconds" };
                live.Click += (s, e) => { t.Live = !t.Live; t.Error = null; C.Fire(); }; AName(live, "Live log"); btns.Children.Add(live);
            }
            var copy = Ui.Ghost("Copy", "Copy the lines shown (the ones with your search, if any)", C.CopyLogs); copy.Margin = new Thickness(0, 0, 4, 0); btns.Children.Add(copy);
            if (c != null && c.Running)
            {
                bool can = C.R.Agent.Status.Actions && !c.Protected;
                var rs = Ui.Ghost("Restart...", can ? "Restart " + c.Name + " (asks first)" : c.Protected ? "Protected - never restarted from here" : "The agent is read-only", () => C.ContainerAction(t.Name, "restart"));
                rs.IsEnabled = can && !C.ContainersBusy.Contains(c.Name); rs.Margin = new Thickness(0, 0, 4, 0); btns.Children.Add(rs);
            }
            var cl = Ui.IconBtn("x", "Close the log", C.CloseLogs); AName(cl, "Close the log"); btns.Children.Add(cl);
            DockPanel.SetDock(btns, Dock.Right); head.Children.Add(btns);
            var ttl = new StackPanel(); ttl.Children.Add(T(t.Name + " - log", 14, "Text", FontWeights.SemiBold));
            ttl.Children.Add(Muted(t.Stamped ? "Secrets are masked by the agent  ·  the newest lines at the bottom" : "The last 200 lines - the live log needs the agent " + Agent.Version));
            head.Children.Add(ttl); st.Children.Add(head);
            var sr = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            logCount = Muted(""); logCount.Margin = new Thickness(12, 0, 0, 0); DockPanel.SetDock(logCount, Dock.Right); sr.Children.Add(logCount);
            var sl = Muted("Search"); sl.Margin = new Thickness(0, 0, 8, 0); DockPanel.SetDock(sl, Dock.Left); sr.Children.Add(sl);
            var search = new TextBox { Text = t.Search, Style = Ui.St("Field") }; AName(search, "Search the log");
            search.TextChanged += (s, e) => { t.Search = search.Text; FillLog(false); };
            // the page is rebuilt now and then (a check, a message): typing in the search box carries on
            search.GotKeyboardFocus += (s, e) => logSearchFocus = true;
            search.LostKeyboardFocus += (s, e) => { if (e.NewFocus != null && search.IsVisible) logSearchFocus = false; };
            if (logSearchFocus && !C.SnapMode) search.Loaded += (s, e) => { search.Focus(); search.CaretIndex = search.Text.Length; };
            sr.Children.Add(search); st.Children.Add(sr);
            if (t.Error != null) { var er = WrapMuted(t.Error); er.Foreground = Amber; er.Margin = new Thickness(0, 0, 0, 6); st.Children.Add(er); }
            logBox = new TextBox { Style = Ui.St("Code"), Height = 320, TextWrapping = TextWrapping.NoWrap, IsReadOnly = true, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto };
            AName(logBox, t.Name + " log");
            st.Children.Add(logBox);
            FillLog(false);
            logBox.Loaded += (s, e) => logBox.ScrollToEnd();
            if (t.Lines.Count == 0 && t.Error == null) logBox.Text = "Getting the log...";
            return new Border { Child = st, Margin = new Thickness(22, 4, 0, 12), Padding = new Thickness(14, 12, 14, 12), CornerRadius = new CornerRadius(8), BorderBrush = Ui.Res("Line"), BorderThickness = new Thickness(1) };
        }
    }
}
