// Hallow NAS 1.1 - two pages for the Hallow NAS agent (Agent.cs), and its part of Settings:
//   Docker        every container on the NAS (from the agent; from SSH's docker ps, read only, until the agent runs): its state,
//                 health and image, Logs, and a ⋯ menu with start / stop / restart / check for an update / update the image / roll
//                 back - each asked first in the app's own dialog, refused by the agent for itself and the protected list (edited here)
//   Phone access  install / update the agent (the SSH job with its dialog), a pairing code for Hallow NAS for Android, the paired
//                 phones (Remove asks first), and how to reach it from anywhere through the Cloudflare Tunnel
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace HallowNAS
{
    public partial class MainWindow
    {
        DateTime NowUtc { get { return C.SnapMode ? DateTime.SpecifyKind(C.Now(), DateTimeKind.Utc) : DateTime.UtcNow; } }
        DateTime Shown(DateTime utc) { return C.SnapMode ? utc : utc.ToLocalTime(); }
        static DateTime? Iso(string s)
        {
            DateTime t; return DateTime.TryParse(s ?? "", CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out t) ? t : (DateTime?)null;
        }

        // ================================================================ Docker
        UIElement DockerPage()
        {
            var sp = PageStack(); var a = C.R.Agent; bool ready = C.AgentReady;
            var check = Ui.Ghost(C.ImagesChecking ? "Checking images..." : "Check images", "Ask the registries whether newer images exist (read only - nothing is pulled)", C.CheckImages);
            check.IsEnabled = ready && !C.ImagesChecking;
            sp.Children.Add(Header("Docker", "Every container on the NAS. Start, stop, restart, logs and image updates go through the Hallow NAS agent and ask first; protected containers are never touched.", check));
            if (!ready)
            {
                string msg;
                if (!C.S.AgentEnabled) msg = "Phone access is off in Settings, so Hallow NAS shows the containers from SSH only (read only).";
                else if (a == null || !a.Reachable) msg = "Starting, stopping and updating containers goes through the Hallow NAS agent, which isn't running on the NAS yet. Phone access installs it.";
                else msg = a.KeyProblem ?? a.Error ?? "The agent didn't answer.";
                sp.Children.Add(Notice("circle-info", Accent.Brush, WithButton(Wrap(msg, "Text"), Ui.Ghost("Open Phone access", null, () => Go("phone")))));
            }
            else if (!C.R.Agent.Status.Actions)
                sp.Children.Add(Notice("lock", Ui.Res("Muted"), Wrap("The agent is read-only, so start, stop, restart and image updates are refused - logs and update checks work. To allow them: ALLOW_ACTIONS=true in the agent's .env and \":ro\" removed from its docker.sock line, then docker compose up -d in its folder (README: Container actions).", "Text")));
            var card = new StackPanel();
            if (ready)
            {
                var list = C.AgentContainers();
                card.Children.Add(Ui.Label("Containers" + (list.Count > 0 ? "  ·  " + list.Count(x => x.Running) + " of " + list.Count + " running" : "")));
                if (!string.IsNullOrEmpty(C.R.Agent.Status.DockerError)) card.Children.Add(WrapMuted("Docker didn't answer the agent: " + C.R.Agent.Status.DockerError));
                else if (list.Count == 0) card.Children.Add(WrapMuted("No containers."));
                foreach (var c in list) card.Children.Add(DockerRow(c));
            }
            else if (C.R.Probe != null && C.R.Probe.Containers.Count > 0)
            {
                card.Children.Add(Ui.Label("Containers (read only, from SSH)  ·  " + C.R.Probe.Containers.Count(x => x.Running) + " of " + C.R.Probe.Containers.Count + " running"));
                foreach (var c in C.R.Probe.Containers) card.Children.Add(ContainerRow(c));
            }
            else card.Children.Add(WrapMuted(C.Checking ? "Looking at the NAS..." : "No containers to show yet."));
            sp.Children.Add(Card(card));
            if (ready) sp.Children.Add(Card(ProtectedCard()));
            return Scroller(sp);
        }
        static bool Unexpected(AgentContainer c) { return c.Health == "unhealthy" || c.State == "restarting" || c.State == "dead" || c.State == "exited" && (c.Hallow || c.ExitCode.HasValue && c.ExitCode != 0 && c.ExitCode != 143); }
        UIElement DockerRow(AgentContainer c)
        {
            var box = new StackPanel();
            var dp = new DockPanel { Margin = new Thickness(0, 5, 0, 5) };
            var dot = new Border { Width = 8, Height = 8, CornerRadius = new CornerRadius(4), Background = Unexpected(c) ? Red : c.Running ? Green : Ui.Res("Muted"), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(2, 6, 14, 0) };
            DockPanel.SetDock(dot, Dock.Left); dp.Children.Add(dot);
            var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
            if (C.ContainersBusy.Contains(c.Name))
            {
                var bi = Ic("spinner", 12, Accent.Brush); bi.Margin = new Thickness(0, 0, 6, 0); right.Children.Add(bi); right.Children.Add(Muted("Working..."));
            }
            else
            {
                var name = c.Name;
                var lg = Ui.Ghost(C.LogsShown.ContainsKey("c:" + name) ? "Hide logs" : "Logs", "The last 200 lines (secrets masked by the agent)", () => C.ContainerLogs(name)); right.Children.Add(lg);
                var more = Ui.IconBtn("More", "Start, stop, restart, image update ...", null); AName(more, "More for " + name); more.Margin = new Thickness(4, 0, 0, 0);
                var menu = ActionsMenu(c); more.Click += (s, e) => { menu.PlacementTarget = more; menu.Placement = PlacementMode.Bottom; menu.IsOpen = true; };
                right.Children.Add(more);
            }
            DockPanel.SetDock(right, Dock.Right); dp.Children.Add(right);
            var left = new StackPanel();
            var head = new WrapPanel { Orientation = Orientation.Horizontal };
            var nm = T(c.Name, 12.5, "Text", c.Hallow ? FontWeights.SemiBold : FontWeights.Normal); nm.Margin = new Thickness(0, 0, 8, 2); head.Children.Add(nm);
            Action<Border> chip = b => { b.Margin = new Thickness(0, 0, 6, 2); head.Children.Add(b); };
            if (c.Hallow) chip(AccentChip("Hallow"));
            if (c.Health == "unhealthy") chip(BadChip("unhealthy"));
            if (!c.Running) chip(Unexpected(c) ? BadChip(c.State) : QuietChip(c.State));
            if (c.UpdateAvailable == true) chip(AccentChip("Update available"));
            if (c.Protected) chip(QuietChip(c.Self ? "the agent itself" : "Protected"));
            left.Children.Add(head);
            var sub = Muted(c.Image + "  ·  " + System.Text.RegularExpressions.Regex.Replace(c.Status ?? c.State ?? "", @"\s*\((healthy|unhealthy|health: starting)\)", "")); left.Children.Add(sub);
            dp.Children.Add(left);
            box.Children.Add(dp);
            string logs; if (C.LogsShown.TryGetValue("c:" + c.Name, out logs)) box.Children.Add(new TextBox { Text = logs, Style = Ui.St("Code"), Height = 200, Margin = new Thickness(24, 4, 0, 8), TextWrapping = TextWrapping.NoWrap });
            return box;
        }
        // the ⋯ menu: what can be done to this container now (greyed out with the reason when it can't)
        ContextMenu ActionsMenu(AgentContainer c)
        {
            var m = new ContextMenu(); var name = c.Name;
            bool actions = C.R.Agent != null && C.R.Agent.Status != null && C.R.Agent.Status.Actions, can = actions && !c.Protected;
            Func<string, string, string, bool, MenuItem> item = (text, icon, action, on) =>
            {
                var mi = new MenuItem { Header = text, Icon = Icons.Make(icon, 12, Ui.Res("Text")), IsEnabled = on };
                if (action != null) mi.Click += (s, e) => C.ContainerAction(name, action);
                return mi;
            };
            if (c.Running) { m.Items.Add(item("Restart", "arrows-rotate", "restart", can)); m.Items.Add(item("Stop", "circle-stop", "stop", can)); }
            else m.Items.Add(item("Start", "play", "start", can));
            m.Items.Add(new Separator());
            m.Items.Add(item("Check for a newer image", "cloud", "check-update", true));
            if (!c.Hallow) m.Items.Add(item("Update the image", "download", "update", can && c.UpdateAvailable == true));
            if (c.CanRollback) m.Items.Add(item("Roll back the image", "rotate-left", "rollback", can));
            if (c.Protected) m.Items.Add(item(c.Self ? "The agent never changes itself" : "Protected - never changed from here", "lock", null, false));
            else if (!actions) m.Items.Add(item("The agent is read-only (README: Container actions)", "lock", null, false));
            else if (c.Hallow) m.Items.Add(item("Hallow services update on Services", "server", null, false));
            return m;
        }
        UIElement ProtectedCard()
        {
            var st = new StackPanel(); st.Children.Add(Ui.Label("Protected"));
            st.Children.Add(WrapMuted("Never started, stopped, restarted or updated - from this PC or a phone. Protect what the tunnel or the NAS itself needs."));
            var pr = C.R.Agent.Protected;
            var fixedNames = pr != null && pr.Fixed != null ? pr.Fixed.ToList() : new List<string> { Agent.Container };
            var always = Wrap("Always: " + string.Join(", ", fixedNames.Select(n => n == Agent.Container ? n + " (the agent itself)" : n)) + (fixedNames.Count > 1 ? "  (besides the agent itself, from PROTECTED in its .env)" : ""), "Text");
            always.Margin = new Thickness(0, 8, 0, 8); st.Children.Add(always);
            var dp = new DockPanel();
            var tb = new TextBox { Text = pr != null && pr.User != null ? string.Join(", ", pr.User) : "", Style = Ui.St("Field") }; AName(tb, "Also protected");
            var save = Ui.Ghost("Save", "Send the list to the agent", () => C.SaveProtected(tb.Text)); save.Margin = new Thickness(8, 0, 0, 0);
            DockPanel.SetDock(save, Dock.Right); dp.Children.Add(save); dp.Children.Add(tb);
            st.Children.Add(dp);
            var h = Muted("Also protected: container names, separated by commas"); h.FontSize = 11; h.Margin = new Thickness(2, 4, 0, 0); st.Children.Add(h);
            return st;
        }

        // ================================================================ Phone access
        UIElement PhonePage()
        {
            var sp = PageStack(); var a = C.R.Agent; var S = C.S;
            sp.Children.Add(Header("Phone access", "Hallow NAS for Android shows your NAS's health, its containers and alerts through the Hallow NAS agent - a small container on the NAS that this app installs and updates. Every request is signed; there are no passwords."));
            if (!S.AgentEnabled)
            {
                sp.Children.Add(Notice("circle-info", Accent.Brush, WithButton(Wrap("Phone access is off. Turn on \"Use the Hallow NAS agent\" in Settings > Phone access.", "Text"), Ui.Ghost("Open settings", null, () => Go("settings")))));
                return Scroller(sp);
            }
            bool reachable = a != null && a.Reachable, behind = reachable && a.Behind, needInstall = !reachable;
            var d = S.AgentService(); var rec = C.RollbackFor(Agent.Key);
            // the agent
            var st = new StackPanel();
            Border chip = !reachable ? QuietChip(a == null ? "Not checked yet" : "Not running") : behind ? AccentChip("Update available") : !a.KeyOk ? WarnChip("Admin key") : GoodChip("Running " + a.Version);
            var head = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            DockPanel.SetDock(chip, Dock.Right); head.Children.Add(chip);
            var hi = Ic("server", 16, Accent.Brush); hi.Margin = new Thickness(0, 0, 10, 0); DockPanel.SetDock(hi, Dock.Left); head.Children.Add(hi);
            head.Children.Add(T("Hallow NAS agent", 15, "Text", FontWeights.SemiBold));
            st.Children.Add(head);
            var lines = new List<string>();
            lines.Add("Folder on the NAS: " + (Allow.ValidRoot(d.NasDir) ? d.NasDir : "not set (Settings > Phone access)") + "  ·  port " + d.Port);
            lines.Add("Health on the home network: " + (reachable ? "answers with " + (a.Version ?? "?") + (behind ? "  ·  this Hallow NAS brings " + Agent.Version : "") : a == null ? "not checked yet" : (a.Error ?? "no answer") + " - not installed yet, or stopped"));
            if (reachable) lines.Add("Admin key: " + (a.KeyOk ? "this PC's key works (it never leaves this PC)" : a.KeyProblem));
            if (reachable && a.Status != null) lines.Add("Container actions: " + (a.Status.Actions ? "on (ALLOW_ACTIONS=true in its .env)" : "off - read-only, the safe default (README: Container actions)"));
            if (rec != null) lines.Add("Last " + (rec.From == "?" ? "install" : "update " + rec.From + " → " + rec.To) + " (" + rec.Result + ")" + (rec.CanRollBack ? "; the previous version is kept in " + Allow.Ns + "/backup-" + rec.Stamp : ""));
            foreach (var l in lines) { var t = WrapMuted(l); t.Margin = new Thickness(26, 1, 0, 1); st.Children.Add(t); }
            var acts = new WrapPanel { Margin = new Thickness(26, 12, 0, 0) };
            if (needInstall || behind)
            {
                var b = new Button { Content = needInstall ? "Install the agent" : "Update the agent to " + Agent.Version, Style = Ui.St("Accent"), Padding = new Thickness(14, 7, 14, 7), Margin = new Thickness(0, 0, 8, 6), IsEnabled = !C.Busy && S.SshReady };
                b.Click += (s, e) => { var err = C.StartAgent(false); if (err != null) C.Say(err); }; acts.Children.Add(b);
            }
            if (rec != null && rec.CanRollBack) { var b = Ui.Ghost("Roll back to " + rec.From, "Put the previous agent back (asks first)", () => { var err = C.StartRollback(Agent.Key); if (err != null) C.Say(err); }); b.IsEnabled = !C.Busy; b.Margin = new Thickness(0, 0, 8, 6); acts.Children.Add(b); }
            if (reachable && S.SshReady) { var b = Ui.Ghost(C.LogsShown.ContainsKey(Agent.Key) ? "Hide log" : "Show log", "docker logs --tail 60 " + Agent.Container + " (read only)", () => C.ShowLogs(Agent.Key)); b.Margin = new Thickness(0, 0, 8, 6); acts.Children.Add(b); }
            if (reachable && !a.KeyOk && S.SshReady) { var b = Ui.Ghost("Make a new admin key", "Writes a new config/admin-token on the NAS over SSH and keeps it on this PC (asks first)", () => { var err = C.StartAgent(true); if (err != null) C.Say(err); }); b.IsEnabled = !C.Busy; b.Margin = new Thickness(0, 0, 8, 6); acts.Children.Add(b); }
            if (acts.Children.Count > 0) st.Children.Add(acts);
            if (!S.SshReady) { var n = WrapMuted("Installing and updating the agent needs SSH (Settings > Connection)."); n.Margin = new Thickness(26, 8, 0, 0); st.Children.Add(n); }
            string logs; if (C.LogsShown.TryGetValue(Agent.Key, out logs)) st.Children.Add(new TextBox { Text = logs, Style = Ui.St("Code"), Height = 180, Margin = new Thickness(26, 8, 0, 0), TextWrapping = TextWrapping.NoWrap });
            sp.Children.Add(Card(st));
            // pairing
            var pc = new StackPanel(); pc.Children.Add(Ui.Label("Pair a phone"));
            var pv = C.Pairing;
            if (pv != null && pv.Code != null && pv.Expires > NowUtc)
            {
                var code = new TextBlock { Text = Agent.Spaced(pv.Code), FontSize = 34, FontWeight = FontWeights.SemiBold, Foreground = Ui.Res("Text"), Margin = new Thickness(0, 2, 0, 2) };
                System.Windows.Automation.AutomationProperties.SetName(code, "Pairing code");
                pc.Children.Add(WithButton(code, Ui.Ghost(C.PairingBusy ? "Getting a code..." : "New code", "A fresh code (the old one stops working)", C.GetPairCode)));
                pc.Children.Add(WrapMuted("Type it in Hallow NAS for Android within 10 minutes (until " + Shown(pv.Expires).ToString("HH:mm", CultureInfo.InvariantCulture) + "). It works once." + (pv.FromLog ? " (Read from the agent's log.)" : "")));
            }
            else
            {
                pc.Children.Add(Wrap("In Hallow NAS for Android, add your NAS with the agent's address (below) and a pairing code from here. A code works once, for 10 minutes; the phone then signs every request with its own key.", "Text"));
                if (pv != null && pv.Error != null) { var e = WrapMuted(pv.Error); e.Margin = new Thickness(0, 6, 0, 0); pc.Children.Add(e); }
                var gb = new Button { Content = C.PairingBusy ? "Getting a code..." : "Get a pairing code", Style = Ui.St(needInstall || behind ? "Btn" : "Accent"), Padding = new Thickness(14, 7, 14, 7), Margin = new Thickness(0, 12, 0, 0), HorizontalAlignment = HorizontalAlignment.Left,
                    IsEnabled = !C.PairingBusy && (reachable || S.SshReady) };
                gb.Click += (s, e) => C.GetPairCode(); pc.Children.Add(gb);
            }
            var pub = (S.AgentPublicUrl ?? "").Trim();
            var addr = WrapMuted("The address for the phone: " + (pub.Length > 0 ? pub + " from anywhere" : "https://nas.<your domain> from anywhere, once it's in your Cloudflare Tunnel (below)") + "  ·  at home: " + (Agent.Url(S) ?? "http://<NAS address>:" + S.AgentPort));
            addr.Margin = new Thickness(0, 12, 0, 0); pc.Children.Add(addr);
            sp.Children.Add(Card(pc));
            // paired phones
            var ph = new StackPanel();
            var devs = a != null ? a.Devices : new List<AgentDevice>();
            ph.Children.Add(Ui.Label("Paired phones" + (a != null && a.KeyOk ? "  ·  " + devs.Count : "")));
            if (a == null || !a.KeyOk) ph.Children.Add(WrapMuted("Shown once the agent runs and this PC's admin key works."));
            else if (devs.Count == 0) ph.Children.Add(WrapMuted("No phones yet - pair one above."));
            foreach (var dv in devs)
            {
                var paired = Iso(dv.PairedAt); var seen = Iso(dv.LastSeen);
                var sub = (paired.HasValue ? "Paired " + Shown(paired.Value).ToString("d MMM yyyy", CultureInfo.InvariantCulture) : "Paired") + "  ·  " + (seen.HasValue ? "last seen " + Fmt.Ago(seen.Value, NowUtc) + (Fmt.Ago(seen.Value, NowUtc) == "just now" ? "" : " ago") : "not seen yet");
                var id = dv.Id; var nm = dv.Name;
                ph.Children.Add(Row(Ic("mobile-screen", 16, Ui.Res("Muted")), dv.Name, sub, Ui.Ghost("Remove", "This phone can't reach the agent any more (asks first)", () => C.RemovePhone(id, nm))));
            }
            sp.Children.Add(Card(ph));
            // the tunnel
            var tn = new StackPanel(); tn.Children.Add(Ui.Label("Reach it from anywhere: Cloudflare Tunnel"));
            var steps = new[] {
                new[] { "1", "Add a public hostname to your tunnel", "Cloudflare Zero Trust > Networks > Tunnels > your tunnel (the one Hallow Places or the Assist relay use) > Public hostname > Add a public hostname." },
                new[] { "2", "nas.<your domain> → the agent", "Subdomain nas, your domain, service type HTTP, URL " + ((S.Host ?? "").Trim().Length > 0 ? S.Host.Trim() : "<NAS address>") + ":" + S.AgentPort + " (or " + Agent.Container + ":" + S.AgentPort + " when cloudflared shares the agent's Docker network). Save." },
                new[] { "3", "Check it", "Open https://nas.<your domain>/healthz in a browser - it should answer {\"ok\":true,...}. Then use https://nas.<your domain> as the address in the phone app." },
                new[] { "4", "Leave the rest to the signatures", "TLS is the tunnel's. No Cloudflare Access login in front of it: the phone signs every request with its own key instead. This PC's admin key only works on the home network." },
            };
            foreach (var s in steps)
            {
                var dp = new DockPanel { Margin = new Thickness(0, 4, 0, 10) };
                var num = new Border { Width = 22, Height = 22, CornerRadius = new CornerRadius(11), Background = Ui.Res("PanelHi"), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 0, 12, 0), Child = new TextBlock { Text = s[0], FontSize = 11.5, FontWeight = FontWeights.SemiBold, Foreground = Ui.Res("Muted"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
                DockPanel.SetDock(num, Dock.Left); dp.Children.Add(num);
                var col = new StackPanel(); col.Children.Add(T(s[1], 12.5, "Text", FontWeights.SemiBold)); var w = WrapMuted(s[2]); w.Margin = new Thickness(0, 2, 0, 0); col.Children.Add(w); dp.Children.Add(col);
                tn.Children.Add(dp);
            }
            sp.Children.Add(Card(tn));
            return Scroller(sp);
        }

        // ================================================================ Settings > Phone access
        UIElement AgentSettings()
        {
            var S = C.S; var st = new StackPanel(); st.Children.Add(Ui.Label("Phone access (the Hallow NAS agent)"));
            var en = Ui.Switch("Use the Hallow NAS agent (Phone access and the Docker page)", S.AgentEnabled, on => { S.AgentEnabled = on; S.Save(); C.Refresh(true); }); en.Margin = new Thickness(170, 2, 0, 6); st.Children.Add(en);
            st.Children.Add(FieldRow("Agent folder on the NAS", S.AgentDir, v => S.AgentDir = v.Trim().TrimEnd('/'), "Where it is installed, e.g. " + Agent.DefaultDir + (Allow.ValidRoot((S.AgentDir ?? "").Trim()) ? "" : "  -  must be a full path at least three folders deep")));
            st.Children.Add(FieldRow("Agent port", S.AgentPort.ToString(), v => { int n; if (int.TryParse(v.Trim(), out n) && n > 0 && n < 65536) S.AgentPort = n; }, "The port in its docker-compose.yml (" + Agent.Port + ")"));
            st.Children.Add(FieldRow("Public address", S.AgentPublicUrl, v => S.AgentPublicUrl = v.Trim().TrimEnd('/'), "Optional, e.g. https://nas.example.com - shown on Phone access for the phone app"));
            return st;
        }
    }
}
