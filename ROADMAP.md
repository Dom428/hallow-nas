# Hallow NAS - roadmap

## 1.1 (this version)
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
- Hallow NAS for Android 1.0 (com.hallow.nas) on the agent's API; its Hub status provider and catalog entry
- The agent's own release zip on GitHub (today it comes inside HallowNAS.exe)
- Drive health inside the agent without a host task (UGOS may never allow it)
- Hallow Hub card (see README: Notes for a Hallow Hub card) and Hallow Setup / Updates listing
- Remove old .hallow-nas backups from the app (today: by hand in UGOS's File Manager)
- Hallow Places: an `android-app` bind mount + APP_DIR like the Assist relay, so its phone-app folder is writable without root
- More Hallow services as they move to the NAS
