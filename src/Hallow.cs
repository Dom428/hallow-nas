// Hallow NAS - family-wide look and safety: the Hallow accent (theme.json from Hallow Toolkit), the light palette, crash reports
// that stay on this PC (paths and registry keys scrubbed), and a few shared UI helpers.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace HallowNAS
{
    // ---- the accent: NAS's own periwinkle, or the Hallow accent when "Use the Hallow accent" is on and theme.json is valid
    public static class Accent
    {
        public const string Own = "#8C9EFF", OwnLight = "#BAC5FF";
        const string TokFill = "#8FD3C8", TokLight = "#BCE5DE";   // the accent tokens in Theme.xaml (shared with Uninstall)
        public static string Hex = Own;
        public static string FilePath
        {
            get
            {
                var t = Environment.GetEnvironmentVariable("HALLOW_NAS_TEST_THEME");
                if (!string.IsNullOrEmpty(t)) return t;
                if (Paths.TestMode) return Path.Combine(Paths.TestDir, "theme.json");
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Hallow", "theme.json");
            }
        }
        public static string Read()
        {
            try
            {
                if (!File.Exists(FilePath)) return null;
                string text; using (var f = new FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) using (var r = new StreamReader(f)) text = r.ReadToEnd();
                var m = Regex.Match(text, "\"accent\"\\s*:\\s*\"(#[0-9A-Fa-f]{6})\"");
                return m.Success ? m.Groups[1].Value.ToUpperInvariant() : null;
            }
            catch { return null; }
        }
        public static string Pick(bool useHallow) { return useHallow ? (Read() ?? Own) : Own; }
        public static Color Color { get { return (Color)ColorConverter.ConvertFromString(Hex); } }
        public static string LightHex
        {
            get
            {
                if (Hex == Own) return OwnLight;
                var c = Color; Func<byte, byte> up = v => (byte)(v + (255 - v) / 3);
                return "#" + up(c.R).ToString("X2") + up(c.G).ToString("X2") + up(c.B).ToString("X2");
            }
        }
        public static string TextHex { get { return Look.IsLight ? Look.TextAccent(Hex) : Hex; } }
        public static SolidColorBrush Brush { get { var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(TextHex)); b.Freeze(); return b; } }
        public static string FillHex { get { return Look.IsLight ? Look.AccentFill(Hex) : Hex; } }
        public static string FillTextHex { get { return Look.IsLight ? Look.FillText(FillHex) : "#0A1C2B"; } }
        public static SolidColorBrush FillBrush { get { var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(FillHex)); b.Freeze(); return b; } }
        public static SolidColorBrush FillTextBrush { get { var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(FillTextHex)); b.Freeze(); return b; } }
        // Theme.xaml with the accent swapped in (tokens: #8FD3C8 fill, #BCE5DE light fill, #F590B9 thin line / caret, #0B2622 text on a
        // fill, #FFFFFE hover overlay, #ECEEF0 / #0F1115 / #FFFFFD slider knob) and in light mode the light palette
        public static string Themed(string xaml)
        {
            var light = Look.IsLight;
            if (light)
                xaml = xaml.Replace(TokFill, FillHex).Replace(TokLight, FillHex).Replace("#0B2622", FillTextHex)
                    .Replace("#ECEEF0", Look.LPanel).Replace("#0F1115", "#F590B9").Replace("#FFFFFD", Look.LPanel2)
                    .Replace("<!--light:fader-->", "<Setter Property=\"Foreground\" Value=\"#F590B9\"/>")
                    .Replace("Value=\"0.07\"/><!--light:hover-->", "Value=\"0.10\"/>");
            else
                xaml = xaml.Replace(TokFill, Hex).Replace(TokLight, LightHex).Replace("#0B2622", "#0A1C2B").Replace("#ECEEF0", "#ECEEF1").Replace("#0F1115", "#0F1114").Replace("#FFFFFD", "#FFFFFF");
            xaml = xaml.Replace("#F590B9", TextHex).Replace("#FFFFFE", light ? "#000000" : "#FFFFFF");
            return light ? Look.Swap(xaml, Pal.Map) : xaml;
        }
    }

    // ---- light mode: every dark colour Hallow NAS uses, and its light twin (family spec)
    public static class Pal
    {
        public static readonly Dictionary<string, string> Map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "#22262D", "#E0E3E8" }, { "#0F1114", Look.LBg }, { "#131518", Look.LPanel }, { "#121417", Look.LPanel }, { "#16191D", Look.LPanel }, { "#1A1D22", Look.LPanel },
            { "#1E2227", Look.LPanel2 }, { "#1F2329", Look.LPanel2 }, { "#292E35", Look.LBorder }, { "#454C56", "#B4BAC4" }, { "#555B66", "#7D838E" },
            { "#4A505A", "#7D838E" }, { "#D3D6DB", "#FFFFFF" }, { "#6ED28C", Look.LGreen }, { "#ECEEF1", Look.LText }, { "#8F959F", Look.LMuted },
            { "#A98BE0", Look.LLilac }, { "#C8414B", "#F6D5D8" }, { "#E05A64", Look.LRed }, { "#E0424C", Look.LRed }, { "#E0A030", Look.LAmber }, { "#FFB060", Look.LAmberText },
        };
        public static SolidColorBrush B(string hex) { return new SolidColorBrush((Color)ColorConverter.ConvertFromString(Look.Pick(hex, Map))); }
        public static Color C(string hex) { return (Color)ColorConverter.ConvertFromString(Look.Pick(hex, Map)); }
        public static SolidColorBrush Tint(byte alpha, string hex) { var c = C(hex); return new SolidColorBrush(Color.FromArgb(alpha, c.R, c.G, c.B)); }
    }

    // ---- crash reports: <data folder>\crashes\<time>.txt, newest 20 kept. Never settings, file names or folders - only what broke.
    public static class Crash
    {
        public static string Dir { get { return Path.Combine(Paths.Dir, "crashes"); } }
        static int written;
        public static void Write(Exception e, string where)
        {
            if (e == null || System.Threading.Interlocked.Exchange(ref written, 1) == 1) return;
            try
            {
                Directory.CreateDirectory(Dir);
                var now = DateTime.Now; var sb = new StringBuilder();
                sb.AppendLine("Hallow NAS " + Program.Version + " closed unexpectedly");
                sb.AppendLine("Time:    " + now.ToString("yyyy-MM-dd HH:mm:ss"));
                sb.AppendLine("Windows: " + WindowsVersion());
                sb.AppendLine("Where:   " + where);
                sb.AppendLine();
                for (var x = e; x != null; x = x.InnerException)
                {
                    if (x != e) sb.AppendLine().AppendLine("--- caused by ---");
                    sb.AppendLine(x.GetType().FullName + ": " + NoPaths(x.Message));   // Windows' messages often quote the file - not kept
                    sb.AppendLine(x.StackTrace ?? "(no stack)");
                }
                sb.AppendLine().AppendLine("This file stays on your PC - Hallow NAS never sends it anywhere.");
                File.WriteAllText(Path.Combine(Dir, now.ToString("yyyy-MM-dd HH-mm-ss") + ".txt"), sb.ToString());
                foreach (var old in Files().Skip(20)) try { File.Delete(old.FullName); } catch { }
            }
            catch { }
        }
        // file paths, UNC paths and registry keys out (Windows' messages often quote them, and app names live in those)
        public static string NoPaths(string s)
        {
            var t = Regex.Replace(s ?? "", @"(?:[A-Za-z]:\\|\\\\|\\\?\?\\)[^'""\r\n]*", "<path>");
            return Regex.Replace(t, @"\b(?:HKLM|HKCU|HKCR|HKU|HKEY_[A-Z_]+)\\[^'""\r\n]*", "<key>", RegexOptions.IgnoreCase);
        }
        static string WindowsVersion()
        {
            try
            {
                using (var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
                {
                    var build = k.GetValue("CurrentBuild") as string; int b; int.TryParse(build, out b);
                    return (b >= 22000 ? "Windows 11" : "Windows 10") + " " + (k.GetValue("DisplayVersion") as string ?? "") + " (build " + build + ")";
                }
            }
            catch { return Environment.OSVersion.VersionString; }
        }
        public static List<FileInfo> Files()
        {
            try { if (Directory.Exists(Dir)) return new DirectoryInfo(Dir).GetFiles("*.txt").OrderByDescending(f => f.Name, StringComparer.Ordinal).ToList(); } catch { }
            return new List<FileInfo>();
        }
        public static DateTime? Last()
        {
            var f = Files().FirstOrDefault(); if (f == null) return null;
            DateTime t; return DateTime.TryParseExact(Path.GetFileNameWithoutExtension(f.Name), "yyyy-MM-dd HH-mm-ss", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out t) ? t : f.LastWriteTime;
        }
    }

    public static class Fmt
    {
        static readonly System.Globalization.CultureInfo Inv = System.Globalization.CultureInfo.InvariantCulture;
        public static string Size(long b)
        {
            if (b < 0) return "?";
            if (b < 1024 * 1024) return Math.Max(1, b / 1024) + " KB";
            if (b < 1024L * 1024 * 1024) return (b / 1024.0 / 1024).ToString(b < 10L * 1024 * 1024 ? "0.0" : "0", Inv) + " MB";
            if (b < 1024L * 1024 * 1024 * 1024) return (b / 1024.0 / 1024 / 1024).ToString(b < 100L * 1024 * 1024 * 1024 ? "0.0" : "0", Inv) + " GB";
            return (b / 1024.0 / 1024 / 1024 / 1024).ToString("0.0", Inv) + " TB";
        }
        public static string Count(int n, string one) { return n + " " + (n == 1 ? one : one + "s"); }
        public static string Time(DateTime t) { return t.ToString("HH:mm", Inv); }
        public static string When(DateTime t) { return t.ToString("d MMM yyyy, HH:mm", Inv); }
        public static string Ago(DateTime t, DateTime now)
        {
            var d = now - t;
            if (d.TotalMinutes < 2) return "just now";
            if (d.TotalHours < 1) return (int)d.TotalMinutes + " minutes";
            if (d.TotalHours < 48) return Count((int)d.TotalHours, "hour");
            return Count((int)d.TotalDays, "day");
        }
        public static string Uptime(double sec)
        {
            if (sec < 0) return "?";
            var t = TimeSpan.FromSeconds(sec);
            if (t.TotalDays >= 1) return Count((int)t.TotalDays, "day") + (t.Hours > 0 ? " " + t.Hours + " h" : "");
            if (t.TotalHours >= 1) return (int)t.TotalHours + " h " + t.Minutes + " min";
            return Math.Max(1, t.Minutes) + " min";
        }
    }

    public static class Ui
    {
        public static Brush Res(string key) { return (Brush)Application.Current.FindResource(key); }
        public static Style St(string key) { return (Style)Application.Current.FindResource(key); }
        public static TextBlock Heading(string text) { return new TextBlock { Text = text, FontSize = 15, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 6), Foreground = Res("Text") }; }
        public static TextBlock Small(string text) { return new TextBlock { Text = text, FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Foreground = Res("Muted"), Margin = new Thickness(0, 2, 0, 0) }; }
        // v1.1: section labels are small, uppercase and muted (the accent is kept for the one main action)
        public static TextBlock Label(string text) { return new TextBlock { Text = (text ?? "").ToUpperInvariant(), FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = Res("Muted"), Margin = new Thickness(0, 0, 0, 8) }; }
        public static Button Btn(string label, string tip, Action click) { var b = new Button { Content = label, Style = St("Btn"), ToolTip = tip }; if (click != null) b.Click += (s, e) => click(); return b; }
        public static Button Ghost(string label, string tip, Action click) { var b = new Button { Content = label, Style = St("Ghost"), ToolTip = tip }; if (click != null) b.Click += (s, e) => click(); return b; }
        public static Button IconBtn(string label, string tip, Action click) { var b = Ghost(label, tip ?? label, click); b.Tag = "icon"; b.Padding = new Thickness(9, 7, 9, 7); return b; }
        public static Border Card(UIElement child) { return new Border { Background = Res("Panel"), CornerRadius = new CornerRadius(16), Padding = new Thickness(20, 16, 20, 18), Margin = new Thickness(0, 0, 0, 12), Child = child }; }
        public static CheckBox Switch(string text, bool on, Action<bool> changed)
        {
            var c = new SwitchBox { Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap }, IsChecked = on, Style = St("Switch"), Margin = new Thickness(0, 4, 0, 4) };
            c.Click += (s, e) => { if (changed != null) changed(c.IsChecked == true); };
            return c;
        }
        // the window title bar follows light / dark
        public static void Prepare(Window w)
        {
            w.Background = Res("Bg"); w.Foreground = Res("Text"); w.FontFamily = new FontFamily("Segoe UI"); w.FontSize = 12.5;
            try { w.Icon = Program.AppIcon(); } catch { }
            Look.Track(w);
        }
    }
}
