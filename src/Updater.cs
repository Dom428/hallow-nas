// Hallow NAS - GitHub releases: Hallow NAS's own updates (asks first, checks the download's SHA-256 before installing - the family's
// updater), and the same release reading for the Hallow services on the NAS (Services.cs). No sign-in, no tokens: the public API only.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;

namespace HallowNAS
{
    [DataContract] public class GhAsset
    {
        [DataMember(Name = "name")] public string Name;
        [DataMember(Name = "browser_download_url")] public string Url;
        [DataMember(Name = "digest")] public string Digest;   // "sha256:..."
        [DataMember(Name = "size")] public long Size;
    }
    [DataContract] public class GhRelease
    {
        [DataMember(Name = "tag_name")] public string Tag;
        [DataMember(Name = "body")] public string Notes;
        [DataMember(Name = "assets")] public GhAsset[] Assets;
        public Version Version { get { Version v; return Version.TryParse((Tag ?? "").TrimStart('v', 'V'), out v) ? v : new Version(0, 0); } }
        public GhAsset Zip { get { return Assets == null ? null : Assets.FirstOrDefault(a => a.Name != null && a.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)); } }
        public static GhRelease FromJson(string json)
        {
            try { using (var ms = new MemoryStream(Encoding.UTF8.GetBytes(json ?? ""))) return (GhRelease)new DataContractJsonSerializer(typeof(GhRelease)).ReadObject(ms); }
            catch { return null; }
        }
    }

    // HTTP for health checks, release pages and downloads. Test mode: only this PC (127.0.0.1 / localhost - the tests' stand-ins).
    public interface IHttp
    {
        string Get(string url, string accept, int timeoutMs, out int status);
        string Download(string url, string file);   // null = done, else why not
        // 1.1: any method with headers and a body (the Hallow NAS agent's signed admin API); the answer's text also for 4xx / 5xx
        string Send(string method, string url, IDictionary<string, string> headers, byte[] body, int timeoutMs, out int status);
    }
    public class RealHttp : IHttp
    {
        public static bool Permitted(string url, bool download)
        {
            Uri u; if (!Uri.TryCreate(url ?? "", UriKind.Absolute, out u)) return false;
            if (u.Scheme != "http" && u.Scheme != "https") return false;
            if (Paths.TestMode) return u.IsLoopback;
            if (!download) return true;   // health checks go to the addresses set in Settings, the release API to api.github.com
            var h = u.Host.ToLowerInvariant();
            return u.Scheme == "https" && (h == "github.com" || h == "api.github.com" || h.EndsWith(".githubusercontent.com") || h == "codeload.github.com");
        }
        static HttpWebRequest Req(string url, int timeoutMs)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var r = (HttpWebRequest)WebRequest.Create(url);
            r.UserAgent = "HallowNAS"; r.Timeout = timeoutMs; r.ReadWriteTimeout = timeoutMs; r.AllowAutoRedirect = true; r.Proxy = Paths.TestMode ? null : WebRequest.DefaultWebProxy;
            return r;
        }
        public string Get(string url, string accept, int timeoutMs, out int status)
        {
            status = 0;
            if (!Permitted(url, false)) { status = -2; return null; }
            try
            {
                var r = Req(url, timeoutMs); if (accept != null) r.Accept = accept;
                using (var resp = (HttpWebResponse)r.GetResponse()) using (var s = resp.GetResponseStream()) using (var rd = new StreamReader(s, Encoding.UTF8))
                { status = (int)resp.StatusCode; return rd.ReadToEnd(); }
            }
            catch (WebException e)
            {
                var hr = e.Response as HttpWebResponse; if (hr != null) { status = (int)hr.StatusCode; try { hr.Close(); } catch { } }
                else status = -1;
                return null;
            }
            catch { status = -1; return null; }
        }
        public string Send(string method, string url, IDictionary<string, string> headers, byte[] body, int timeoutMs, out int status)
        {
            status = 0;
            if (!Permitted(url, false)) { status = -2; return null; }
            try
            {
                var r = Req(url, timeoutMs); r.Method = method; r.AllowAutoRedirect = false; r.Accept = "application/json";
                if (headers != null) foreach (var h in headers) r.Headers[h.Key] = h.Value;
                if (body != null && body.Length > 0) { r.ContentType = "application/json"; r.ContentLength = body.Length; using (var w = r.GetRequestStream()) w.Write(body, 0, body.Length); }
                else if (method != "GET") r.ContentLength = 0;
                using (var resp = (HttpWebResponse)r.GetResponse()) using (var st = resp.GetResponseStream()) using (var rd = new StreamReader(st, Encoding.UTF8))
                { status = (int)resp.StatusCode; return rd.ReadToEnd(); }
            }
            catch (WebException e)
            {
                var hr = e.Response as HttpWebResponse;
                if (hr == null) { status = -1; return null; }
                status = (int)hr.StatusCode;
                try { using (var st = hr.GetResponseStream()) using (var rd = new StreamReader(st, Encoding.UTF8)) return rd.ReadToEnd(); } catch { return null; } finally { try { hr.Close(); } catch { } }
            }
            catch { status = -1; return null; }
        }
        public string Download(string url, string file)
        {
            if (!Permitted(url, true)) return "Downloads come only from GitHub.";
            try
            {
                var r = Req(url, 60000);
                using (var resp = r.GetResponse()) using (var s = resp.GetResponseStream()) using (var f = File.Create(file)) s.CopyTo(f);
                return null;
            }
            catch (Exception e) { return "The download didn't finish: " + Crash.NoPaths(e.Message); }
        }
    }

    public static class Updater
    {
        public const string Repo = "Dom428/hallow-nas";
        public static Version Current { get { return typeof(Updater).Assembly.GetName().Version; } }
        // the GitHub API; the tests point it at their own stand-in on this PC (test mode only)
        public static string Api
        {
            get
            {
                var t = Environment.GetEnvironmentVariable("HALLOW_NAS_TEST_GITHUB");
                if (Paths.TestMode) return string.IsNullOrEmpty(t) ? "http://127.0.0.1:9" : t.TrimEnd('/');
                return "https://api.github.com";
            }
        }
        public static GhRelease Latest(IHttp h, string repo)
        {
            int st; var json = h.Get(Api + "/repos/" + repo + "/releases/latest", "application/vnd.github+json", 15000, out st);
            return st == 200 ? GhRelease.FromJson(json) : null;
        }
        public static string Ver(Version v) { return v.Build > 0 ? v.ToString(3) : v.ToString(2); }
        public static bool IsNewer(GhRelease r) { return r != null && r.Zip != null && r.Version > new Version(Current.Major, Current.Minor, Math.Max(0, Current.Build)); }
        public static string Sha256(string file) { using (var f = File.OpenRead(file)) using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(f)).Replace("-", "").ToLowerInvariant(); }
        // a fresh folder each time (nothing is ever deleted recursively)
        public static string FreshDir(string what)
        {
            var d = Path.Combine(Paths.Work, what + "-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N").Substring(0, 6));
            Directory.CreateDirectory(d); return d;
        }
        // downloads a release zip and checks it against GitHub's SHA-256 (no checksum = not used). Returns the zip's path or null + why.
        public static string DownloadChecked(IHttp h, GhAsset a, string dir, out string error)
        {
            error = null;
            if (a == null) { error = "That release has no zip."; return null; }
            if (string.IsNullOrEmpty(a.Digest) || !a.Digest.StartsWith("sha256:")) { error = "The release page didn't give a checksum for the download, so it wasn't used."; return null; }
            var zip = Path.Combine(dir, "release.zip");
            var e = h.Download(a.Url, zip); if (e != null) { error = e; return null; }
            if (Sha256(zip) != a.Digest.Substring(7).ToLowerInvariant()) { error = "The download didn't match its published checksum, so it wasn't used."; try { File.Delete(zip); } catch { } return null; }
            return zip;
        }

        // Hallow NAS's own update: download, check, unpack, run its installer (which closes this copy and opens the new one)
        public static string Install(IHttp h, GhRelease r)
        {
            try
            {
                var dir = FreshDir("self-update"); string err;
                var zip = DownloadChecked(h, r.Zip, dir, out err); if (zip == null) return err;
                var x = Path.Combine(dir, "files"); ZipFile.ExtractToDirectory(zip, x);
                var script = Path.Combine(x, "Install.ps1");
                if (!File.Exists(script)) return "The update is missing its installer.";
                if (Paths.TestMode) return null;
                Process.Start(new ProcessStartInfo("powershell.exe", "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"" + script + "\"") { UseShellExecute = false, CreateNoWindow = true });
                return null;
            }
            catch (Exception e) { return "Update failed: " + Crash.NoPaths(e.Message); }
        }
    }
}
