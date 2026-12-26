// Hallow NAS - the window: Overview (what needs a look, storage, drives, CPU / memory / temperature / uptime, Docker containers with
// the Hallow ones first), Services (each Hallow service: container, health, version against its latest release, Update / Roll back /
// its log; the phone-app update folders), Backups (newest write and size of each backup folder), the job page (an update / rollback
// step by step, the output when something fails), Settings (connection, services, alerts, tray, look, about). First start: Setup.
// 1.1: Docker and Phone access (AgentPages.cs). 1.2: Graphs, Storage, Alerts and the live log (Pages12.cs).
// All built in code; colours come from Theme.xaml.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace HallowNAS
{
    public partial class MainWindow : Window
    {
        readonly Controller C; public bool ClosingForQuit;
        public string Page = "dashboard";
        ScrollViewer scroll; double keepScroll;
        readonly DispatcherTimer soon;

        public MainWindow(Controller c)
        {
            C = c; Title = "Hallow NAS"; Width = 1100; Height = 760; MinWidth = 760; MinHeight = 560;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            soon = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) }; soon.Tick += (s, e) => { soon.Stop(); Refresh(); };
            Rebuild();
            InitTail();
            c.Changed += () => { if (!c.SnapMode) Dispatcher.BeginInvoke(new Action(() => { if (!soon.IsEnabled) soon.Start(); })); };
            Closing += (s, e) =>
            {
                if (ClosingForQuit) return;
                e.Cancel = true;
                if (C.TrayActive) { Hide(); return; }
                if (C.Busy) { Ask.Tell(this, "An update is running", "Hallow NAS is changing something on the NAS right now. Close it when the job is done, so nothing is left half-way."); return; }
                Dispatcher.BeginInvoke(new Action(C.Quit));   // 1.2.1: after Closing is over - Quit closes this window itself, which WPF refuses while it is closing (the crash on quit)
            };
            KeyDown += (s, e) => { if (e.Key == Key.F5) C.Refresh(true); };
        }
        public void Bring() { if (WindowState == System.Windows.WindowState.Minimized) WindowState = System.Windows.WindowState.Normal; Show(); Activate(); }
        public void Go(string page) { Page = page; Rebuild(); }
        void Refresh() { if (scroll != null) keepScroll = scroll.VerticalOffset; Rebuild(); }

        public void Rebuild()
        {
            Ui.Prepare(this);
            var root = new DockPanel { LastChildFill = true };
            var top = Nav(); DockPanel.SetDock(top, Dock.Top); root.Children.Add(top);
            var bar = StatusBar(); DockPanel.SetDock(bar, Dock.Bottom); root.Children.Add(bar);
            if (!string.IsNullOrEmpty(C.Message)) { var m = MessageBar(C.Message, () => C.Say(null)); DockPanel.SetDock(m, Dock.Top); root.Children.Add(m); }
            UIElement body;
            switch (Page)
            {
                case "services": body = ServicesPage(); break;
                case "backups": body = BackupsPage(); break;
                case "docker": body = DockerPage(); break;
                case "phone": body = PhonePage(); break;
                case "graphs": body = GraphsPage(); break;
                case "storage": body = StoragePage(); break;
                case "alerts": body = AlertsPage(); break;
                case "progress": body = C.Job == null ? ServicesPage() : ProgressPage(); break;
                case "settings": body = SettingsPage(); break;
                default: body = C.S.Configured ? DashboardPage() : SetupPage(); break;
            }
            root.Children.Add(body);
            Content = root;
            if (scroll != null && keepScroll > 0) { var k = keepScroll; scroll.Loaded += (s, e) => scroll.ScrollToVerticalOffset(k); scroll.ScrollToVerticalOffset(k); }
            keepScroll = 0;
        }

        // ================================================================ parts
        static TextBlock T(string text, double size, string brushKey, FontWeight w) { return new TextBlock { Text = text, FontSize = size, Foreground = Ui.Res(brushKey), FontWeight = w, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center }; }
        static TextBlock Muted(string text) { return T(text, 11.5, "Muted", FontWeights.Normal); }
        static TextBlock Wrap(string text, string brushKey) { return new TextBlock { Text = text, FontSize = 12.5, Foreground = Ui.Res(brushKey), TextWrapping = TextWrapping.Wrap }; }
        static TextBlock WrapMuted(string text) { var t = Wrap(text, "Muted"); t.FontSize = 11.5; return t; }
        static FrameworkElement Ic(string name, double size, Brush b) { var i = Icons.Make(name, size, b); i.VerticalAlignment = VerticalAlignment.Center; return i; }
        static void AName(UIElement e, string name) { System.Windows.Automation.AutomationProperties.SetName(e, name); }
        static Brush Green { get { return Pal.B("#6ED28C"); } }
        static Brush Red { get { return Pal.B("#E05A64"); } }
        static Brush Amber { get { return Pal.B("#FFB060"); } }
        Border MessageBar(string text, Action close)
        {
            var g = new DockPanel();
            var x = Ui.IconBtn("x", "Dismiss", close); DockPanel.SetDock(x, Dock.Right); g.Children.Add(x);
            var ic = Ic("circle-info", 15, Accent.Brush); ic.Margin = new Thickness(0, 0, 10, 0); DockPanel.SetDock(ic, Dock.Left); g.Children.Add(ic);
            var tb = Wrap(text, "Text"); tb.VerticalAlignment = VerticalAlignment.Center; g.Children.Add(tb);
            return new Border { Child = g, Background = Ui.Res("Panel"), Padding = new Thickness(24, 8, 16, 8) };
        }
        UIElement Header(string title, string sub, params UIElement[] right)
        {
            var dp = new DockPanel { Margin = new Thickness(0, 0, 0, 16) };
            var sp = new WrapPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Right };
            foreach (var r in right) { var fe = r as FrameworkElement; if (fe != null) fe.Margin = new Thickness(8, 0, 0, 4); sp.Children.Add(r); }
            DockPanel.SetDock(sp, Dock.Right); dp.Children.Add(sp);
            var left = new StackPanel();
            left.Children.Add(new TextBlock { Text = title, FontSize = 22, FontWeight = FontWeights.SemiBold, Foreground = Ui.Res("Text"), TextTrimming = TextTrimming.CharacterEllipsis });
            if (sub != null) { var s = WrapMuted(sub); s.FontSize = 12; s.Margin = new Thickness(0, 4, 12, 0); left.Children.Add(s); }
            dp.Children.Add(left);
            return dp;
        }
        static Border Chip(string text, string fg, string bgHex, byte alpha)
        {
            var c = Pal.C(bgHex);
            return new Border { CornerRadius = new CornerRadius(9), Padding = new Thickness(8, 2, 8, 3), Background = new SolidColorBrush(Color.FromArgb(alpha, c.R, c.G, c.B)), VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock { Text = text, FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = Pal.B(fg) } };
        }
        static Border GoodChip(string t) { return Chip(t, Look.IsLight ? "#1B7A44" : "#6ED28C", "#6ED28C", 0x26); }
        static Border BadChip(string t) { return Chip(t, "#E05A64", "#E05A64", 0x30); }
        static Border WarnChip(string t) { return Chip(t, "#FFB060", "#E0A030", 0x26); }
        static Border QuietChip(string t) { return Chip(t, "#8F88A0", "#8F88A0", 0x22); }
        static Border AccentChip(string t) { var c = Accent.Color; return new Border { CornerRadius = new CornerRadius(9), Padding = new Thickness(8, 2, 8, 3), Background = new SolidColorBrush(Color.FromArgb(0x2E, c.R, c.G, c.B)), VerticalAlignment = VerticalAlignment.Center, Child = new TextBlock { Text = t, FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = Accent.Brush } }; }
        static Border Card(UIElement child) { return new Border { Background = Ui.Res("Panel"), CornerRadius = new CornerRadius(10), Padding = new Thickness(20, 14, 20, 16), Margin = new Thickness(0, 0, 0, 14), Child = child }; }
        Border Notice(string icon, Brush iconBrush, UIElement content)
        {
            var dp = new DockPanel();
            var ic = Ic(icon, 15, iconBrush); ic.VerticalAlignment = VerticalAlignment.Top; ic.Margin = new Thickness(0, 2, 12, 0); DockPanel.SetDock(ic, Dock.Left); dp.Children.Add(ic);
            dp.Children.Add(content);
            return new Border { Child = dp, Background = Ui.Res("Panel"), CornerRadius = new CornerRadius(10), Padding = new Thickness(16, 12, 16, 14), Margin = new Thickness(0, 0, 0, 14) };
        }
        static UIElement WithButton(UIElement text, UIElement button)
        {
            var dp = new DockPanel(); var fe = button as FrameworkElement; if (fe != null) { fe.Margin = new Thickness(12, 0, 0, 0); fe.VerticalAlignment = VerticalAlignment.Center; }
            DockPanel.SetDock(button, Dock.Right); dp.Children.Add(button); dp.Children.Add(text); return dp;
        }
        ScrollViewer Scroller(UIElement child) { var sv = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = child, Focusable = false }; scroll = sv; return sv; }
        static StackPanel PageStack() { return new StackPanel { Margin = new Thickness(24, 20, 24, 24) }; }
        static ProgressBar Bar(double pct, Brush fill) { return new ProgressBar { Style = Ui.St("Prog"), Minimum = 0, Maximum = 100, Value = Math.Max(0, Math.Min(100, pct)), Foreground = fill, Margin = new Thickness(0, 6, 0, 0) }; }
        // one row: icon, a title with a muted line under it, something on the right
        static DockPanel Row(FrameworkElement icon, string title, string sub, UIElement right)
        {
            var dp = new DockPanel { Margin = new Thickness(0, 6, 0, 6) };
            if (icon != null) { icon.Margin = new Thickness(0, 2, 12, 0); icon.VerticalAlignment = VerticalAlignment.Top; DockPanel.SetDock(icon, Dock.Left); dp.Children.Add(icon); }
            if (right != null) { var fe = right as FrameworkElement; if (fe != null) { fe.Margin = new Thickness(12, 0, 0, 0); fe.VerticalAlignment = VerticalAlignment.Center; } DockPanel.SetDock(right, Dock.Right); dp.Children.Add(right); }
            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            sp.Children.Add(T(title, 12.5, "Text", FontWeights.SemiBold));
            if (!string.IsNullOrEmpty(sub)) { var s = WrapMuted(sub); s.Margin = new Thickness(0, 2, 0, 0); sp.Children.Add(s); }
            dp.Children.Add(sp);
            return dp;
        }

        // ================================================================ navigation
        UIElement Nav()
        {
            var g = new Grid { Height = 52 };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var brand = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(20, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center };
            brand.Children.Add(new Image { Source = Program.AppIcon(), Width = 22, Height = 22, Margin = new Thickness(0, 0, 9, 0) });
            brand.Children.Add(T("Hallow NAS", 14, "Text", FontWeights.SemiBold));
            g.Children.Add(brand);
            var tabs = new StackPanel { Orientation = Orientation.Horizontal, ClipToBounds = true };
            tabs.Children.Add(NavItem("dashboard", "Overview", C.AlertsNow.Count > 0 ? C.AlertsNow.Count.ToString() : null));
            var ups = C.R.Services.Count(x => x.UpdateAvailable || x.Phone != null && x.Phone.Newer);
            tabs.Children.Add(NavItem("services", "Services", ups > 0 ? ups.ToString() : null));
            tabs.Children.Add(NavItem("graphs", "Graphs", null));
            tabs.Children.Add(NavItem("storage", "Storage", null));
            tabs.Children.Add(NavItem("alerts", "Alerts", C.NewAlerts > 0 ? C.NewAlerts.ToString() : null));
            tabs.Children.Add(NavItem("docker", "Docker", null));
            tabs.Children.Add(NavItem("phone", "Phone", C.R.Agent != null && C.R.Agent.Reachable && C.R.Agent.Behind ? "1" : null));
            tabs.Children.Add(NavItem("backups", "Backups", null));
            if (C.Job != null) tabs.Children.Add(NavItem("progress", C.Busy ? "Updating" : "Last job", null));
            Grid.SetColumn(tabs, 1); g.Children.Add(tabs);
            var gear = new SwitchToggle { Content = "Settings", Tag = "icon", Style = Ui.St("Ghost"), Padding = new Thickness(9, 8, 9, 8), ToolTip = "Settings", IsChecked = Page == "settings", Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center };
            gear.Click += (s, e) => Go("settings"); AName(gear, "Settings");
            Grid.SetColumn(gear, 2); g.Children.Add(gear);
            return new Border { Background = Ui.Res("Bg"), Child = g };
        }
        UIElement NavItem(string page, string label, string count)
        {
            bool on = Page == page || page == "services" && Page == "progress" && C.Job == null;
            var tb = new TextBlock(); tb.Inlines.Add(new System.Windows.Documents.Run(label));
            if (count != null) tb.Inlines.Add(new System.Windows.Documents.Run("  " + count) { FontWeight = FontWeights.Normal, Foreground = Ui.Res("Muted") });
            var b = new SwitchToggle { Content = tb, Style = Ui.St("Tab"), IsChecked = on };
            b.Click += (s, e) => Go(page); AName(b, label);
            return b;
        }
        UIElement StatusBar()
        {
            var dp = new DockPanel { Margin = new Thickness(20, 0, 20, 0) };
            var v = Muted("v" + Program.Version + (C.TrayActive ? "  ·  tray mode" : "")); v.FontSize = 11; DockPanel.SetDock(v, Dock.Right); dp.Children.Add(v);
            var left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            if (C.GameNow)
            {
                var gi = Ic("gamepad", 12, Amber); gi.Margin = new Thickness(0, 0, 6, 0); left.Children.Add(gi);
                var gt = T("A game is running - notifications wait", 11, "Text", FontWeights.Normal); gt.Foreground = Amber; gt.Margin = new Thickness(0, 0, 14, 0); left.Children.Add(gt);
            }
            if (C.Busy)
            {
                var bi = Ic("spinner", 11, Accent.Brush); bi.Margin = new Thickness(0, 0, 6, 0); left.Children.Add(bi);
                var bt = T(C.Job.Title + "...", 11, "Text", FontWeights.Normal); bt.Margin = new Thickness(0, 0, 14, 0); left.Children.Add(bt);
            }
            var bits = new List<string>();
            if (C.Checking) bits.Add("Looking at the NAS...");
            else if (C.LastCheck.HasValue) bits.Add("Checked " + Fmt.Time(C.LastCheck.Value) + "  ·  F5 checks again");
            bits.Add(C.S.SshReady ? (C.R.Reached ? "SSH" : "SSH not connected") : C.S.SmbReady ? "Shared folder only" : "Not set up");
            var r = Muted(string.Join("  ·  ", bits)); r.FontSize = 11; left.Children.Add(r);
            dp.Children.Add(left);
            return new Border { Background = Ui.Res("Panel"), Height = 28, Child = dp };
        }

        // ================================================================ Setup (first start)
        UIElement SetupPage()
        {
            var sp = PageStack(); sp.MaxWidth = 760; sp.HorizontalAlignment = HorizontalAlignment.Left;
            sp.Children.Add(Header("Connect Hallow NAS to your NAS", "It reads the NAS's health over SSH with a key - never a password - and changes something only when you click and confirm."));
            var steps = new StackPanel();
            Action<string, string, string> step = (n, title, text) =>
            {
                var dp = new DockPanel { Margin = new Thickness(0, 4, 0, 12) };
                var num = new Border { Width = 24, Height = 24, CornerRadius = new CornerRadius(12), Background = Ui.Res("PanelHi"), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 0, 12, 0), Child = new TextBlock { Text = n, FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = Accent.Brush, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
                DockPanel.SetDock(num, Dock.Left); dp.Children.Add(num);
                var st = new StackPanel(); st.Children.Add(T(title, 13, "Text", FontWeights.SemiBold)); var w = WrapMuted(text); w.Margin = new Thickness(0, 3, 0, 0); st.Children.Add(w); dp.Children.Add(st);
                steps.Children.Add(dp);
            };
            step("1", "Turn on SSH on the NAS", "In UGOS: Control Panel > Terminal > turn on SSH (port 22 unless you changed it). Use an account in the administrators group.");
            step("2", "Make a key on this PC (once)", "In Windows Terminal: ssh-keygen -t ed25519 -f %USERPROFILE%\\.ssh\\hallow_nas  (press Enter twice for no passphrase - Hallow NAS never types one).");
            step("3", "Put the key's public half on the NAS", "Add the line in hallow_nas.pub to ~/.ssh/authorized_keys of your NAS account. The README has the exact command (you type your NAS password there yourself, once).");
            step("4", "Tell Hallow NAS where to find it", "Fill in the three boxes below and press Connect. It shows the NAS's fingerprint for you to compare before it trusts it.");
            sp.Children.Add(Card(steps));
            var form = new StackPanel();
            form.Children.Add(FieldRow("NAS address", C.S.Host, v => C.S.Host = v.Trim(), "e.g. the NAS's name or address on your home network"));
            form.Children.Add(FieldRow("SSH account", C.S.User, v => C.S.User = v.Trim(), null));
            form.Children.Add(KeyRow());
            var go = new Button { Content = "Connect", Style = Ui.St("Accent"), Padding = new Thickness(18, 8, 18, 8), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(170, 10, 0, 0) };
            go.Click += (s, e) => { Keyboard.ClearFocus(); C.Connect(); };
            form.Children.Add(go);
            sp.Children.Add(Card(form));
            var note = WrapMuted("Only have a password? Hallow NAS never asks for or stores one - make a key with steps 2 and 3 (two minutes). No SSH at all? Type the NAS's shared folder (\\\\NAS\\docker) in Settings > Connection for read-only storage numbers.");
            note.Margin = new Thickness(4, 0, 0, 0);
            sp.Children.Add(note);
            return Scroller(sp);
        }

        // ================================================================ Overview
        UIElement DashboardPage()
        {
            var sp = PageStack(); var r = C.R; var p = r.Probe;
            string sub;
            if (C.Checking && !C.LastCheck.HasValue) sub = "Looking at the NAS...";
            else if (r.Reached) sub = "Connected over SSH" + (p != null && p.UptimeSec >= 0 ? "  ·  up " + Fmt.Uptime(p.UptimeSec) : "");
            else if (r.Share != null) sub = "The shared folder only - storage numbers, no services or drive health (those need SSH).";
            else sub = C.LastCheck.HasValue ? "The NAS wasn't reachable on the last check." : null;
            var check = Ui.Ghost(C.Checking ? "Checking..." : "Check now", "Look at the NAS again (F5) - read only", () => C.Refresh(true)); check.IsEnabled = !C.Checking && !C.Busy;
            sp.Children.Add(Header(C.S.NasName, sub, check));
            if (r.Connection != null)
                sp.Children.Add(Notice("triangle-exclamation", Amber, WithButton(Wrap(r.Connection, "Text"), Ui.Ghost("Open settings", null, () => Go("settings")))));
            // what needs a look
            var att = new StackPanel();
            if (C.AlertsNow.Count == 0)
            {
                if (r.Reached || r.Share != null) att.Children.Add(Row(Ic("circle-check", 18, Green), "Everything looks fine", (r.DrivesKnown ? "No drive warnings, every" : "Every") + " volume under " + C.S.FullPercent + "%, the Hallow services answer and are up to date." + (r.DrivesKnown || !r.Reached ? "" : " Drive health isn't readable over SSH - see Drives below."), null));
                else att.Children.Add(Row(Ic("circle-question", 18, Ui.Res("Muted")), "Nothing to show yet", C.Checking ? "Looking at the NAS..." : "Check now looks at the NAS.", null));
            }
            else
            {
                att.Children.Add(Ui.Label(Fmt.Count(C.AlertsNow.Count, "thing") + " to look at"));
                foreach (var a in C.AlertsNow.OrderByDescending(x => x.Red))
                {
                    var icon = a.Red ? Ic("triangle-exclamation", 15, Red) : a.Kind == "update" || a.Kind == "image" ? Ic("circle-info", 15, Accent.Brush) : Ic("triangle-exclamation", 15, Amber);
                    UIElement act = null;
                    if (a.Kind == "update" || a.Kind == "down") act = Ui.Ghost("Open Services", null, () => Go("services"));
                    else if (a.Kind == "backup") act = Ui.Ghost("Open Backups", null, () => Go("backups"));
                    else if (a.Kind == "container" || a.Kind == "image") act = Ui.Ghost("Open Docker", null, () => Go("docker"));
                    var dp = new DockPanel { Margin = new Thickness(0, 4, 0, 4) };
                    icon.Margin = new Thickness(0, 1, 12, 0); icon.VerticalAlignment = VerticalAlignment.Top; DockPanel.SetDock(icon, Dock.Left); dp.Children.Add(icon);
                    if (act != null) { var fe = (FrameworkElement)act; fe.Margin = new Thickness(12, -4, 0, 0); fe.VerticalAlignment = VerticalAlignment.Top; DockPanel.SetDock(act, Dock.Right); dp.Children.Add(act); }
                    dp.Children.Add(Wrap(a.Text, "Text"));
                    att.Children.Add(dp);
                }
            }
            sp.Children.Add(Card(att));
            // storage
            var vols = p != null ? p.Volumes : r.Share != null ? new List<VolumeInfo> { r.Share } : new List<VolumeInfo>();
            if (vols.Count > 0 || r.Reached)
            {
                var st = new StackPanel(); st.Children.Add(Ui.Label("Storage"));
                if (vols.Count == 0) st.Children.Add(WrapMuted("df didn't list any volumes."));
                foreach (var v in vols)
                {
                    var bad = v.Percent >= 97; var warn = v.Percent >= C.S.FullPercent;
                    var dp = new DockPanel { Margin = new Thickness(0, 6, 0, 8) };
                    var pct = T(Math.Floor(v.Percent) + "%", 12.5, "Text", FontWeights.SemiBold); if (warn) pct.Foreground = bad ? Red : Amber; DockPanel.SetDock(pct, Dock.Right); dp.Children.Add(pct);
                    var left = new StackPanel();
                    left.Children.Add(T(v.Name, 12.5, "Text", FontWeights.SemiBold));
                    left.Children.Add(Muted(Fmt.Size(v.UsedKb * 1024) + " of " + Fmt.Size(v.SizeKb * 1024) + " used  ·  " + Fmt.Size(v.FreeKb * 1024) + " free"));
                    dp.Children.Add(left);
                    var box = new StackPanel(); box.Children.Add(dp); box.Children.Add(Bar(v.Percent, warn ? (bad ? Red : Amber) : (Brush)Accent.FillBrush)); box.Margin = new Thickness(0, 0, 0, 6);
                    st.Children.Add(box);
                }
                sp.Children.Add(Card(st));
            }
            // system
            if (p != null)
            {
                var sys = new StackPanel(); sys.Children.Add(Ui.Label("System"));
                var wp = new System.Windows.Controls.Primitives.UniformGrid { Columns = 4 };
                wp.Children.Add(Tile("gauge-high", "CPU", p.CpuPercent < 0 ? "?" : Math.Round(p.CpuPercent) + "%", p.Load1 < 0 ? null : "load " + p.Load1.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + " on " + Fmt.Count(p.Cpus, "core"), p.CpuPercent >= 90));
                wp.Children.Add(Tile("memory", "Memory", p.MemPercent < 0 ? "?" : Math.Round(p.MemPercent) + "%", p.MemTotalKb <= 0 ? null : Fmt.Size((p.MemTotalKb - p.MemAvailKb) * 1024) + " of " + Fmt.Size(p.MemTotalKb * 1024), p.MemPercent >= 92));
                wp.Children.Add(Tile("temperature-half", "Temperature", p.TempC < 0 ? "?" : Math.Round(p.TempC) + " °C", p.TempC < 0 ? "no sensor readable" : "hottest sensor", p.TempC >= 70));
                wp.Children.Add(Tile("clock", "Uptime", p.UptimeSec < 0 ? "?" : Fmt.Uptime(p.UptimeSec), p.UptimeSec < 0 ? null : "since " + (C.Now() - TimeSpan.FromSeconds(p.UptimeSec)).ToString("d MMM", System.Globalization.CultureInfo.InvariantCulture), false));
                sys.Children.Add(wp);
                sp.Children.Add(Card(sys));
            }
            // drives
            if (r.Reached)
            {
                var dv = new StackPanel(); dv.Children.Add(Ui.Label("Drives"));
                if (r.DriveNote != null) dv.Children.Add(Row(Ic("circle-info", 15, Ui.Res("Muted")), "Drive health isn't readable over SSH", r.DriveNote, null));
                foreach (var d in r.Drives)
                {
                    Border chip = d.Failed ? BadChip("Failing") : d.Warning ? WarnChip("Warning") : GoodChip(d.Health == "OK" ? "OK" : "Healthy");
                    var bits = new List<string> { d.Device.Replace("/dev/", "") };
                    if (d.TempC > 0) bits.Add(d.TempC + " °C");
                    if (d.WearPercent >= 0) bits.Add(d.WearPercent + "% worn");
                    if (d.Warning) bits.Add(string.Join(", ", d.Problems));
                    dv.Children.Add(Row(Ic("hard-drive", 16, d.Warning ? (d.Failed ? Red : Amber) : Ui.Res("Muted")), d.Model ?? d.Device, string.Join("  ·  ", bits), chip));
                }
                sp.Children.Add(Card(dv));
            }
            // 1.3: each drive's temperature over 24 hours / 7 days (Pages13.cs)
            if (r.Reached || C.PcHist.Drives.Count > 0) sp.Children.Add(DriveTempCard());
            // containers
            if (p != null)
            {
                var ct = new StackPanel();
                ct.Children.Add(Ui.Label("Containers" + (p.Containers.Count > 0 ? "  ·  " + p.Containers.Count(c => c.Running) + " of " + p.Containers.Count + " running" : "")));
                if (p.DockerProblem != null) ct.Children.Add(WrapMuted(p.DockerProblem == "sudo" ? "docker needs sudo with a password here. Hallow NAS never types one - allow your account to use docker (README), then turn on \"Docker needs sudo\" only if sudo -n works." : p.DockerProblem == "permission" ? "This SSH account may not use docker. Turn on \"Docker needs sudo\" in Settings > Connection if sudo -n works for docker, or add the account to the docker group (README)." : "Docker didn't answer (" + p.DockerProblem + ")."));
                else if (p.Containers.Count == 0) ct.Children.Add(WrapMuted("No containers."));
                foreach (var c in p.Containers) ct.Children.Add(ContainerRow(c));
                sp.Children.Add(Card(ct));
            }
            return Scroller(sp);
        }
        static Border Tile(string icon, string label, string value, string sub, bool warn)
        {
            var st = new StackPanel();
            var head = new StackPanel { Orientation = Orientation.Horizontal };
            var i = Ic(icon, 12, Ui.Res("Muted")); i.Margin = new Thickness(0, 0, 7, 0); head.Children.Add(i); head.Children.Add(T(label.ToUpperInvariant(), 11, "Muted", FontWeights.SemiBold));
            st.Children.Add(head);
            var v = T(value, 22, "Text", FontWeights.SemiBold); v.Margin = new Thickness(0, 6, 0, 0); if (warn) v.Foreground = Amber; st.Children.Add(v);
            if (sub != null) { var s = Muted(sub); s.Margin = new Thickness(0, 2, 0, 0); st.Children.Add(s); }
            return new Border { Margin = new Thickness(0, 0, 10, 4), Padding = new Thickness(14, 12, 14, 12), CornerRadius = new CornerRadius(8), Background = Ui.Res("PanelHi"), Child = st };
        }
        UIElement ContainerRow(ContainerInfo c)
        {
            var dp = new DockPanel { Margin = new Thickness(0, 5, 0, 5) };
            var dot = new Border { Width = 8, Height = 8, CornerRadius = new CornerRadius(4), Background = c.Bad ? Red : c.Running ? Green : Ui.Res("Muted"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 14, 0) };
            DockPanel.SetDock(dot, Dock.Left); dp.Children.Add(dot);
            var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            if (c.Health == "healthy") right.Children.Add(GoodChip("healthy")); else if (c.Health == "unhealthy") right.Children.Add(BadChip("unhealthy")); else if (c.Health == "starting") right.Children.Add(QuietChip("starting"));
            var state = c.Running ? null : c.Bad ? BadChip(c.State) : QuietChip(c.State);
            if (state != null) { state.Margin = new Thickness(6, 0, 0, 0); right.Children.Add(state); }
            var started = Muted(System.Text.RegularExpressions.Regex.Replace(c.Status ?? "", @"\s*\((healthy|unhealthy|health: starting)\)", "")); started.Width = 150; started.Margin = new Thickness(12, 0, 0, 0); started.TextAlignment = TextAlignment.Right; right.Children.Add(started);
            DockPanel.SetDock(right, Dock.Right); dp.Children.Add(right);
            var left = new StackPanel();
            var name = new StackPanel { Orientation = Orientation.Horizontal };
            name.Children.Add(T(c.Name, 12.5, "Text", c.IsHallow ? FontWeights.SemiBold : FontWeights.Normal));
            if (c.IsHallow) { var h = AccentChip("Hallow"); h.Margin = new Thickness(8, 0, 0, 0); name.Children.Add(h); }
            left.Children.Add(name); left.Children.Add(Muted(c.Image));
            dp.Children.Add(left);
            return dp;
        }

        // ================================================================ Services
        UIElement ServicesPage()
        {
            var sp = PageStack(); var r = C.R;
            sp.Children.Add(Header("Services", "The Hallow services in Docker on your NAS and their phone apps' update folders. Updates and rollbacks run only when you click - a dialog lists every change first.",
                Ui.Ghost(C.Checking ? "Checking..." : "Check now", "Look again, also at the release pages (read only)", () => C.Refresh(true))));
            if (!C.S.SshReady) sp.Children.Add(Notice("circle-info", Accent.Brush, WithButton(Wrap("Updates need SSH. Without it Hallow NAS shows each service's health page only.", "Text"), Ui.Ghost("Open settings", null, () => Go("settings")))));
            bool accentUsed = false;
            foreach (var x in r.Services)
            {
                var d = x.Def; var st = new StackPanel();
                Border chip = !x.Installed ? QuietChip(x.HealthChecked || x.DockerKnown ? "Not on the NAS" : "Unknown") : x.Down ? BadChip("Down") : x.UpdateAvailable ? AccentChip("Update available") : GoodChip("Running");
                var head = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
                DockPanel.SetDock(chip, Dock.Right); head.Children.Add(chip);
                var hi = Ic("server", 16, Accent.Brush); hi.Margin = new Thickness(0, 0, 10, 0); DockPanel.SetDock(hi, Dock.Left); head.Children.Add(hi);
                head.Children.Add(T(d.Name, 15, "Text", FontWeights.SemiBold));
                st.Children.Add(head);
                // facts
                var lines = new List<string>();
                if (x.Container != null) lines.Add("Container " + x.Container.Name + "  ·  " + x.Container.State + (x.Container.Health != null ? ", " + x.Container.Health : "") + "  ·  " + System.Text.RegularExpressions.Regex.Replace(x.Container.Status ?? "", @"\s*\((healthy|unhealthy|health: starting)\)", ""));
                else if (x.DockerKnown) lines.Add("No container called " + d.Container + " on the NAS.");
                if (x.Local != null) lines.Add("Health on the home network (port " + d.Port + "): " + (x.Local.Ok ? "answers" + (x.Local.Version != null ? " with " + x.Local.Version : "") : x.Local.Error));
                if (x.Public != null) lines.Add("Health at its public address: " + (x.Public.Ok ? "answers" : x.Public.Error));
                var ver = "Running " + (x.Running == null ? "?" : Parse.Show(x.Running));
                if (x.Latest != null) ver += x.Latest.Error != null ? "  ·  the release page didn't answer" : "  ·  latest release " + Parse.Show(x.Latest.Service) + " (" + x.Latest.Tag + ")" + (x.UpdateAvailable ? "" : x.Running != null && x.Latest.Service != null && x.Latest.Service <= x.Running ? "  ·  up to date" : "");
                lines.Add(ver);
                var rec = C.RollbackFor(d.Key);
                if (rec != null) lines.Add("Last update " + rec.From + " → " + rec.To + " (" + rec.Result + "); the previous version is kept in " + Allow.Ns + "/backup-" + rec.Stamp);
                foreach (var l in lines) { var t = WrapMuted(l); t.Margin = new Thickness(26, 1, 0, 1); st.Children.Add(t); }
                // actions
                var acts = new WrapPanel { Margin = new Thickness(26, 12, 0, 0) };
                if (x.UpdateAvailable)
                {
                    var b = new Button { Content = "Update to " + Parse.Show(x.Latest.Service), Style = Ui.St(accentUsed ? "Btn" : "Accent"), Padding = new Thickness(14, 7, 14, 7), Margin = new Thickness(0, 0, 8, 6), IsEnabled = !C.Busy && C.S.SshReady };
                    var key = d.Key; b.Click += (s, e) => { var err = C.StartUpdate(key); if (err != null) C.Say(err); };
                    acts.Children.Add(b); accentUsed = true;
                }
                if (rec != null) { var key = d.Key; var b = Ui.Ghost("Roll back to " + rec.From, "Put the previous version back (asks first)", () => { var err = C.StartRollback(key); if (err != null) C.Say(err); }); b.IsEnabled = !C.Busy; b.Margin = new Thickness(0, 0, 8, 6); acts.Children.Add(b); }
                if (x.Container != null && r.Reached) { var key = d.Key; var b = Ui.Ghost(C.LogsShown.ContainsKey(key) ? "Hide log" : "Show log", "docker logs --tail 60 (read only)", () => C.ShowLogs(key)); b.Margin = new Thickness(0, 0, 8, 6); acts.Children.Add(b); }
                if (acts.Children.Count > 0) st.Children.Add(acts);
                string logs; if (C.LogsShown.TryGetValue(d.Key, out logs)) { var tb = new TextBox { Text = logs, Style = Ui.St("Code"), Height = 200, Margin = new Thickness(26, 8, 0, 0), TextWrapping = TextWrapping.NoWrap }; st.Children.Add(tb); }
                sp.Children.Add(Card(st));
            }
            // 1.3: each service's response time over 24 hours / 7 days, gaps where it was down (Pages13.cs)
            if (r.Services.Any(x => x.Installed) || C.PcHist.Services.Count > 0) sp.Children.Add(ServiceResponseCard());
            // phone-app update folders
            var phones = r.Services.Where(x => x.Phone != null).ToList();
            if (phones.Count > 0)
            {
                var ph = new StackPanel(); ph.Children.Add(Ui.Label("Phone-app update folders"));
                foreach (var x in phones)
                {
                    var d = x.Def; var ps = x.Phone;
                    var bits = new List<string>();
                    bits.Add(ps.Local == null || ps.Local.Problem != null ? "Published on this PC: " + (ps.Local == null ? "?" : ps.Local.Problem) : "Published on this PC: " + ps.Local.Version + " (" + Fmt.Size(ps.Local.Size) + ")");
                    bits.Add(ps.NasProblem != null ? "On the NAS: " + ps.NasProblem : ps.NasMissing ? "On the NAS: the folder isn't there yet" : "On the NAS: " + (ps.NasVersion ?? "no latest.json yet"));
                    UIElement act;
                    if (ps.Newer)
                    {
                        var key = d.Key; var b = new Button { Content = "Update the NAS folder", Style = Ui.St(accentUsed ? "Btn" : "Accent"), Padding = new Thickness(14, 7, 14, 7), IsEnabled = !C.Busy };
                        b.Click += (s, e) => { var err = C.StartPhone(key); if (err != null) C.Say(err); }; accentUsed = true; act = b;
                    }
                    else act = ps.NasProblem == null && ps.Local != null && ps.Local.Problem == null ? (UIElement)GoodChip("Up to date") : QuietChip("Not ready");
                    ph.Children.Add(Row(Ic("mobile-screen", 16, Ui.Res("Muted")), d.AppName, string.Join("\n", bits), act));
                    // 1.4: where the service itself reads the phone app from (android-app next to its docker-compose.yml, Places14.cs)
                    var mv = Places14.View(d, x.Mount);
                    if (mv != null)
                    {
                        var mt = WrapMuted(mv.Text); if (mv.Warn) mt.Foreground = Amber; mt.Margin = new Thickness(26, 0, 0, mv.Offer ? 6 : 8); ph.Children.Add(mt);
                        if (mv.Offer)
                        {
                            var key = d.Key; var mb = Ui.Ghost(mv.Button, "Moves the phone app's update folder next to docker-compose.yml (asks first)", () => { var err = C.StartMount(key); if (err != null) C.Say(err); });
                            mb.IsEnabled = !C.Busy && C.S.SshReady; mb.HorizontalAlignment = HorizontalAlignment.Left; mb.Margin = new Thickness(26, 0, 0, 10); ph.Children.Add(mb);
                        }
                    }
                }
                sp.Children.Add(Card(ph));
            }
            return Scroller(sp);
        }

        // ================================================================ a job, step by step
        UIElement ProgressPage()
        {
            var j = C.Job; var dock = new DockPanel();
            var bar = new DockPanel();
            if (!j.Running)
            {
                var toPhone = j.ServiceKey == Agent.Key;
                var back = Ui.Ghost(toPhone ? "Back to Phone access" : "Back to services", null, () => Go(toPhone ? "phone" : "services")); DockPanel.SetDock(back, Dock.Right); bar.Children.Add(back);
                if (j.Failed && j.CanRollBack)
                {
                    var key = j.ServiceKey; var rb = new Button { Content = "Roll back to " + j.Record.From, Style = Ui.St("Accent"), Padding = new Thickness(16, 8, 16, 8), Margin = new Thickness(0, 0, 8, 0) };
                    rb.Click += (s, e) => { var err = C.StartRollback(key); if (err != null) C.Say(err); };
                    DockPanel.SetDock(rb, Dock.Right); bar.Children.Add(rb);
                }
            }
            var info = Muted(j.Running ? "Running - Hallow NAS waits for each step to finish." : j.Cancelled ? "Not started." : j.Failed ? "Stopped at the step marked red." : "Done.");
            bar.Children.Add(info);
            var bb = new Border { Child = bar, Background = Ui.Res("Bg"), Padding = new Thickness(24, 10, 24, 12) };
            DockPanel.SetDock(bb, Dock.Bottom); dock.Children.Add(bb);
            var sp = PageStack();
            sp.Children.Add(Header(j.Title, j.Summary));
            var steps = new StackPanel();
            foreach (var s in j.Steps)
            {
                FrameworkElement icon;
                if (s.State == "done") icon = Ic("circle-check", 16, Green);
                else if (s.State == "failed") icon = Ic("circle-xmark", 16, Red);
                else if (s.State == "running") icon = Ic("spinner", 16, Accent.Brush);
                else icon = new Border { Width = 16, Height = 16, CornerRadius = new CornerRadius(8), BorderBrush = Ui.Res("Line"), BorderThickness = new Thickness(1.5) };
                var row = Row(icon, s.Text, s.Detail, null);
                if (s.State == "waiting") ((TextBlock)((StackPanel)row.Children[row.Children.Count - 1]).Children[0]).Foreground = Ui.Res("Muted");
                steps.Children.Add(row);
            }
            if (j.Steps.Count == 0) steps.Children.Add(Muted("Getting ready..."));
            sp.Children.Add(Card(steps));
            if (!string.IsNullOrEmpty(j.LogTail))
            {
                var lt = new StackPanel(); lt.Children.Add(Ui.Label("Output"));
                lt.Children.Add(new TextBox { Text = j.LogTail, Style = Ui.St("Code"), Height = 220, TextWrapping = TextWrapping.NoWrap });
                sp.Children.Add(Card(lt));
            }
            dock.Children.Add(Scroller(sp));
            return dock;
        }

        // ================================================================ Backups
        UIElement BackupsPage()
        {
            var sp = PageStack();
            sp.Children.Add(Header("Backups", "Hallow backups on the NAS, from the folders you point Hallow NAS at. Only each folder's newest write time and total size are read - never what's inside."));
            var list = new StackPanel();
            for (int i = 0; i < C.S.Backups.Count; i++)
            {
                var b = C.S.Backups[i]; var st = C.R.Backups.FirstOrDefault(x => x.Def == b) ?? new BackupState { Def = b, Set = !string.IsNullOrWhiteSpace(b.Path) };
                string sub; Border chip;
                if (!st.Set) { sub = "No folder chosen yet."; chip = QuietChip("Not set"); }
                else if (st.Problem != null) { sub = b.Path + "\n" + st.Problem; chip = WarnChip("Not found"); }
                else if (!st.Found) { sub = b.Path + "\nNot looked at yet."; chip = QuietChip("Waiting"); }
                else
                {
                    sub = b.Path + "\n" + (st.Newest.HasValue ? "Last written " + Fmt.Ago(st.Newest.Value, C.Now()) + (Fmt.Ago(st.Newest.Value, C.Now()) == "just now" ? "" : " ago") + " (" + Fmt.When(st.Newest.Value) + ")" : "Empty") + "  ·  " + Fmt.Size(st.Bytes) + " in " + Fmt.Count(st.Files, "file") + (st.Partial ? " (more than counted)" : "");
                    chip = st.Stale(C.S.BackupStaleDays, C.Now()) ? WarnChip("Not written for " + C.S.BackupStaleDays + "+ days") : GoodChip("Recent");
                }
                var idx = i;
                var right = new StackPanel { Orientation = Orientation.Horizontal };
                right.Children.Add(chip);
                var pick = Ui.Ghost("Choose folder...", "Pick the folder this backup is written to (on the NAS's share)", () => PickBackup(idx)); pick.Margin = new Thickness(8, 0, 0, 0); right.Children.Add(pick);
                list.Children.Add(Row(Ic("box-archive", 16, Ui.Res("Muted")), b.Name, sub, right));
            }
            sp.Children.Add(Card(list));
            var note = WrapMuted("Each Hallow app writes its own backup (Hallow Keys and Hallow Financials: Off-PC backup; Hallow Photos: Copy to NAS; Hallow Vault: Family backup). A backup that hasn't been written for " + C.S.BackupStaleDays + " days is listed on the Overview.");
            note.Margin = new Thickness(4, 0, 0, 0); sp.Children.Add(note);
            return Scroller(sp);
        }
        void PickBackup(int i)
        {
            if (C.SnapMode) return;
            using (var d = new System.Windows.Forms.FolderBrowserDialog { Description = "The folder " + C.S.Backups[i].Name + " is written to", ShowNewFolderButton = false })
            {
                if (!string.IsNullOrWhiteSpace(C.S.Backups[i].Path)) d.SelectedPath = C.S.Backups[i].Path;
                if (d.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;
                C.S.Backups[i].Path = d.SelectedPath; C.S.Save(); C.Refresh(true);
            }
        }

        // ================================================================ Settings
        UIElement FieldRow(string label, string value, Action<string> set, string hint)
        {
            var g = new Grid { Margin = new Thickness(0, 4, 0, 4) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(170) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var l = T(label, 12.5, "Text", FontWeights.Normal); l.VerticalAlignment = VerticalAlignment.Top; l.Margin = new Thickness(0, 8, 8, 0); g.Children.Add(l);
            var sp = new StackPanel();
            var tb = new TextBox { Text = value ?? "", Style = Ui.St("Field") }; AName(tb, label);
            tb.TextChanged += (s, e) => set(tb.Text);   // kept as you type (Connect right after typing uses it), saved when you leave the box
            tb.LostFocus += (s, e) => { if (tb.Text != (value ?? "")) { value = tb.Text; C.S.Save(); } };
            sp.Children.Add(tb);
            if (hint != null) { var h = Muted(hint); h.FontSize = 11; h.Margin = new Thickness(2, 3, 0, 0); h.TextTrimming = TextTrimming.None; h.TextWrapping = TextWrapping.Wrap; sp.Children.Add(h); }
            Grid.SetColumn(sp, 1); g.Children.Add(sp);
            return g;
        }
        UIElement BrowseRow(string label, string value, Action<string> set, string hint, bool file)
        {
            var g = (Grid)FieldRow(label, value, set, hint);
            var sp = (StackPanel)g.Children[1]; var tb = (TextBox)sp.Children[0]; sp.Children.RemoveAt(0);
            var dp = new DockPanel();
            var b = Ui.Ghost("Browse...", file ? "Pick the private key file (not the .pub)" : "Pick the folder", () =>
            {
                if (C.SnapMode) return;
                string picked = null;
                if (file) { var d = new Microsoft.Win32.OpenFileDialog { Title = "Your SSH private key", CheckFileExists = true }; if (d.ShowDialog(this) == true) picked = d.FileName; }
                else using (var d = new System.Windows.Forms.FolderBrowserDialog { ShowNewFolderButton = false }) if (d.ShowDialog() == System.Windows.Forms.DialogResult.OK) picked = d.SelectedPath;
                if (picked != null) { tb.Text = picked; set(picked); C.S.Save(); Rebuild(); }
            });
            b.Margin = new Thickness(8, 0, 0, 0); DockPanel.SetDock(b, Dock.Right); dp.Children.Add(b); dp.Children.Add(tb);
            sp.Children.Insert(0, dp);
            return g;
        }
        UIElement KeyRow() { return BrowseRow("Key file", C.S.KeyFile, v => C.S.KeyFile = v.Trim(), "Your private key, e.g. %USERPROFILE%\\.ssh\\hallow_nas - never a password", true); }
        UIElement SettingsPage()
        {
            var sp = PageStack(); var S = C.S;
            sp.Children.Add(Header("Settings", null));
            // connection
            var con = new StackPanel(); con.Children.Add(Ui.Label("Connection"));
            con.Children.Add(FieldRow("Name shown here", S.NasName, v => S.NasName = string.IsNullOrWhiteSpace(v) ? "My NAS" : v.Trim(), null));
            con.Children.Add(FieldRow("NAS address", S.Host, v => S.Host = v.Trim(), "Its name or address on your home network"));
            con.Children.Add(FieldRow("SSH account", S.User, v => S.User = v.Trim(), null));
            con.Children.Add(FieldRow("SSH port", S.Port.ToString(), v => { int n; if (int.TryParse(v.Trim(), out n) && n > 0 && n < 65536) S.Port = n; }, null));
            con.Children.Add(KeyRow());
            var sw = new StackPanel { Margin = new Thickness(170, 6, 0, 0) };
            sw.Children.Add(Ui.Switch("Docker needs sudo (sudo -n: only works when sudo needs no password)", S.DockerSudo, on => { S.DockerSudo = on; S.Save(); }));
            sw.Children.Add(Ui.Switch("Read drive health with sudo -n smartctl", S.SmartSudo, on => { S.SmartSudo = on; S.Save(); }));
            con.Children.Add(sw);
            con.Children.Add(FieldRow("Shared folder (optional)", S.SmbPath, v => S.SmbPath = v.Trim(), "e.g. \\\\NAS\\docker - read-only storage numbers when SSH isn't set up, and a phone-app folder can be a path in it"));
            var fp = S.SshReady && SshClient.ValidHost(S.Host.Trim()) && !C.SnapMode ? KnownHosts.Stored(Paths.KnownHosts, S.Host.Trim(), S.Port) : C.SnapMode ? "SHA256:q8xvJ5dSe0B3sW2mDemoDemoDemoFingerprint0123" : null;
            var trust = WrapMuted(fp != null ? "Trusted fingerprint: " + fp : "No fingerprint trusted yet - Connect shows it for you to compare.");
            trust.Margin = new Thickness(170, 10, 0, 0); con.Children.Add(trust);
            var row = new WrapPanel { Margin = new Thickness(170, 10, 0, 0) };
            var go = new Button { Content = "Connect", Style = Ui.St("Accent"), Padding = new Thickness(16, 7, 16, 7), Margin = new Thickness(0, 0, 8, 0) };
            go.Click += (s, e) => { Keyboard.ClearFocus(); C.Connect(); }; row.Children.Add(go);
            if (fp != null) row.Children.Add(Ui.Ghost("Forget the fingerprint", "After UGOS was reinstalled or its SSH keys were reset", C.Forget));
            con.Children.Add(row);
            sp.Children.Add(Card(con));
            // services
            var sv = new StackPanel(); sv.Children.Add(Ui.Label("Services"));
            foreach (var d in S.Services)
            {
                var dd = d;
                var h = T(d.Name, 13, "Text", FontWeights.SemiBold); h.Margin = new Thickness(0, 10, 0, 4); sv.Children.Add(h);
                sv.Children.Add(FieldRow("Folder on the NAS", d.NasDir, v => dd.NasDir = v.Trim().TrimEnd('/'), "Where its docker-compose.yml is, e.g. /volume1/docker/" + d.Container + (Allow.ValidRoot(d.NasDir) ? "" : "  -  must be a full path at least three folders deep")));
                sv.Children.Add(FieldRow("Port on the NAS", d.Port.ToString(), v => { int n; if (int.TryParse(v.Trim(), out n) && n > 0 && n < 65536) dd.Port = n; }, null));
                sv.Children.Add(FieldRow("Public address", d.PublicUrl, v => dd.PublicUrl = v.Trim().TrimEnd('/'), "Optional, e.g. https://" + d.Key + ".example.com (its /healthz is checked too)"));
                if (!string.IsNullOrEmpty(d.AppName))
                {
                    var af = (Grid)FieldRow("Phone-app folder", d.AppFolder, v => dd.AppFolder = v.Trim().TrimEnd('/', '\\'), Places14.MountDir(d) != null ? (Places14.InUse(d) ? d.AppMount + " next to its docker-compose.yml, mounted into the container (set up on Services)" : "Inside its data volume (Find it asks Docker where that is) - or Services > Set up " + d.AppMount + " moves it next to docker-compose.yml") : "e.g. " + d.NasDir + "/android-app");
                    if (!string.IsNullOrEmpty(d.Volume) && !Places14.InUse(d))   // 1.4: no Find it once android-app is in use
                    {
                        var stp = (StackPanel)af.Children[1]; var tb = (TextBox)stp.Children[0]; stp.Children.RemoveAt(0);
                        var dp = new DockPanel(); var fb = Ui.Ghost("Find it", "docker volume inspect " + d.Volume + " (read only)", () => C.FindAppFolder(dd.Key)); fb.IsEnabled = S.SshReady; fb.Margin = new Thickness(8, 0, 0, 0);
                        DockPanel.SetDock(fb, Dock.Right); dp.Children.Add(fb); dp.Children.Add(tb); stp.Children.Insert(0, dp);
                    }
                    sv.Children.Add(af);
                    sv.Children.Add(BrowseRow("Published copy", d.AppStaging, v => dd.AppStaging = v.Trim(), "The folder on this PC with " + d.AppName + "'s latest.json and APK", false));
                }
                var en = Ui.Switch("Show " + d.Name, d.Enabled, on => { dd.Enabled = on; S.Save(); C.Refresh(true); }); en.Margin = new Thickness(170, 2, 0, 4); sv.Children.Add(en);
            }
            sp.Children.Add(Card(sv));
            sp.Children.Add(Card(AgentSettings()));
            // alerts
            var al = new StackPanel(); al.Children.Add(Ui.Label("Alerts"));
            al.Children.Add(WrapMuted("In tray mode: one quiet notification for each new thing - never while a game runs (it waits until the game ends). A muted alert (the Alerts page) isn't notified until its mute ends; the threshold is set on the Storage page."));
            al.Children.Add(Ui.Switch("A drive's health warns", S.AlertDrives, on => { S.AlertDrives = on; S.Save(); }));
            al.Children.Add(Ui.Switch("A volume is over " + S.FullPercent + "% full", S.AlertFull, on => { S.AlertFull = on; S.Save(); }));
            al.Children.Add(Ui.Switch("A Hallow service is down", S.AlertDown, on => { S.AlertDown = on; S.Save(); }));
            al.Children.Add(Ui.Switch("An update is available (a Hallow service, a phone app or - from the agent - a container's image)", S.AlertUpdates, on => { S.AlertUpdates = on; S.Save(); }));
            al.Children.Add(Ui.Switch("A container stops unexpectedly or is unhealthy (from the agent)", S.AlertContainers, on => { S.AlertContainers = on; S.Save(); }));
            var every = new ComboBox { Style = Ui.St("Combo"), Width = 160, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8, 0, 0) };
            foreach (var m in new[] { 5, 15, 30, 60 }) every.Items.Add(new ComboBoxItem { Content = "Check every " + m + " min", Tag = m });
            every.SelectedIndex = Math.Max(0, new[] { 5, 15, 30, 60 }.ToList().IndexOf(S.CheckMinutes));
            every.SelectionChanged += (s, e) => { var it = every.SelectedItem as ComboBoxItem; if (it != null) C.SetCheckMinutes((int)it.Tag); };
            al.Children.Add(every);
            sp.Children.Add(Card(al));
            // tray and look
            var tl = new StackPanel(); tl.Children.Add(Ui.Label("Tray and look"));
            tl.Children.Add(Ui.Switch("Keep running in the tray (checks and notifications; from the next start - or start with --tray)", S.TrayMode, on => { S.TrayMode = on; S.Save(); }));
            tl.Children.Add(Ui.Switch("Use the Hallow accent", S.UseHallowAccent, on => { S.UseHallowAccent = on; S.Save(); C.ApplyLook(true); }));
            var look = new ComboBox { Style = Ui.St("Combo"), Width = 200, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8, 0, 0) };
            foreach (var o in new[] { new[] { "follow", "Look: follow Hallow" }, new[] { "light", "Look: light" }, new[] { "dark", "Look: dark" } }) look.Items.Add(new ComboBoxItem { Content = o[1], Tag = o[0] });
            look.SelectedIndex = S.Look == "light" ? 1 : S.Look == "dark" ? 2 : 0;
            look.SelectionChanged += (s, e) => { var it = look.SelectedItem as ComboBoxItem; if (it != null) { S.Look = (string)it.Tag; S.Save(); C.ApplyLook(true); } };
            tl.Children.Add(look);
            sp.Children.Add(Card(tl));
            // about
            var ab = new StackPanel(); ab.Children.Add(Ui.Label("About"));
            ab.Children.Add(Wrap("Hallow NAS " + Program.Version + " - your NAS's health and the Hallow services on it. It uses Windows' own OpenSSH client (ssh, scp, ssh-keyscan) with your key, checks every command against its allow-list, and never deletes anything on the NAS except an older phone-app APK you confirmed.", "Text"));
            var arow = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
            if (C.HasUpdate) { var ib = Ui.Btn("Install the update", null, () => C.InstallUpdate(this)); ib.Margin = new Thickness(0, 0, 8, 0); arow.Children.Add(ib); }
            else { var cb = Ui.Ghost("Check for updates", null, () => C.CheckForUpdate(true)); cb.Margin = new Thickness(0, 0, 8, 0); arow.Children.Add(cb); }
            arow.Children.Add(Ui.Ghost("Crash reports", "The folder on this PC (nothing is ever sent)", () => C.OpenFolder(Crash.Dir)));
            ab.Children.Add(arow);
            if (!string.IsNullOrEmpty(C.UpdateText)) { var ut = WrapMuted(C.UpdateText); ut.Margin = new Thickness(0, 6, 0, 0); ab.Children.Add(ut); }
            var icons = WrapMuted("Icons: Font Awesome Free by Fonticons, Inc. (CC BY 4.0)."); icons.Margin = new Thickness(0, 8, 0, 0); ab.Children.Add(icons);
            sp.Children.Add(Card(ab));
            return Scroller(sp);
        }
    }
}
