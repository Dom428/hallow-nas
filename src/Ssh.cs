// Hallow NAS - talking to the NAS with Windows' own OpenSSH client (C:\Windows\System32\OpenSSH\ssh.exe / scp.exe / ssh-keyscan.exe):
// nothing to install, no new libraries. Key sign-in only:
//   BatchMode=yes (never a password or passphrase prompt), PasswordAuthentication=no, IdentitiesOnly=yes, the key file you chose,
//   StrictHostKeyChecking=yes against Hallow NAS's own known_hosts - written only after you compared and trusted the NAS's
//   fingerprint the first time (ssh-keyscan reads it). A changed fingerprint stops everything; it is never accepted by itself.
// Every remote command goes through Allow.Check first (Remote.cs) - anything not on the allow-list is refused before ssh starts.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace HallowNAS
{
    public class ProcResult
    {
        public int Exit = -1; public string Out = "", Err = ""; public bool TimedOut, Refused;
        public bool Ok { get { return Exit == 0 && !TimedOut && !Refused; } }
        public string All { get { return (Out ?? "") + (string.IsNullOrEmpty(Err) ? "" : (string.IsNullOrEmpty(Out) ? "" : "\n") + Err); } }
    }

    public interface IRunner { ProcResult Run(string exe, IList<string> args, int timeoutMs); }

    // Starts only Windows' OpenSSH tools (or, in test mode, only the stand-ins inside the test folder). Never a shell.
    public class RealRunner : IRunner
    {
        public static readonly string[] Tools = { "ssh.exe", "scp.exe", "ssh-keyscan.exe" };
        public static bool Permitted(string exe)
        {
            if (string.IsNullOrEmpty(exe)) return false;
            string full; try { full = Path.GetFullPath(exe); } catch { return false; }
            var dir = Path.GetDirectoryName(full); var name = Path.GetFileName(full);
            if (!Tools.Contains(name, StringComparer.OrdinalIgnoreCase)) return false;
            return string.Equals(dir.TrimEnd('\\'), Path.GetFullPath(Paths.SshBin).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
        }
        public ProcResult Run(string exe, IList<string> args, int timeoutMs)
        {
            if (!Permitted(exe)) return new ProcResult { Refused = true, Err = "Hallow NAS only starts Windows' own OpenSSH tools." };
            if (!File.Exists(exe)) return new ProcResult { Exit = -1, Err = "Windows' OpenSSH client isn't installed (Settings > System > Optional features > OpenSSH Client)." };
            var psi = new ProcessStartInfo(exe, Quote.Join(args)) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true,
                StandardOutputEncoding = new UTF8Encoding(false), StandardErrorEncoding = new UTF8Encoding(false) };
            var r = new ProcResult();
            using (var p = new Process { StartInfo = psi })
            {
                var o = new StringBuilder(); var e = new StringBuilder();
                p.OutputDataReceived += (s, a) => { if (a.Data != null) lock (o) { if (o.Length < 4 * 1024 * 1024) o.Append(a.Data).Append('\n'); } };
                p.ErrorDataReceived += (s, a) => { if (a.Data != null) lock (e) { if (e.Length < 1024 * 1024) e.Append(a.Data).Append('\n'); } };
                p.Start(); p.BeginOutputReadLine(); p.BeginErrorReadLine();
                try { p.StandardInput.Close(); } catch { }   // nothing is ever typed in (no password, no passphrase)
                if (!p.WaitForExit(timeoutMs)) { r.TimedOut = true; try { p.Kill(); } catch { } p.WaitForExit(3000); }
                else p.WaitForExit();
                r.Exit = r.TimedOut ? -1 : p.ExitCode;
                lock (o) r.Out = o.ToString(); lock (e) r.Err = e.ToString();
            }
            return r;
        }
    }

    public static class Quote
    {
        // Windows command-line quoting (CommandLineToArgvW rules) for one argument
        public static string Arg(string a)
        {
            if (a == null) a = "";
            if (a.Length > 0 && a.IndexOfAny(new[] { ' ', '\t', '"' }) < 0) return a;
            var sb = new StringBuilder("\"");
            int bs = 0;
            foreach (var ch in a)
            {
                if (ch == '\\') { bs++; continue; }
                if (ch == '"') { sb.Append('\\', bs * 2 + 1); sb.Append('"'); bs = 0; continue; }
                sb.Append('\\', bs); bs = 0; sb.Append(ch);
            }
            sb.Append('\\', bs * 2); sb.Append('"');
            return sb.ToString();
        }
        public static string Join(IEnumerable<string> args) { return string.Join(" ", args.Select(Arg)); }
    }

    public class HostKey { public string Type, Blob, Fingerprint; public string Line; }

    public static class KnownHosts
    {
        public static string HostPattern(string host, int port) { return port == 22 ? host : "[" + host + "]:" + port; }
        // "SHA256:..." the way ssh shows it: SHA-256 of the key blob, base64 without padding
        public static string Fingerprint(string blobBase64)
        {
            try { using (var sha = SHA256.Create()) return "SHA256:" + Convert.ToBase64String(sha.ComputeHash(Convert.FromBase64String(blobBase64))).TrimEnd('='); }
            catch { return null; }
        }
        public static string TypeName(string t)
        {
            if (t == "ssh-ed25519") return "ED25519"; if (t == "ssh-rsa") return "RSA";
            if (t != null && t.StartsWith("ecdsa-")) return "ECDSA"; return t ?? "?";
        }
        // ssh-keyscan's lines ("host type base64") -> the best key (ED25519, then ECDSA, then RSA)
        public static HostKey Pick(string keyscanOut)
        {
            var keys = new List<HostKey>();
            foreach (var raw in (keyscanOut ?? "").Split('\n'))
            {
                var l = raw.Trim(); if (l.Length == 0 || l.StartsWith("#")) continue;
                var p = l.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries); if (p.Length < 3) continue;
                if (!Regex.IsMatch(p[1], "^(ssh-ed25519|ssh-rsa|ecdsa-sha2-nistp(256|384|521))$") || !Regex.IsMatch(p[2], "^[A-Za-z0-9+/=]+$")) continue;
                var fp = Fingerprint(p[2]); if (fp == null) continue;
                keys.Add(new HostKey { Type = p[1], Blob = p[2], Fingerprint = fp });
            }
            Func<HostKey, int> rank = k => k.Type == "ssh-ed25519" ? 0 : k.Type.StartsWith("ecdsa") ? 1 : 2;
            return keys.OrderBy(rank).FirstOrDefault();
        }
        public static bool Has(string file, string host, int port)
        {
            try { if (!File.Exists(file)) return false; var pat = HostPattern(host, port) + " "; return File.ReadAllLines(file).Any(l => l.StartsWith(pat, StringComparison.OrdinalIgnoreCase)); }
            catch { return false; }
        }
        public static string Stored(string file, string host, int port)
        {
            try { if (!File.Exists(file)) return null; var pat = HostPattern(host, port) + " "; var l = File.ReadAllLines(file).FirstOrDefault(x => x.StartsWith(pat, StringComparison.OrdinalIgnoreCase)); if (l == null) return null; var p = l.Split(' '); return p.Length >= 3 ? Fingerprint(p[2]) : null; }
            catch { return null; }
        }
        // only after the user trusted it; replaces nothing else in the file
        public static void Trust(string file, string host, int port, HostKey k)
        {
            if (NasSettings.Frozen) return;
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            var pat = HostPattern(host, port) + " ";
            var lines = File.Exists(file) ? File.ReadAllLines(file).Where(l => !l.StartsWith(pat, StringComparison.OrdinalIgnoreCase)).ToList() : new List<string>();
            lines.Add(HostPattern(host, port) + " " + k.Type + " " + k.Blob);
            File.WriteAllText(file, string.Join("\n", lines) + "\n", new UTF8Encoding(false));
        }
        // Settings > Connection > Forget (after the user confirmed - e.g. UGOS was reinstalled)
        public static void Forget(string file, string host, int port)
        {
            if (NasSettings.Frozen || !File.Exists(file)) return;
            var pat = HostPattern(host, port) + " ";
            File.WriteAllText(file, string.Join("\n", File.ReadAllLines(file).Where(l => l.Trim().Length > 0 && !l.StartsWith(pat, StringComparison.OrdinalIgnoreCase))) + "\n", new UTF8Encoding(false));
        }
    }

    public enum SshTrouble { None, NotSetUp, Unknown, Changed, KeyRefused, KeyMissing, Unreachable, NoClient, Refused, Failed }

    public class SshClient
    {
        public readonly IRunner R; public readonly NasSettings S;
        public SshClient(IRunner r, NasSettings s) { R = r; S = s; }
        public string Exe(string name) { return Path.Combine(Paths.SshBin, name); }
        public static bool ValidHost(string h) { return !string.IsNullOrEmpty(h) && h.Length <= 253 && (Regex.IsMatch(h, @"^[A-Za-z0-9]([A-Za-z0-9.-]*[A-Za-z0-9])?$") || Regex.IsMatch(h, @"^[0-9A-Fa-f:]+$") && h.Contains(":")); }
        public static bool ValidUser(string u) { return !string.IsNullOrEmpty(u) && Regex.IsMatch(u, @"^[A-Za-z_][A-Za-z0-9_.-]{0,31}$"); }
        // what's missing before ssh can be tried (null = ready)
        public string SetupProblem()
        {
            if (!S.SshReady) return "Type the NAS address, your SSH account and the key file in Settings > Connection.";
            if (!ValidHost(S.Host.Trim())) return "The NAS address can only have letters, digits, dots and dashes (or an IPv6 address).";
            if (!ValidUser(S.User.Trim())) return "The SSH account name can only have letters, digits, dots, dashes and underscores.";
            if (TrustOverride == null && !File.Exists(S.KeyFile)) return "The key file wasn't found. Pick your private key (for example id_ed25519) in Settings > Connection.";
            if (S.KeyFile.EndsWith(".pub", StringComparison.OrdinalIgnoreCase)) return "That's the public half of the key (.pub). Pick the private key file next to it.";
            return null;
        }
        string KnownHostsArg { get { return Paths.KnownHosts.Replace('\\', '/'); } }
        List<string> Opts(bool scp)
        {
            var l = new List<string> { "-i", S.KeyFile, scp ? "-P" : "-p", S.Port.ToString(),
                "-o", "BatchMode=yes", "-o", "ConnectTimeout=10", "-o", "StrictHostKeyChecking=yes",
                "-o", "UserKnownHostsFile=\"" + KnownHostsArg + "\"", "-o", "GlobalKnownHostsFile=\"" + KnownHostsArg + "\"",
                "-o", "IdentitiesOnly=yes", "-o", "PasswordAuthentication=no", "-o", "KbdInteractiveAuthentication=no", "-o", "PreferredAuthentications=publickey",
                "-o", "ServerAliveInterval=15", "-o", "ServerAliveCountMax=4" };
            return l;
        }
        string Dest { get { return S.User.Trim() + "@" + S.Host.Trim(); } }

        // ssh-keyscan: the NAS's host key, to show its fingerprint before anything else (read only)
        public HostKey Scan(out string error)
        {
            error = SetupProblem(); if (error != null) return null;
            var r = R.Run(Exe("ssh-keyscan.exe"), new List<string> { "-T", "10", "-p", S.Port.ToString(), "-t", "ed25519,ecdsa,rsa", S.Host.Trim() }, 20000);
            if (r.Refused) { error = r.Err; return null; }
            var k = KnownHosts.Pick(r.Out);
            if (k == null) error = "The NAS didn't answer on SSH port " + S.Port + ". Is SSH turned on in UGOS (Control Panel > Terminal)?";
            return k;
        }
        public bool? TrustOverride;   // --snap: the made-up NAS counts as trusted (the real known_hosts is never read there)
        public bool Trusted { get { return S.SshReady && (TrustOverride ?? KnownHosts.Has(Paths.KnownHosts, S.Host.Trim(), S.Port)); } }

        public ProcResult Exec(string remote, int timeoutMs)
        {
            var why = Allow.Check(remote, Allow.Context(S));
            if (why != null) return new ProcResult { Refused = true, Err = "Refused by Hallow NAS's allow-list: " + why };
            var p = SetupProblem(); if (p != null) return new ProcResult { Refused = true, Err = p };
            var args = Opts(false); args.Add(Dest); args.Add(remote);
            return R.Run(Exe("ssh.exe"), args, timeoutMs);
        }
        // scp: local files / folders into a folder on the NAS (or one file to one remote name); the target is checked like a command
        public ProcResult Upload(IList<string> local, string remoteTarget, bool recursive, int timeoutMs)
        {
            var why = Allow.CheckUpload(remoteTarget, Allow.Context(S));
            if (why != null) return new ProcResult { Refused = true, Err = "Refused by Hallow NAS's allow-list: " + why };
            foreach (var f in local) if (Allow.Protected(Path.GetFileName(f.TrimEnd('\\', '/')))) return new ProcResult { Refused = true, Err = "Refused: " + Path.GetFileName(f) + " is never copied to the NAS." };
            var p = SetupProblem(); if (p != null) return new ProcResult { Refused = true, Err = p };
            var args = Opts(true); if (recursive) args.Insert(0, "-r"); args.Insert(0, "-p");
            args.AddRange(local); args.Add(Dest + ":" + remoteTarget);
            return R.Run(Exe("scp.exe"), args, timeoutMs);
        }

        // ssh's own words -> what went wrong, in Hallow's words
        public static SshTrouble Classify(ProcResult r)
        {
            if (r == null) return SshTrouble.Failed;
            if (r.Refused) return SshTrouble.Refused;
            if (r.Ok) return SshTrouble.None;
            var t = r.All;
            if (t.Contains("REMOTE HOST IDENTIFICATION HAS CHANGED") || t.Contains("Host key for") && t.Contains("has changed")) return SshTrouble.Changed;
            if (t.Contains("Host key verification failed") || t.Contains("No ED25519 host key is known") || t.Contains("No RSA host key is known") || t.Contains("No ECDSA host key is known")) return SshTrouble.Unknown;
            if (t.Contains("Permission denied (publickey") || t.Contains("Permission denied (")) return SshTrouble.KeyRefused;
            if (t.Contains("Load key") || t.Contains("No such file or directory") && t.Contains("Warning: Identity file")) return SshTrouble.KeyMissing;
            if (r.TimedOut || t.Contains("Connection timed out") || t.Contains("Connection refused") || t.Contains("Could not resolve hostname") || t.Contains("No route to host") || t.Contains("Network is unreachable")) return SshTrouble.Unreachable;
            if (t.Contains("OpenSSH Client isn't installed") || t.Contains("OpenSSH client isn't installed")) return SshTrouble.NoClient;
            if (r.Exit == 255) return SshTrouble.Unreachable;
            return SshTrouble.Failed;
        }
        public static string Explain(SshTrouble t, int port)
        {
            switch (t)
            {
                case SshTrouble.Unknown: return "Hallow NAS hasn't trusted this NAS's fingerprint yet. Use Connect in Settings > Connection to compare and trust it.";
                case SshTrouble.Changed: return "The NAS's SSH fingerprint is different from the one you trusted. Hallow NAS stopped and changed nothing. If you reinstalled UGOS or reset SSH, compare the new fingerprint and use Forget in Settings > Connection; otherwise someone may be pretending to be your NAS.";
                case SshTrouble.KeyRefused: return "The NAS didn't accept the key. Add the key's .pub line to ~/.ssh/authorized_keys on the NAS (README: Setting up a key). If the key has a passphrase, ssh can't use it here - Hallow NAS never asks for one.";
                case SshTrouble.KeyMissing: return "ssh couldn't read the key file. Pick the private key (not the .pub) in Settings > Connection.";
                case SshTrouble.Unreachable: return "The NAS didn't answer on port " + port + ". Is it on, on this network, with SSH turned on in UGOS (Control Panel > Terminal)?";
                case SshTrouble.NoClient: return "Windows' OpenSSH client isn't installed: Settings > System > Optional features > OpenSSH Client.";
                case SshTrouble.NotSetUp: return "SSH isn't set up yet.";
                default: return null;
            }
        }
    }
}
