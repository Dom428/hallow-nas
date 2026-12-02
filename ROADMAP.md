# Hallow NAS - roadmap

## 1.0 (this version)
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
- Hallow Hub card (see README: Notes for a Hallow Hub card) and Hallow Setup / Updates listing
- Remove old .hallow-nas backups from the app (today: by hand in UGOS's File Manager)
- Hallow Places: an `android-app` bind mount + APP_DIR like the Assist relay, so its phone-app folder is writable without root
- More Hallow services as they move to the NAS
