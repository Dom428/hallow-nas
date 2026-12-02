// Hallow NAS - "is a game running?" (tray notifications wait until it ends), the same way Hallow Display / Mixer decide it: Windows says a full-screen app is in front
// (SHQueryUserNotificationState: busy / D3D full screen / presentation), or a program runs whose exe sits in a game library folder
// (Steam's libraries from libraryfolders.vdf, XboxGames, Epic, Riot, EA, Ubisoft, <drive>:\Games). Read only - nothing is changed.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace HallowNAS
{
    public interface IGameCheck { bool Running(); }

    public class RealGames : IGameCheck
    {
        [DllImport("shell32.dll")] static extern int SHQueryUserNotificationState(out int state);
        [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr OpenProcess(int access, bool inherit, int pid);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool QueryFullProcessImageName(IntPtr h, int flags, StringBuilder name, ref int size);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);

        readonly List<string> roots = new List<string>();
        readonly Dictionary<int, string> paths = new Dictionary<int, string>();
        DateTime rootsAt = DateTime.MinValue;
        static readonly HashSet<string> NotGames = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "steam", "steamwebhelper", "steamservice", "epicgameslauncher", "epicwebhelper", "riotclientservices", "riotclientux", "riotclientcrashhandler",
            "eadesktop", "eabackgroundservice", "upc", "ubisoftconnect", "uplaywebcore", "crashreportclient", "unrealcefsubprocess", "easyanticheat",
            "easyanticheat_eos", "beservice", "battleye", "vc_redist.x64", "vc_redist.x86", "dxsetup", "launcher", "gamebar", "gamebarftserver", "xboxpcapp" };

        public static bool FullscreenOn() { try { int st; if (SHQueryUserNotificationState(out st) != 0) return false; return st == 2 || st == 3 || st == 4; } catch { return false; } }

        public bool Running()
        {
            if (FullscreenOn()) return true;
            if ((DateTime.Now - rootsAt).TotalMinutes > 30) { FindRoots(); rootsAt = DateTime.Now; }
            if (roots.Count == 0) return false;
            var alive = new HashSet<int>(); bool game = false;
            foreach (var p in Process.GetProcesses())
            {
                try
                {
                    alive.Add(p.Id); if (game) continue;
                    var name = p.ProcessName; if (NotGames.Contains(name)) continue;
                    string path; if (!paths.TryGetValue(p.Id, out path)) { path = ExePath(p.Id); paths[p.Id] = path; }
                    if (path == null || path.IndexOf(@"\WindowsApps\Microsoft.", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                    if (roots.Any(r => path.StartsWith(r + "\\", StringComparison.OrdinalIgnoreCase))) game = true;
                }
                catch { }
                finally { p.Dispose(); }
            }
            foreach (var dead in paths.Keys.Where(k => !alive.Contains(k)).ToList()) paths.Remove(dead);
            return game;
        }
        static string ExePath(int pid)
        {
            var h = OpenProcess(0x1000, false, pid); if (h == IntPtr.Zero) return null;
            try { var sb = new StringBuilder(1024); int n = sb.Capacity; return QueryFullProcessImageName(h, 0, sb, ref n) ? sb.ToString(0, n) : null; }
            finally { CloseHandle(h); }
        }
        void FindRoots()
        {
            roots.Clear();
            try
            {
                var steam = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string;   // read only
                if (steam != null)
                {
                    steam = steam.Replace('/', '\\');
                    Add(Path.Combine(steam, @"steamapps\common"));
                    var vdf = Path.Combine(steam, @"steamapps\libraryfolders.vdf");
                    if (File.Exists(vdf)) foreach (Match m in Regex.Matches(File.ReadAllText(vdf), "\"path\"\\s+\"([^\"]+)\"", RegexOptions.IgnoreCase)) Add(Path.Combine(m.Groups[1].Value.Replace(@"\\", @"\"), @"steamapps\common"));
                }
            }
            catch { }
            try
            {
                foreach (var d in DriveInfo.GetDrives())
                {
                    if (d.DriveType != DriveType.Fixed) continue;
                    foreach (var sub in new[] { "XboxGames", @"Program Files\Epic Games", "Epic Games", "Riot Games", "Games", @"Program Files\EA Games", @"Program Files (x86)\Ubisoft\Ubisoft Game Launcher\games" })
                        Add(Path.Combine(d.RootDirectory.FullName, sub));
                }
            }
            catch { }
        }
        void Add(string p) { try { if (Directory.Exists(p) && !roots.Contains(p.TrimEnd('\\'), StringComparer.OrdinalIgnoreCase)) roots.Add(p.TrimEnd('\\')); } catch { } }
    }

    // tests and --snap
    public class FakeGames : IGameCheck { public bool On; public Func<bool> When; public bool Running() { return When != null ? When() : On; } }
}
