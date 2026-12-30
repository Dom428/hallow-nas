# Hallow NAS - roadmap

## 1.6 (this version)
- A new look (the family's Graphite): neutral black or clean white, rounder corners, the pages as icons in a slim bar on the left with
  Settings at the bottom (`Rail.cs`), no lines or filled bars; the accent only on the main button and what needs you. No feature changed

## 1.5
- Switches, tabs and option buttons work for screen readers and other accessibility tools (`Switches.cs`)

## 1.4 - with the Hallow NAS agent 1.1 (unchanged) and Hallow Places as it is (no Places change)
- Hallow Places' phone-app folder next to its docker-compose.yml (src\Places14.cs): `<Places folder>/android-app`, mounted read-only at
  /app-updates with APP_DIR=/app-updates through a docker-compose.override.yml Hallow NAS writes (Places' server.js already reads
  APP_DIR; its compose file doesn't pass it on, the override does). Places updates (Hallow NAS's and deploy-nas.mjs) never touch it
- Set up android-app (Services, its dialog first): android-app filled from the published copy (size + SHA-256) or copied once from
  the old folder (cp, APK first, latest.json last; none at all = refused), the override through .hallow-nas/incoming-<time>/, docker
  compose up -d --build, /healthz and /app/latest.json must answer the new folder's version, then Settings switch (OldAppFolder kept,
  the old folder left as it was). A failed check: the override aside into .hallow-nas/undone-<time>, Places restarted on the old
  folder. An override of the user's own: never changed, the lines shown to add by hand ("lines" = counts as set up)
- The status line under Hallow Places for Android: where Places reads its phone app from, the version it serves at /app/latest.json,
  the old folder kept; Set up android-app / Use android-app; Settings' hint (no Find it once android-app is in use)
- Allow-list: android-app is a phone-app folder; cat of a service folder's docker-compose.override.yml; cp of latest.json / one APK from
  one phone-app folder onto another's .hallow-upload-<same name>; tests\Tests14.cs (the stand-in plays Places' APP_DIR), mount14-* snaps

## Not verified yet (1.4, needs the real NAS)
- UGOS's Docker Compose reading docker-compose.override.yml from the Docker app's project folder (the app may run compose with an
  explicit -f; Hallow NAS runs plain `docker compose up -d --build` in the folder, which reads it), the node user (uid 1000) reading
  files the SSH account made, whether the admin account can read the root-owned data volume at all (cp fallback), the real
  /app/latest.json answer through the home network

## 1.3 - with the Hallow NAS agent 1.1 (unchanged)
- This PC's own history (src\History13.cs) in %APPDATA%\HallowNAS\graphs.json: each drive's temperature (smartctl over SSH, else the
  agent's drives; by its name - sata1, nvme0 - never a by-id path, model or serial number) and each installed Hallow service's
  /healthz response time in ms, or -1 when it was down. One sample per 5 minutes per series at most, 7 days, 2100 samples and 24
  series per kind; written atomically (.tmp, then File.Replace); nothing in --snap; a broken or hand-edited file is cleaned or
  started again. No address, account, key, password or token in it (a test checks)
- Drive temperature graph on the Overview under Drives (the 1.2 line chart, one line per drive, the dashed warning line at 60 °C =
  DriveInfo2.HotC, the drive list's own "hot"); Service response graph on Services under the services (one line per service, gaps
  where it was down, "down in N checks"); a 24 hours (5-minute steps) / 7 days (hourly) switch for both; samples up to 65 minutes
  apart (24 h) or 3 hours (7 days) joined, longer pauses a gap; "Not enough history yet" until a series has 2 samples
- --snap: four made-up days of checks (src\Demo13.cs), graphs13-* snapshots; tests\Tests13.cs

## Not verified yet (1.3, needs the real NAS)
- Real drive names from UGOS's smartctl --scan (the stand-ins say /dev/sata1, /dev/nvme0), real response times of Places and the
  Assist relay over the home network, the graphs with a screen reader

## 1.2 - with the Hallow NAS agent 1.1
- Agent 1.1: history ring buffers (24 h of 5-minute and 7 days of 1-hour averages: host CPU / memory / network, each running
  container's CPU / memory) in data/history.json; storage points every 3 hours for 60 days with a straight-line growth trend,
  "full around" / "threshold around" and SOON_DAYS alerts; optional shared folders (FOLDERS, measured every FOLDER_HOURS, capped);
  the warning threshold in data/settings.json (GET / PUT /api/settings); the alerts centre (history with keys for 30 days,
  acknowledge, mute an alert or a kind for 1 h - 366 days or until unmuted, unmute); Hallow service update alerts; logs with
  timestamps and since; features in /api/status
- Graphs page (24 h / 7 days, CPU, memory, network, the busiest containers, a table of every container, text summaries)
- Storage page (volumes and folders with trend, chart and "full around", the shared threshold, an SSH-only fallback) and Old update
  copies (ls / du over SSH, chosen with checkboxes, a red dialog listing each, rm -rf only of exactly
  <service>/.hallow-nas/<backup|undone|incoming>-<stamp>, never the Roll back copy, never through a link)
- Alerts page (now, muted, the last 7 days; Acknowledge / Acknowledge all / Mute menu / Unmute - on the agent for its alerts, in
  %APPDATA%HallowNASalerts.json for the PC's own), new PC alerts: agent unreachable, a newer agent; muted alerts never notified
- Docker: the live log (polls since the newest line every 3 s, search, match count, Copy, Restart with its dialog)
- status.json: alertsNew, alertsMuted, storageFullSoon, fullSoonDays; pipe / menu: graphs, storage, alerts
- The agent's own release zip (HallowNAS-agent-1.1.zip on the GitHub release, toolsagent-zip.ps1)
- Cross tests: the PC app against the real agent 1.1 on 127.0.0.1 (agent	estpc-harness.mjs)
- Hallow NAS for Android 1.1 (its own repo): graphs, storage, alerts centre with notifications through its check-in, live logs

## Not verified yet (1.2, needs the real NAS)
- The agent 1.1's /proc/1/net/dev inside UGOS's container (which interfaces UGOS names; bonds / bridges), Docker's one-shot stats
  on UGOS (memory.stat field names on its cgroup version), how long a FOLDERS measurement takes on a real photo library
- Real Docker's `since` with fractional seconds and `timestamps=1` (tested against the agent's fake Docker only)
- rm -rf / du -sk of real .hallow-nas copies with Windows' real ssh (tested on the made-up NAS of the stand-ins)
- Hallow Hub showing alertsNew / storageFullSoon (Hub's own card), tray notifications by hand, the charts with a screen reader

## 1.1
- The Hallow NAS agent 1.0 (agent\, Node standard library only, in Docker on the NAS, port 8095): pairing with a one-time 8-digit code,
  ECDSA P-256 signed requests with a replay cache and a 60 s window, rate limits, /api/status (host, volumes, drives, containers,
  Hallow services, backups, alerts), container logs with secrets masked, /api/events long-poll (7 days), container actions refused
  unless ALLOW_ACTIONS=true (and always for the agent itself and the protected list), image check / update / roll back for
  compose-managed containers, every action logged; the PC app's admin calls HMAC-signed with a token only that PC holds
- Phone access: install / update / roll back the agent over SSH (allow-list, .env never overwritten, health check), the admin key
  (DPAPI on this PC, config/admin-token on the NAS, Make a new admin key), pairing codes (from the agent, or its log over SSH), the
  paired phones and Remove, Cloudflare Tunnel steps
- Docker page: every container (from the agent, or docker ps over SSH read only), Logs, the ⋯ menu (start / stop / restart / check /
  update / roll back), each asked first; the protected list kept in the agent
- The agent's alerts on the Overview (containers, image updates; volumes / drives / services only without SSH), Settings > Alerts
  switch for containers; status.json: agent, agentVersion, agentKeyOk, phones, containerActions; pipe: open docker / phone

## Not verified yet (1.1, needs the real NAS)
- The agent in UGOS's Docker: the socket's permissions for a root container, /host/proc and /host/sys as UGOS mounts them, which
  sensors and /sys/block entries exist, host.docker.internal:host-gateway, statfs of /data for volume1
- The real Docker Engine API answers for /distribution (registry auth, rate limits), pull, recreate and roll back of a real container;
  multi-network containers
- The tunnel route nas.<domain> -> :8095, and the phone app (Hallow NAS for Android) against the real agent
- The agent's install and update with Windows' real ssh / scp, and DPAPI with the user's real profile

## 1.0
- Connection: Windows' own OpenSSH client with an SSH key (BatchMode, no password ever), the NAS's fingerprint shown and trusted
  once (ssh-keyscan + Hallow NAS's own known_hosts, StrictHostKeyChecking=yes), Setup page with the UGOS steps; optional SMB share
  for read-only storage numbers and file-copy phone-app folders
- Overview: storage per volume (df), drive health (smartctl via sudo -n only, or "drive health needs ..." with UGOS's own place),
  CPU / memory / temperature / uptime, docker ps with the Hallow containers first, what needs a look
- Services: container + /healthz (home network and public address) + version vs the latest GitHub release (the service's own
  package.json at the tag); Update (release zip, SHA-256 checked, server folder into .hallow-nas/incoming, previous version into
  .hallow-nas/backup, docker compose up -d --build, health check, logs tail on failure), one-click Roll back, Show log
- Phone-app update folders (Places' app folder in its data volume, Assist's android-app): from the OneDrive published copies,
  size + SHA-256 checked, APK then latest.json, only the newest APK kept
- Backups: Keys / Financials off-PC backups, Photos NAS copy, Vault family backup - newest write time and size only
- Alerts in tray mode: drive health, volume over 90%, service down, update available - once each, never during a game
- Allow-list for every remote command; .env / deploy.env / data never copied, moved or overwritten; nothing deleted on the NAS
  except older phone-app APKs (said in the dialog)
- Family pipe (ping / status / check / open / menu / invoke / quit), status.json (counts only), theme.json light / dark + accent,
  crash reports, its own updates from GitHub, --snap, tests with a stand-in ssh / scp and HTTP

## Not verified yet (needs the real NAS)
- Against a real UGREEN NAS: UGOS Pro's exact `df` / `docker ps` / `smartctl` output and paths, whether its admin accounts need
  sudo for docker, writing into Places' Docker volume (root-owned), Windows' real ssh / scp with a real key
- The real release zips of hallow-places / hallow-assist (Hallow NAS looks for the folder with docker-compose.yml + Dockerfile)
- The `Dom428/hallow-nas` repo for Hallow NAS's own updates doesn't exist yet - its update check finds nothing until it does
- Tray notifications and the Settings pickers by hand

## Next
- Drive health inside the agent without a host task (UGOS may never allow it)
- ~~Hallow Hub card~~ - done (Hub 2.42 card; Setup lists NAS)
- ~~Hallow Places: an `android-app` bind mount + APP_DIR like the Assist relay, so its phone-app folder is writable without root~~ -
  done in 1.4 (through docker-compose.override.yml; Places could later ship the same lines commented out in its compose file)
- More Hallow services as they move to the NAS
