// Hallow NAS - tray mode (off by default; --tray or Settings > Tray): an icon with Open / Check now / Quit, a check every few minutes
// (read only), and one quiet balloon for each new thing that needs a look - never while a game runs (it waits until the game ends).
using System;
using System.Reflection;
using WF = System.Windows.Forms;

namespace HallowNAS
{
    public class Tray : IDisposable
    {
        readonly Controller c; WF.NotifyIcon icon;
        public Tray(Controller controller)
        {
            c = controller;
            icon = new WF.NotifyIcon { Text = "Hallow NAS", Visible = !Snap.On && !Paths.TestMode };
            try { using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("HallowNAS.hallow.ico")) icon.Icon = new System.Drawing.Icon(s, 16, 16); } catch { }
            var m = new WF.ContextMenuStrip();
            m.Items.Add("Open Hallow NAS", null, (s, e) => c.Open("dashboard"));
            m.Items.Add("Check now", null, (s, e) => c.Refresh(true));
            m.Items.Add(new WF.ToolStripSeparator());
            m.Items.Add("Quit", null, (s, e) => { if (c.Busy) { Notify("An update is running on the NAS - quit when it's done."); return; } c.Quit(); });
            icon.ContextMenuStrip = m;
            icon.MouseClick += (s, e) => { if (e.Button == WF.MouseButtons.Left) c.Open("dashboard"); };
            icon.BalloonTipClicked += (s, e) => c.Open("dashboard");
        }
        public string LastNotice;
        public void Notify(string text)
        {
            LastNotice = text;
            try { if (icon != null && icon.Visible) icon.ShowBalloonTip(5000, "Hallow NAS", text, WF.ToolTipIcon.None); } catch { }
        }
        public void SetTip(string t) { try { if (icon != null) icon.Text = t.Length > 63 ? t.Substring(0, 63) : t; } catch { } }
        public void Dispose() { try { if (icon != null) { icon.Visible = false; icon.Dispose(); icon = null; } } catch { } }
    }
}
