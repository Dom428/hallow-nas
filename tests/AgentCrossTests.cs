// Hallow NAS 1.2 cross tests: this PC app against the REAL Hallow NAS agent 1.1 (agent\server.js, run by node on 127.0.0.1 through
// agent\test\pc-harness.mjs with the agent's own stand-ins: a made-up /proc and /sys in a temp folder, the fake Docker Engine, made-up
// containers). Signed with a made-up admin token. Nothing real: no NAS, no Docker, no network beyond 127.0.0.1. Skipped (said so)
// when node isn't on PATH.
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace HallowNAS.Tests
{
    public static partial class Run
    {
        static string NodeExe()
        {
            foreach (var d in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';'))
            {
                try { var f = Path.Combine(d.Trim().Trim('"'), "node.exe"); if (d.Trim().Length > 0 && File.Exists(f)) return f; } catch { }
            }
            return null;
        }
        static void AgentCrossTests()
        {
            var node = NodeExe();
            var repo = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(typeof(Run).Assembly.Location), ".."));
            var harness = Path.Combine(repo, @"agent\test\pc-harness.mjs");
            if (node == null || !File.Exists(harness)) { Console.WriteLine("skip cross tests with the real agent: " + (node == null ? "node isn't on PATH" : "no agent\\test\\pc-harness.mjs")); return; }
            var token = string.Concat(Enumerable.Range(0, 32).Select(i => ((i * 37 + 11) % 256).ToString("x2")));   // made up
            var psi = new ProcessStartInfo(node, "\"" + harness + "\" " + token) { UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true, WorkingDirectory = Path.Combine(repo, "agent") };
            Process p = null;
            try
            {
                p = Process.Start(psi);
                Func<string> line = () => { var rl = p.StandardOutput.ReadLineAsync(); return rl.Wait(20000) ? rl.Result : null; };
                Func<string, bool> say = cmd => { p.StandardInput.WriteLine(cmd); p.StandardInput.Flush(); var r = line(); return r != null && r.Contains("\"ok\":true"); };
                var first = line(); var m = Regex.Match(first ?? "", "\"port\":(\\d+)");
                Ok(m.Success, "the real agent 1.1 runs on 127.0.0.1 with made-up data" + (m.Success ? "" : " - it said: " + first + " " + p.StandardError.ReadToEnd()));
                if (!m.Success) return;
                var s = TestSettings(); s.AgentPort = int.Parse(m.Groups[1].Value); s.AgentKey = Agent.Protect(token);
                var c = new Controller(new RealRunner(), new RealHttp(), new FakeGames(), s, false); c.Ssh.TrustOverride = true;
                c.Apply(c.Read(true));
                var a = c.R.Agent;
                Ok(a.Reachable && a.KeyOk && a.Version == Agent.Version && !a.Behind && new[] { "history", "storage", "alerts-centre", "logs-since" }.All(a.Has), "cross: the agent answers " + Agent.Version + " with history, storage, alerts-centre and logs-since, and takes this PC's signature");
                var h = a.History;
                Ok(h != null && h.Range == "24h" && h.Times.Length == 288 && h.Host.Cpu.Length == 288 && h.Host.Mem.Last().HasValue && h.Host.Rx.Length == 288 && h.Containers.Any(x => x.Name == "media" && x.Cpu.Last().HasValue && x.Mem.Last() > 300e6),
                    "cross: 24-hour history (288 five-minute steps) with the host and each container (media: about 400 MB)" + (h == null ? " - none" : " - got " + h.Range + " " + (h.Times ?? new long[0]).Length + " mem " + h.Host.Mem.Last() + " " + string.Join("; ", (h.Containers ?? new AgentContSeries[0]).Select(x => x.Name + " " + x.Cpu.Last() + " " + x.Mem.Last()))));
                var st = a.Storage;
                Ok(st != null && st.Items.Any(x => x.Kind == "volume" && x.Total > 0) && st.Items.Any(x => x.Name == "Photos" && x.Kind == "folder" && x.Used >= 4096) && st.FullPercent == c.S.FullPercent, "cross: storage per volume and shared folder, and the threshold");
                // the threshold, shared
                c.SetThreshold(c.S.FullPercent == 85 ? 80 : 85); var want = c.S.FullPercent; Pump(() => c.Message != null && c.Message.StartsWith("Warning threshold"), 10000); Pump(() => !c.Checking, 10000);
                int code; string err; var back = c.Client().Call<AgentSettings>("GET", "/api/settings", null, out code, out err);
                Ok(back != null && back.FullPercent == want, "cross: the warning threshold is saved on the agent (GET /api/settings says " + (back == null ? err : back.FullPercent.ToString()) + "%)");
                // 7 days
                c.SetRange("7d"); Pump(() => c.R.Agent.History != null && c.R.Agent.History.Range == "7d", 10000);
                Ok(c.R.Agent.History != null && c.R.Agent.History.Range == "7d" && c.R.Agent.History.Times.Length == 168, "cross: the 7-day history (168 hourly steps)");
                // an alert: raised, acknowledged, muted
                Ok(say("break"), "cross: a container stops unexpectedly on the made-up Docker");
                c.Refresh(true); Pump(() => !c.Checking, 15000);
                var al = c.AlertsNow.FirstOrDefault(x => x.AgentId != null && x.AgentId.Contains("broken-app"));
                Ok(al != null && al.AgentKey.HasValue && al.Notify && !al.AckAt.HasValue && al.Since.HasValue, "cross: its alert arrives with its key and since, to be notified");
                if (al != null)
                {
                    c.AckAlert(al); Pump(() => c.Message == "Acknowledged.", 10000); Pump(() => !c.Checking, 10000);
                    var al2 = c.AlertsNow.FirstOrDefault(x => x.AgentId == al.AgentId);
                    Ok(al2 != null && al2.AckAt.HasValue && al2.AckBy != null, "cross: Acknowledge is kept by the agent (and shown with who)");
                    c.MuteAlert(al2, true, 24); Pump(() => c.Message != null && c.Message.StartsWith("Muted"), 10000); Pump(() => !c.Checking, 10000);
                    var al3 = c.AlertsNow.FirstOrDefault(x => x.AgentId == al.AgentId);
                    Ok(al3 != null && al3.Muted && !al3.Notify && c.R.Agent.Centre.Mutes.Any(x => x.Target == "kind:" + al.AgentKind && x.Until != null), "cross: Mute every " + al.AgentKind + " alert for a day - muted on the agent, never notified");
                    c.Unmute("kind:" + al.AgentKind, true); Pump(() => c.Message == "Unmuted.", 10000); Pump(() => !c.Checking, 10000);
                    Ok(!c.R.Agent.Centre.Mutes.Any() && c.R.Agent.Centre.History.Any(x => x.Id == al.AgentId && x.Ack != null), "cross: Unmute; the history keeps the acknowledged alert");
                }
                // the live log
                c.OpenLogs("media"); Pump(() => c.Tail != null && (c.Tail.Lines.Count > 0 || c.Tail.Error != null), 10000);
                var t = c.Tail;
                Ok(t != null && t.Stamped && t.Lines.Count >= 3 && t.Lines.All(x => x.Stamp != null) && !t.Lines.Any(x => x.Text.Contains("made-up-key-0001")) && t.Lines.Any(x => x.Text.Contains("listening on 8096")), "cross: Logs - timestamped, the secret masked by the agent");
                var before = t.Lines.Count;
                Ok(say("log a new line from the cross test"), "cross: a new log line on the made-up Docker");
                c.PollTail(); Pump(() => t.Lines.Count > before || t.Error != null, 10000);
                c.PollTail(); System.Threading.Thread.Sleep(300); Pump(() => true, 500); c.PollTail(); System.Threading.Thread.Sleep(300); Pump(() => true, 500);
                Ok(t.Error == null && t.Lines.Count(x => x.Text.Contains("a new line from the cross test")) == 1 && t.Lines.Count == before + 1, "cross: the live log adds just the new line (since=...), once");
                c.CloseLogs();
                say("quit");
            }
            catch (Exception e) { fail++; Console.WriteLine("FAIL cross tests: " + e.Message); }
            finally { try { if (p != null && !p.WaitForExit(5000)) p.Kill(); } catch { } }
        }
    }
}
