// A stand-in for ssh.exe / scp.exe / ssh-keyscan.exe in Hallow NAS's tests (build.ps1 -Tests builds it three times under those names).
// It never connects anywhere. It plays a made-up NAS whose "/" is the folder in FAKE_NAS_ROOT, answers the health probe, smartctl,
// docker logs and docker volume inspect with the recorded made-up outputs in FAKE_NAS_REPLIES, really does mkdir / mv / rmdir / ls /
// cat / rm -f inside that folder, and records every command line in FAKE_NAS_LOG. Anything else is refused (exit 127), and so is a
// call without BatchMode=yes / StrictHostKeyChecking=yes / PasswordAuthentication=no.
// Flags (files in FAKE_NAS_REPLIES): fail-auth, host-key-changed, fail-compose.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

static class FakeSsh
{
    static string Root, Replies, LogFile;
    static int Main(string[] args)
    {
        Root = Environment.GetEnvironmentVariable("FAKE_NAS_ROOT"); Replies = Environment.GetEnvironmentVariable("FAKE_NAS_REPLIES"); LogFile = Environment.GetEnvironmentVariable("FAKE_NAS_LOG");
        if (string.IsNullOrEmpty(Root) || string.IsNullOrEmpty(Replies) || string.IsNullOrEmpty(LogFile)) { Console.Error.WriteLine("fake: not configured"); return 126; }
        Console.OutputEncoding = new UTF8Encoding(false);
        var me = Path.GetFileNameWithoutExtension(Environment.GetCommandLineArgs()[0]).ToLowerInvariant();
        try
        {
            if (me == "ssh-keyscan") { Log("keyscan\t" + args.LastOrDefault()); var k = Path.Combine(Replies, "keyscan.txt"); if (File.Exists(k)) Console.Write(File.ReadAllText(k)); return 0; }
            var opts = string.Join(" ", args);
            if (!opts.Contains("BatchMode=yes") || !opts.Contains("StrictHostKeyChecking=yes") || !opts.Contains("PasswordAuthentication=no")) { Log(me + "\tREFUSED-OPTIONS"); Console.Error.WriteLine("fake: safe options missing"); return 255; }
            if (Flag("host-key-changed")) { Log(me + "\tHOSTKEY"); Console.Error.WriteLine("@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@\n@    WARNING: REMOTE HOST IDENTIFICATION HAS CHANGED!     @\n@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@\nHost key verification failed."); return 255; }
            if (Flag("fail-auth")) { Log(me + "\tAUTH"); Console.Error.WriteLine("tester@127.0.0.1: Permission denied (publickey)."); return 255; }
            if (me == "scp") return Scp(args);
            return Ssh(args[args.Length - 1]);
        }
        catch (Exception e) { Console.Error.WriteLine("fake: " + e.Message); return 1; }
    }
    static bool Flag(string n) { return File.Exists(Path.Combine(Replies, n)); }
    static void Log(string line) { for (int i = 0; i < 20; i++) { try { File.AppendAllText(LogFile, line.Replace("\n", "\\n") + "\n"); return; } catch { System.Threading.Thread.Sleep(20); } } }
    static string Map(string p)
    {
        if (!p.StartsWith("/") || p.Split('/').Any(s => s == "..")) throw new Exception("bad path " + p);
        return Path.Combine(Root, p.TrimStart('/').TrimEnd('/').Replace('/', '\\'));
    }
    static string Reply(string name) { var f = Path.Combine(Replies, name); return File.Exists(f) ? File.ReadAllText(f) : ""; }

    static int Ssh(string cmd)
    {
        Log("ssh\t" + cmd);
        if (cmd.StartsWith("echo '##df'")) { Console.Write(Reply("probe.txt")); return 0; }
        string cwd = null;
        foreach (var part in Regex.Split(cmd, " && "))
        {
            Match m; var q = Regex.Matches(part, "'([^']*)'").Cast<Match>().Select(x => x.Groups[1].Value).ToList();
            if (Regex.IsMatch(part, @"^(sudo -n )?smartctl --scan 2>&1$")) { Console.Write(Reply("smartscan.txt")); continue; }
            if ((m = Regex.Match(part, @"^(sudo -n )?smartctl -H -A -i( -d \w+)? /dev/(\w+) 2>&1$")).Success) { Console.Write(Reply("smart-" + m.Groups[3].Value + ".txt")); continue; }
            if (part.StartsWith("mkdir -p -- ")) { Directory.CreateDirectory(Map(q[0])); continue; }
            if (part.StartsWith("rmdir -- ")) { var d = Map(q[0]); if (Directory.EnumerateFileSystemEntries(d).Any()) { Console.Error.WriteLine("rmdir: failed to remove '" + q[0] + "': Directory not empty"); return 1; } Directory.Delete(d, false); continue; }
            if (part.StartsWith("ls -1Ap -- "))
            {
                if (q[0].Contains("/unreadable")) { Console.WriteLine("ls: cannot open directory '" + q[0] + "': Permission denied"); return 2; }
                var d = Map(q[0]); if (!Directory.Exists(d)) { Console.WriteLine("ls: cannot access '" + q[0] + "': No such file or directory"); return 2; }
                foreach (var e in Directory.GetDirectories(d).Select(Path.GetFileName).OrderBy(x => x, StringComparer.Ordinal)) Console.WriteLine(e + "/");
                foreach (var e in Directory.GetFiles(d).Select(Path.GetFileName).OrderBy(x => x, StringComparer.Ordinal)) Console.WriteLine(e);
                continue;
            }
            if (part.StartsWith("cat -- ")) { var f = Map(q[0]); if (!File.Exists(f)) { Console.WriteLine("cat: " + q[0] + ": No such file or directory"); return 1; } Console.Write(File.ReadAllText(f)); continue; }
            // 1.2: an old .hallow-nas copy - its size, and removing it (inside the made-up NAS folder only, like everything here)
            if (part.StartsWith("du -sk -- ")) { var d = Map(q[0]); if (!Directory.Exists(d)) { Console.WriteLine("du: cannot access '" + q[0] + "': No such file or directory"); return 1; } long n = 0; foreach (var f in Directory.EnumerateFiles(d, "*", SearchOption.AllDirectories)) n += new FileInfo(f).Length; Console.WriteLine(Math.Max(4, (n + 1023) / 1024) + "\t" + q[0]); continue; }
            if (part.StartsWith("rm -rf -- ")) { var d = Map(q[0]); if (d.TrimEnd('\\').Length <= Root.TrimEnd('\\').Length + 1) throw new Exception("rm -rf of the made-up NAS itself"); if (Directory.Exists(d)) Directory.Delete(d, true); continue; }
            if (part.StartsWith("rm -f -- ")) { var f = Map(q[0]); if (File.Exists(f)) File.Delete(f); continue; }
            // 1.4: one file copied (moving the phone app into android-app); a folder named "unreadable" plays a root-owned one
            if (part.StartsWith("cp -- ")) { var f = Map(q[0]); if (q[0].Contains("/unreadable")) { Console.Error.WriteLine("cp: cannot open '" + q[0] + "' for reading: Permission denied"); return 1; } if (!File.Exists(f)) { Console.Error.WriteLine("cp: cannot stat '" + q[0] + "': No such file or directory"); return 1; } File.Copy(f, Map(q[1]), true); continue; }
            if (part.StartsWith("mv -- "))
            {
                var dest = q.Last(); var srcs = q.Take(q.Count - 1).ToList();
                foreach (var s in srcs)
                {
                    var from = Map(s); var to = dest.EndsWith("/") ? Path.Combine(Map(dest), Path.GetFileName(from)) : Map(dest);
                    if (!File.Exists(from) && !Directory.Exists(from)) { Console.Error.WriteLine("mv: cannot stat '" + s + "': No such file or directory"); return 1; }
                    if (Directory.Exists(to)) { Console.Error.WriteLine("fake: mv onto an existing folder " + to); return 1; }
                    if (Directory.Exists(from)) Directory.Move(from, to); else { if (File.Exists(to)) File.Delete(to); File.Move(from, to); }
                }
                continue;
            }
            if (part.StartsWith("cd -- ")) { cwd = Map(q[0]); if (!Directory.Exists(cwd)) { Console.Error.WriteLine("cd: no such directory"); return 1; } continue; }
            if (Regex.IsMatch(part, @"^(sudo -n )?docker compose up -d --build 2>&1$"))
            {
                if (cwd == null) { Console.Error.WriteLine("fake: compose without cd"); return 1; }
                if (Flag("fail-compose")) { Console.WriteLine(" => ERROR [2/4] RUN npm ci\nfailed to solve: process did not complete successfully: exit code: 1"); return 1; }
                // "builds" the folder: its package.json version becomes what the health stand-in answers
                var pj = Path.Combine(cwd, "package.json"); var v = Regex.Match(File.Exists(pj) ? File.ReadAllText(pj) : "", "\"version\"\\s*:\\s*\"([^\"]+)\"").Groups[1].Value;
                File.WriteAllText(Path.Combine(Replies, "deployed-" + Path.GetFileName(cwd) + ".txt"), v);
                // 1.4: what Docker Compose would read with it: docker-compose.override.yml (the health stand-in serves /app/ from its APP_DIR)
                var ov = Path.Combine(cwd, "docker-compose.override.yml"); var rec = Path.Combine(Replies, "deployed-" + Path.GetFileName(cwd) + "-override.txt");
                if (File.Exists(ov)) File.WriteAllText(rec, File.ReadAllText(ov)); else if (File.Exists(rec)) File.Delete(rec);
                Console.WriteLine(" Container " + Path.GetFileName(cwd) + "  Recreated\n Container " + Path.GetFileName(cwd) + "  Started");
                cwd = null; continue;
            }
            if (Regex.IsMatch(part, @"^(sudo -n )?docker logs --tail \d+ -- '[^']+' 2>&1$")) { Console.Write(Reply("logs.txt")); continue; }
            if (Regex.IsMatch(part, @"^(sudo -n )?docker volume inspect ")) { Console.Write(Reply("volume.txt")); continue; }
            Console.Error.WriteLine("fake: not something a NAS stand-in does: " + part); return 127;
        }
        return 0;
    }

    // scp [-p] [-r] -i key -P port -o ... src... user@host:/dest
    static int Scp(string[] args)
    {
        var rest = new List<string>();
        for (int i = 0; i < args.Length; i++)
        {
            var a = args[i];
            if (a == "-r" || a == "-p") continue;
            if (a == "-i" || a == "-P" || a == "-o") { i++; continue; }
            rest.Add(a);
        }
        var dest = rest.Last(); var srcs = rest.Take(rest.Count - 1).ToList();
        var colon = dest.IndexOf(":/"); if (colon < 0) { Console.Error.WriteLine("fake: no remote target"); return 1; }
        var remote = dest.Substring(colon + 1);
        Log("scp\t" + remote + "\t" + string.Join("|", srcs.Select(Path.GetFileName)));
        if (remote.EndsWith("/"))
        {
            var d = Map(remote); if (!Directory.Exists(d)) { Console.Error.WriteLine("scp: " + remote + ": No such file or directory"); return 1; }
            foreach (var s in srcs) { var to = Path.Combine(d, Path.GetFileName(s.TrimEnd('\\'))); if (Directory.Exists(s)) CopyDir(s, to); else File.Copy(s, to, true); }
        }
        else
        {
            var to = Map(remote); if (!Directory.Exists(Path.GetDirectoryName(to))) { Console.Error.WriteLine("scp: " + remote + ": No such file or directory"); return 1; }
            File.Copy(srcs.Single(), to, true);
        }
        return 0;
    }
    static void CopyDir(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var f in Directory.GetFiles(from)) File.Copy(f, Path.Combine(to, Path.GetFileName(f)), true);
        foreach (var d in Directory.GetDirectories(from)) CopyDir(d, Path.Combine(to, Path.GetFileName(d)));
    }
}
