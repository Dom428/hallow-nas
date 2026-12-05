// Hallow NAS 1.2 - the controller's new parts: history for the graphs, storage and the warning threshold, the alerts centre
// (acknowledge / mute - the agent's alerts on the agent, shared with the phones; the PC's own in LocalAlertBook), "the agent doesn't
// answer" and "the agent can be updated" alerts, the live tail of a container's log (search, copy, restart), and removing old copies
// in .hallow-nas (listed first, asked first, nothing else ever removed).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace HallowNAS
{
    public partial class Controller
    {
        // tests and --snap swap these (the real clipboard is never touched there)
        public static Action<string> Clip = t => System.Windows.Clipboard.SetText(t);
        public string HistRange = "24h";
        LocalAlertBook book;
        public LocalAlertBook Book { get { return book ?? (book = LocalAlertBook.Load(SnapMode ? null : Path.Combine(Paths.Dir, "alerts.json"))); } }
        DateTime UtcNow { get { return SnapMode ? DateTime.SpecifyKind(Now(), DateTimeKind.Utc) : DateTime.UtcNow; } }

        // ================================================================ reading (ReadAgent calls this with the admin key working)
        void ReadMore(AgentReading a, AgentClient cl)
        {
            int st; string err;
            if (a.Has("history")) a.History = cl.Call<AgentHistory>("GET", "/api/history?range=" + HistRange, null, out st, out err);
            if (a.Has("storage")) a.Storage = cl.Call<AgentStorage>("GET", "/api/storage", null, out st, out err);
            if (a.Has("alerts-centre")) a.Centre = cl.Call<AgentCentre>("GET", "/api/alerts?days=7", null, out st, out err);
            if (a.Storage != null && a.Storage.FullPercent >= 50 && a.Storage.FullPercent <= 99) S.FullPercent = a.Storage.FullPercent;   // one threshold for the PC and the phones
        }
        // after the alerts are known (Apply): the PC's own "agent" alerts, then the book (history, acknowledged, muted)
        void ApplyMore(Reading r)
        {
            var a = r.Agent;
            if (a != null && a.Reachable && !S.AgentSeen) { S.AgentSeen = true; S.Save(); }
            if (S.AgentEnabled && S.AgentSeen && a != null && !a.Reachable)
                AlertsNow.Add(new Alert { Key = "pc:agent-down", Kind = "agent", Text = "The Hallow NAS agent doesn't answer on the home network - phones can't reach your NAS either. Phone access shows its log." });
            if (a != null && a.Reachable && a.Behind)
                AlertsNow.Add(new Alert { Key = "pc:agent-update:" + Agent.Version, Kind = "update", Text = "The Hallow NAS agent " + Agent.Version + " is ready to install (the NAS runs " + (a.Version ?? "?") + ") - for the graphs, storage trends and the alerts centre. Phone access updates it." });
            Book.Update(AlertsNow, UtcNow);
        }
        // status.json (counts only): how many volumes / folders the agent thinks will be full within its "soon" window, and the nearest in days
        public int StorageFullSoon() { var st = R.Agent != null ? R.Agent.Storage : null; if (st == null || st.Items == null) return 0; var now = SnapMode ? DateTime.SpecifyKind(Now(), DateTimeKind.Utc) : DateTime.UtcNow; return st.Items.Count(i => { var d = A12.DaysToFull(i, now); return d.HasValue && d.Value <= st.SoonDays; }); }
        public object FullSoonDays() { var st = R.Agent != null ? R.Agent.Storage : null; if (st == null || st.Items == null) return null; var now = SnapMode ? DateTime.SpecifyKind(Now(), DateTimeKind.Utc) : DateTime.UtcNow; var d = st.Items.Select(i => A12.DaysToFull(i, now)).Where(x => x.HasValue).Select(x => x.Value).ToList(); return d.Count == 0 ? null : (object)d.Min(); }
        public int NewAlerts { get { return AlertsNow.Count(x => !x.AckAt.HasValue && !x.Muted); } }

        public void SetRange(string range)
        {
            if (range != "24h" && range != "7d" || range == HistRange && R.Agent != null && R.Agent.History != null && R.Agent.History.Range == range) return;
            HistRange = range; Fire();
            if (!AgentReady || !R.Agent.Has("history")) return;
            var a = R.Agent;
            Background(() =>
            {
                int st; string err; var h = Client().Call<AgentHistory>("GET", "/api/history?range=" + range, null, out st, out err);
                OnUi(() => { if (h != null && R.Agent == a) a.History = h; else if (h == null) Say("The agent didn't give its history: " + err); Fire(); });
            }, "history");
        }

        // ================================================================ the warning threshold (the agent's, shared; and this PC's own for SSH)
        public void SetThreshold(int pct)
        {
            if (pct < 50 || pct > 99 || pct == S.FullPercent) return;
            S.FullPercent = pct; S.Save();
            if (!AgentReady || !R.Agent.Has("storage")) { Say("Warning threshold: " + pct + "%."); Refresh(false); return; }
            Background(() =>
            {
                int st; string err; var rep = Client().Call<AgentSettings>("PUT", "/api/settings", "{\"fullPercent\":" + pct + "}", out st, out err);
                OnUi(() => { Say(rep != null ? "Warning threshold: " + rep.FullPercent + "% - here, on the agent and on your phones." : "Saved here, but the agent didn't take it: " + err); Refresh(false); });
            }, "threshold");
        }

        // ================================================================ the alerts centre
        public void AckAlert(Alert a)
        {
            if (a == null) return;
            if (a.AgentId == null) { Book.Ack(a.Key, UtcNow); Book.Update(AlertsNow, UtcNow); Fire(); return; }
            AgentPost("/api/alerts/ack", a.AgentKey.HasValue ? "{\"key\":" + a.AgentKey.Value + "}" : "{\"id\":" + Family.Json(a.AgentId) + "}", "Acknowledged.");
        }
        public void AckAll()
        {
            Book.Ack(null, UtcNow); Book.Update(AlertsNow, UtcNow);
            if (AgentReady && R.Agent.Has("alerts-centre") && AlertsNow.Any(x => x.AgentId != null && !x.AckAt.HasValue)) AgentPost("/api/alerts/ack", "{\"all\":true}", "Every alert is acknowledged.");
            else { Say("Every alert is acknowledged."); }
        }
        // hours null = until unmuted; wholeKind = every alert of this kind
        public void MuteAlert(Alert a, bool wholeKind, double? hours)
        {
            if (a == null) return;
            var how = hours == null ? "until you unmute it" : hours <= 1 ? "for an hour" : hours <= 24 ? "for a day" : "for a week";
            if (a.AgentId == null) { Book.Mute(wholeKind ? "kind:" + a.Kind : a.Key, hours, UtcNow); Book.Update(AlertsNow, UtcNow); Say("Muted " + how + "."); return; }
            var target = wholeKind ? "kind:" + a.AgentKind : a.AgentId;
            AgentPost("/api/alerts/mute", "{\"target\":" + Family.Json(target) + (hours.HasValue ? ",\"hours\":" + hours.Value.ToString(CultureInfo.InvariantCulture) : "") + "}", "Muted " + how + " - on the agent, so your phones don't notify it either.");
        }
        public void Unmute(string target, bool onAgent)
        {
            if (!onAgent) { Book.Unmute(target); Book.Update(AlertsNow, UtcNow); Say("Unmuted."); return; }
            AgentPost("/api/alerts/unmute", "{\"target\":" + Family.Json(target) + "}", "Unmuted.");
        }
        void AgentPost(string path, string json, string done)
        {
            if (!AgentReady) { Say("The agent isn't reachable with this PC's admin key."); return; }
            Background(() =>
            {
                int st; string err; var rep = Client().Call<AgentOk>("POST", path, json, out st, out err);
                OnUi(() => { Say(rep != null ? done : "The agent said no: " + err); Refresh(false); });
            }, "alerts");
        }

        // ================================================================ the live tail of a container's log
        public LogTail Tail; public event Action TailChanged; bool tailBusy;
        public void OpenLogs(string name)
        {
            if (Tail != null && Tail.Name == name) { CloseLogs(); return; }
            var withTimes = AgentReady && R.Agent.Has("logs-since");
            var t = new LogTail { Name = name, Stamped = withTimes, Live = withTimes };
            Tail = t; Fire();
            Background(() =>
            {
                int st; var text = Client().Raw("GET", "/api/containers/" + Uri.EscapeDataString(name) + "/logs?tail=200" + (withTimes ? "&timestamps=1" : ""), null, out st);
                OnUi(() => { if (Tail != t) return; if (st == 200) t.Add(text); else t.Error = "The agent didn't give the log (" + (st <= 0 ? "no answer" : "it answered " + st) + ")."; Fire(); });
            }, "container logs");
        }
        public void CloseLogs() { Tail = null; Fire(); }
        // every few seconds while the log is shown and Live is on: only the newer lines
        public void PollTail()
        {
            var t = Tail; if (t == null || !t.Live || !t.Stamped || tailBusy || !AgentReady) return;
            var since = LogTail.Since(t.LastStamp);
            tailBusy = true;
            Background(() =>
            {
                int st; var text = Client().Raw("GET", "/api/containers/" + Uri.EscapeDataString(t.Name) + "/logs?tail=500&timestamps=1" + (since != null ? "&since=" + since : ""), null, out st);
                OnUi(() =>
                {
                    tailBusy = false; if (Tail != t) return;
                    if (st == 200) { t.Error = null; if (t.Add(text) > 0) { var h = TailChanged; if (h != null) h(); } }
                    else { t.Error = "The live log paused - the agent didn't answer (" + (st <= 0 ? "no answer" : st.ToString()) + ")."; t.Live = false; Fire(); }
                });
            }, "tail");
        }
        public void CopyLogs()
        {
            var t = Tail; if (t == null) return;
            var lines = t.Shown();
            try { Clip(t.ShownText()); Say("Copied " + Fmt.Count(lines.Count, "line") + " of " + t.Name + "'s log" + (t.Search.Trim().Length > 0 ? " (the ones with \"" + t.Search.Trim() + "\")" : "") + "."); }
            catch { Say("The clipboard is busy - try again."); }
        }

        // ================================================================ old copies in .hallow-nas (each service folder and the agent's)
        public List<OldCopy> OldCopies; public bool OldBusy; public string OldError;
        public readonly HashSet<string> OldChosen = new HashSet<string>();
        List<KeyValuePair<string, string>> CopyFolders()
        {
            var l = new List<KeyValuePair<string, string>>();
            foreach (var d in S.Services.Where(x => x.Enabled && Allow.ValidRoot(x.NasDir))) l.Add(new KeyValuePair<string, string>(d.Name, d.NasDir));
            var ag = S.AgentService(); if (S.AgentEnabled && Allow.ValidRoot(ag.NasDir) && !l.Any(x => x.Value == ag.NasDir)) l.Add(new KeyValuePair<string, string>(ag.Name, ag.NasDir));
            return l;
        }
        public List<OldCopy> ReadOldCopies(out string error)
        {
            error = null; var list = new List<OldCopy>();
            foreach (var f in CopyFolders())
            {
                var ns = f.Value + "/" + Allow.Ns;
                // the service folder first: .hallow-nas must be a real folder there ("name/"), never a link to somewhere else
                var top = Ssh.Exec(Allow.Ls(f.Value), 30000);
                if (!top.Ok) { if (!top.All.Contains("No such file or directory")) error = Jobs.Why(top, Ssh); continue; }
                var entries = (top.Out ?? "").Split('\n').Select(x => x.Trim()).ToList();
                if (!entries.Contains(Allow.Ns + "/")) { if (entries.Contains(Allow.Ns)) error = f.Key + ": " + Allow.Ns + " isn't a plain folder (a link?) - left alone."; continue; }
                var r = Ssh.Exec(Allow.Ls(ns), 30000);
                if (!r.Ok) { if (r.All.Contains("No such file or directory")) continue; error = Jobs.Why(r, Ssh); continue; }
                // "name/" = a real folder (ls -p doesn't follow links, so a link is never listed as one)
                foreach (var line in (r.Out ?? "").Split('\n').Select(x => x.Trim()).Where(x => x.EndsWith("/")))
                {
                    var name = line.TrimEnd('/'); if (!Allow.OldName.IsMatch(name)) continue;
                    var c = new OldCopy { Service = f.Key, Dir = f.Value, Name = name, Path = ns + "/" + name, Made = OldCopy.Stamp(name) };
                    var du = Ssh.Exec(Allow.Du(c.Path), 60000); if (du.Ok) c.Kb = OldCopy.ParseDu(du.Out);
                    var svc = S.Services.FirstOrDefault(x => x.NasDir == f.Value); var key = svc != null ? svc.Key : Agent.Key;
                    var rec = RollbackFor(key); c.KeptForRollBack = rec != null && name == "backup-" + rec.Stamp;
                    list.Add(c);
                }
            }
            return list.OrderBy(x => x.Service).ThenByDescending(x => x.Name).ToList();
        }
        public void FindOldCopies()
        {
            if (OldBusy) return;
            if (!S.SshReady || !Ssh.Trusted) { Say("Looking for old copies needs SSH (Settings > Connection)."); return; }
            OldBusy = true; OldError = null; Fire();
            Background(() => { string err; var l = ReadOldCopies(out err); OnUi(() => { OldCopies = l; OldError = err; OldBusy = false; OldChosen.RemoveWhere(p => !l.Any(x => x.Path == p && !x.KeptForRollBack)); Fire(); }); }, "old copies");
        }
        public static string RemoveText(List<OldCopy> chosen)
        {
            var sb = new System.Text.StringBuilder("These folders are deleted on the NAS - for good, they don't go to a recycle bin:\n\n");
            foreach (var c in chosen) sb.Append("•  " + c.Path + "  (" + (c.Kb >= 0 ? Fmt.Size(c.Kb * 1024) : "size unknown") + ", " + c.KindText + ")\n");
            var kb = chosen.Where(c => c.Kb > 0).Sum(c => c.Kb);
            sb.Append("\n" + (kb > 0 ? "That frees about " + Fmt.Size(kb * 1024) + ". " : "") + "Nothing else is touched: not the services, their .env or data, and not the copy kept for Roll back. You can't roll back to these versions afterwards.");
            return sb.ToString();
        }
        public void RemoveOldCopies()
        {
            if (Busy) { Say("Something is already running."); return; }
            var chosen = (OldCopies ?? new List<OldCopy>()).Where(c => OldChosen.Contains(c.Path) && !c.KeptForRollBack).ToList();
            if (chosen.Count == 0) return;
            if (!Ask.Show(Win, new AskSpec { Title = "Delete " + Fmt.Count(chosen.Count, "old copy") .Replace("copys", "copies") + "?", Text = RemoveText(chosen), Go = "Delete", Stay = "Not now", Tone = AskTone.Danger })) return;
            OldBusy = true; Fire();
            Background(() =>
            {
                var failed = new List<string>(); int done = 0;
                foreach (var c in chosen) { var r = Ssh.Exec(Allow.RmOld(c.Path), 120000); if (r.Ok) done++; else failed.Add(c.Name + ": " + Jobs.Why(r, Ssh)); }
                string err; var l = ReadOldCopies(out err);
                OnUi(() =>
                {
                    OldCopies = l; OldError = err; OldBusy = false; OldChosen.Clear();
                    Say(failed.Count == 0 ? "Deleted " + Fmt.Count(done, "old copy").Replace("copys", "copies") + "." : "Deleted " + done + "; not deleted: " + string.Join("; ", failed));
                });
            }, "remove old copies");
        }
    }
}
