// Hallow NAS 1.6 tests: the Graphite look - every page has an icon in the bar on the left, they all fit in the smallest window, the
// counts are on the icons, and text reads on the neutral greys (4.5:1) in dark and light. Made-up data only; drawn into the test folder.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace HallowNAS.Tests
{
    public static partial class Run
    {
        static IEnumerable<T> Drawn16<T>(DependencyObject d) where T : DependencyObject
        {
            if (d is T) yield return (T)d;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++) foreach (var x in Drawn16<T>(VisualTreeHelper.GetChild(d, i))) yield return x;
        }
        static void Tests16()
        {
            try
            {
                foreach (var light in new[] { false, true })
                {
                    Look.IsLight = light; Program.LoadTheme(Application.Current); var look = light ? "light" : "dark";
                    var c = Demo.Make(DemoCase.DriveWarning); c.Apply(c.Read(true)); c.Job = new Job { Kind = "update", Title = "Updating", Done = true };
                    var w = new MainWindow(c); c.Win = w;
                    foreach (var page in new[] { "dashboard", "progress", "settings" })
                    {
                        w.Go(page); int n = 0, icons = 0; double last = 0, room = 0; string on = null, badge = null; double narrow = 0;
                        Snap.Save(w, Path.Combine(Dir, "look16-" + look + ".png"), w.MinWidth - 16, w.MinHeight - 39, v =>
                        {
                            var rail = Drawn16<Rail>(v).First(); rail.Fit(); rail.UpdateLayout();
                            var pages = rail.Pages.Children.OfType<RailButton>().ToList(); var all = pages.Concat(rail.End.Children.OfType<RailButton>()).ToList();
                            n = all.Count; icons = all.Count(b => b.Icon != null && (string)b.Content != "" && b.ToolTip != null); on = string.Join(",", all.Where(b => b.IsChecked == true).Select(b => (string)b.Tag));
                            last = pages.Last().TranslatePoint(new Point(0, pages.Last().ActualHeight), rail).Y; room = rail.ActualHeight - rail.End.ActualHeight; narrow = all.Min(b => b.ActualHeight); badge = pages[0].Badge;
                        });
                        Ok(n == 10 && icons == 10 && on == page && last > 100 && last <= room && narrow >= 34, "1.6 " + look + ", " + page + ": 10 icons in the bar, all in the smallest window (" + Math.Round(last) + " of " + Math.Round(room) + "), only this page's is on (" + on + ")");
                        Ok(badge == c.AlertsNow.Count.ToString() && c.AlertsNow.Count > 0, "1.6 " + look + ", " + page + ": the Overview's icon shows how many things need a look (" + badge + ")");
                    }
                    w.ClosingForQuit = true; w.Close();
                    Func<string, string> hex = k => Look.H(((SolidColorBrush)Application.Current.FindResource(k)).Color);
                    foreach (var bg in new[] { "Bg", "Panel", "PanelHi" })
                        Ok(Look.Contrast(hex("Text"), hex(bg)) >= 7 && Look.Contrast(hex("Muted"), hex(bg)) >= 4.5, "1.6 " + look + ": text and muted text read on " + bg + " (" + Math.Round(Look.Contrast(hex("Muted"), hex(bg)), 1) + ":1)");
                }
            }
            catch (Exception e) { fail++; Console.WriteLine("FAIL 1.6 exception: " + e); }
            Look.IsLight = false; Program.LoadTheme(Application.Current);
        }
    }
}
