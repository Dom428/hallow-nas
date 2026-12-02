// Hallow NAS - the Hallow backups that live on the NAS (Keys / Financials off-PC backups, the Photos NAS copy, Vault's family backup),
// from the folders you point it at. Only the file system's own numbers are read - each file's size and last write time, the way
// Explorer lists them. No file is ever opened, so nothing inside a backup is read.
// Also the free space of the optional SMB share (when SSH isn't set up) - Windows' own numbers for that share.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace HallowNAS
{
    public class BackupState
    {
        public BackupDef Def; public bool Set, Found; public long Bytes; public int Files; public DateTime? Newest; public string Problem; public bool Partial;
        public bool Stale(int days, DateTime now) { return Found && (!Newest.HasValue || (now - Newest.Value).TotalDays > days); }
    }

    public static class Backups
    {
        public static int MaxFiles = 200000; public static int MaxMs = 20000;
        public static BackupState Scan(BackupDef d)
        {
            var b = new BackupState { Def = d, Set = !string.IsNullOrWhiteSpace(d.Path) };
            if (!b.Set) return b;
            try
            {
                if (!Directory.Exists(d.Path)) { b.Problem = "Not found - is the NAS on and the share reachable?"; return b; }
                b.Found = true;
                var sw = Stopwatch.StartNew(); DateTime newest = DateTime.MinValue;
                var stack = new Stack<DirectoryInfo>(); stack.Push(new DirectoryInfo(d.Path));
                while (stack.Count > 0)
                {
                    var dir = stack.Pop();
                    FileSystemInfo[] items; try { items = dir.GetFileSystemInfos(); } catch { b.Partial = true; continue; }
                    foreach (var i in items)
                    {
                        var di = i as DirectoryInfo;
                        if (di != null) { if ((di.Attributes & FileAttributes.ReparsePoint) == 0) stack.Push(di); continue; }
                        var fi = (FileInfo)i; b.Files++; b.Bytes += fi.Length;
                        if (fi.LastWriteTime > newest) newest = fi.LastWriteTime;
                    }
                    if (b.Files > MaxFiles || sw.ElapsedMilliseconds > MaxMs) { b.Partial = true; break; }
                }
                if (b.Files > 0) b.Newest = newest;
            }
            catch (Exception e) { b.Problem = Crash.NoPaths(e.Message); }
            return b;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool GetDiskFreeSpaceEx(string dir, out ulong freeToCaller, out ulong total, out ulong totalFree);
        // the SMB share's size and free space (read only)
        public static VolumeInfo Share(string path)
        {
            try
            {
                ulong free, total, tfree;
                if (string.IsNullOrWhiteSpace(path) || !GetDiskFreeSpaceEx(path.TrimEnd('\\') + "\\", out free, out total, out tfree) || total == 0) return null;
                return new VolumeInfo { Name = "Shared folder", Mount = "", SizeKb = (long)(total / 1024), FreeKb = (long)(tfree / 1024), UsedKb = (long)((total - tfree) / 1024) };
            }
            catch { return null; }
        }
    }
}
