// Hallow NAS - what needs a look: a drive's health, a volume over 90% full, a Hallow service down, an update available (a service or a
// phone-app folder), a backup that hasn't been written for a while. The dashboard lists them all; the tray tells you once about each
// new one (quiet, one balloon, never while a game runs - it waits until the game ends), for the kinds switched on in Settings > Alerts.
using System;
using System.Collections.Generic;
using System.Linq;

namespace HallowNAS
{
    // a Hallow service as seen now: its container (docker ps), its health endpoint(s), its latest release, its phone-app folder
    public class ServiceState
    {
        public ServiceDef Def; public ContainerInfo Container; public HealthResult Local, Public; public ReleaseInfo Latest; public PhoneState Phone;
        public MountState Mount;   // 1.4: the service's own phone-app folder (android-app, Places14.cs) - null when it has none or SSH isn't there
        public bool DockerKnown;   // docker ps answered, so "no container" really means none
        public Version Running { get { return Parse.Ver(Local != null && Local.Ok ? Local.Version : Public != null && Public.Ok ? Public.Version : null); } }
        public bool HealthChecked { get { return Local != null || Public != null; } }
        public bool HealthOk { get { return Local != null && Local.Ok || Public != null && Public.Ok; } }
        public bool Installed { get { return Container != null || HealthOk; } }
        public bool Down { get { return Installed && (Container != null && (!Container.Running || Container.Health == "unhealthy") || HealthChecked && !HealthOk); } }
        public bool UpdateAvailable { get { return Latest != null && Latest.Service != null && Latest.Zip != null && Running != null && Latest.Service > Running; } }
        public string DownWhy
        {
            get
            {
                if (Container != null && !Container.Running) return "its container is " + Container.State;
                if (Container != null && Container.Health == "unhealthy") return "Docker says it's unhealthy";
                return "it doesn't answer at " + Def.HealthPath;
            }
        }
    }

    public class Alert { public string Key, Kind, Text; public bool Red, Notify = true; public string Level, AckBy; public DateTime? AckAt, Since; public bool Muted; public long? AgentKey; public string AgentId, AgentKind; }   // 1.2: the alerts centre adds Level .. AgentKey

    public static class Alerts
    {
        public static List<Alert> From(NasSettings s, Probe p, List<DriveInfo2> drives, List<ServiceState> services, List<BackupState> backups, DateTime now)
        {
            var l = new List<Alert>();
            foreach (var d in drives ?? new List<DriveInfo2>())
                if (d.Warning) l.Add(new Alert { Key = "drive:" + d.Device + ":" + (d.Failed ? "f" : "w"), Kind = "drive", Red = true, Text = "Drive " + DriveName(d) + ": " + string.Join(", ", d.Problems) + "." });
            if (p != null)
                foreach (var v in p.Volumes)
                    if (v.Percent >= s.FullPercent) l.Add(new Alert { Key = "full:" + v.Name, Kind = "full", Red = v.Percent >= 97, Text = v.Name + " is " + Math.Floor(v.Percent) + "% full (" + Fmt.Size(v.FreeKb * 1024) + " free)." });
            foreach (var x in services ?? new List<ServiceState>())
            {
                if (x.Down) l.Add(new Alert { Key = "down:" + x.Def.Key, Kind = "down", Red = true, Text = x.Def.Name + " is down - " + x.DownWhy + "." });
                if (x.UpdateAvailable) l.Add(new Alert { Key = "update:" + x.Def.Key + ":" + Parse.Show(x.Latest.Service), Kind = "update", Text = x.Def.Name + " " + Parse.Show(x.Latest.Service) + " is available (the NAS runs " + Parse.Show(x.Running) + ")." });
                if (x.Phone != null && x.Phone.Newer) l.Add(new Alert { Key = "phone:" + x.Def.Key + ":" + x.Phone.Local.Version, Kind = "update", Text = x.Def.AppName + " " + x.Phone.Local.Version + " is published, the NAS has " + (x.Phone.NasVersion ?? "none") + "." });
            }
            foreach (var b in backups ?? new List<BackupState>())
                if (b.Stale(s.BackupStaleDays, now)) l.Add(new Alert { Key = "backup:" + b.Def.Name, Kind = "backup", Notify = false, Text = b.Def.Name + " hasn't been written for " + (b.Newest.HasValue ? Fmt.Ago(b.Newest.Value, now) : "a while") + "." });
            return l;
        }
        // 1.1: the Hallow NAS agent's alerts join these: containers (unhealthy / stopped unexpectedly) and image updates always; volumes,
        // drives and Hallow services only when SSH gave no reading of its own (else they'd be told twice); backups only when no backup
        // folder is set here
        public static List<Alert> FromAgent(NasSettings s, AgentReading a, bool sshReached, List<Alert> have)
        {
            var l = new List<Alert>();
            if (a == null || a.Status == null || a.Status.Alerts == null) return l;
            bool ownBackups = s.Backups.Any(b => !string.IsNullOrWhiteSpace(b.Path));
            foreach (var x in a.Status.Alerts)
            {
                if (x == null || string.IsNullOrEmpty(x.Id) || string.IsNullOrEmpty(x.Text)) continue;
                string kind;
                switch (x.Kind)
                {
                    case "container": kind = "container"; break;
                    case "update": kind = x.Id.StartsWith("update:service:") ? null : "image"; break;   // 1.2: Hallow service updates: Hallow NAS has its own
                    case "storage": kind = "full"; break;                                                    // 1.2: full soon at the growth rate (agent 1.1)
                    case "volume": kind = sshReached ? null : "full"; break;
                    case "drive": kind = sshReached ? null : "drive"; break;
                    case "service": kind = sshReached ? null : "down"; break;
                    case "backup": kind = ownBackups ? null : "backup"; break;
                    default: kind = null; break;
                }
                if (kind == null || have.Any(h => h.Key == "agent:" + x.Id)) continue;
                var parts = x.Id.Split(':');   // a Hallow service's container that Hallow NAS already says is down: told once
                if (kind == "container" && parts.Length > 1 && s.Services.Any(sv => sv.Container == parts[1] && have.Any(h => h.Key == "down:" + sv.Key))) continue;
                DateTime ackAt = DateTime.MinValue; var acked = x.Ack != null && DateTime.TryParse(x.Ack.At ?? "", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out ackAt);
                DateTime since; var hasSince = DateTime.TryParse(x.Since ?? "", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out since);
                l.Add(new Alert { Key = "agent:" + x.Id, Kind = kind, Red = x.Level == "critical", Notify = kind != "backup" && !x.Muted, Text = x.Text, Level = x.Level, Muted = x.Muted, AgentKey = x.Key, AgentId = x.Id, AgentKind = x.Kind,
                    AckAt = acked ? ackAt : (DateTime?)null, AckBy = acked ? x.Ack.By : null, Since = hasSince ? since : (DateTime?)null });   // 1.2: ack / mute from the agent
            }
            return l;
        }
        public static string DriveName(DriveInfo2 d) { return string.IsNullOrEmpty(d.Model) ? d.Device.Replace("/dev/", "") : d.Model + " (" + d.Device.Replace("/dev/", "") + ")"; }
        public static bool KindOn(NasSettings s, string kind)
        {
            switch (kind) { case "drive": return s.AlertDrives; case "full": return s.AlertFull; case "down": return s.AlertDown; case "update": case "image": return s.AlertUpdates; case "container": return s.AlertContainers; case "agent": return s.AlertDown; }
            return false;
        }
        // the tray text for alerts that weren't announced yet (null = nothing new). While a game runs nothing is said and nothing is
        // marked as said, so it comes after the game.
        public static string Notice(NasSettings s, List<Alert> now, bool game)
        {
            var on = now.Where(a => a.Notify && KindOn(s, a.Kind)).ToList();
            var said = new HashSet<string>((s.LastAlertKeys ?? "").Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries));
            var fresh = on.Where(a => !said.Contains(a.Key)).ToList();
            if (game) return null;
            var keys = string.Join("\n", on.Select(a => a.Key).OrderBy(k => k, StringComparer.Ordinal));
            if (keys != (s.LastAlertKeys ?? "")) { s.LastAlertKeys = keys; s.Save(); }
            if (fresh.Count == 0) return null;
            var first = fresh.OrderByDescending(a => a.Red).First().Text;
            return fresh.Count == 1 ? first : fresh.Count + " things on your NAS need a look. " + first;
        }
    }
}
