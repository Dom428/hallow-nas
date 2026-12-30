HALLOW NAS 1.6 - your NAS's health and the Hallow services on it

WHAT'S NEW IN 1.6
- A new look: neutral black or clean white, rounder corners, the pages as icons in a slim bar on the left (hover for the name).

WHAT'S NEW IN 1.5
- Switches, tabs and option buttons work for screen readers and other accessibility tools (before, they only looked switched: nothing was saved).

WHAT'S NEW IN 1.4
- HALLOW PLACES' PHONE-APP FOLDER next to its docker-compose.yml (android-app, like the Assist relay's): Services > Set up
  android-app moves Hallow Places for Android's update folder out of Places' root-owned data volume, so "Update the NAS folder" no
  longer needs root. It fills the folder (from your published copy, or copied once from the old folder), writes a small
  docker-compose.override.yml (Places' updates leave it alone), restarts Places and checks /app/latest.json before switching.
  The old folder is left as it was; if the check fails everything goes back. An override of your own is never changed.
- No agent update and no Hallow Places update needed.

WHAT'S NEW IN 1.3
- DRIVE TEMPERATURE: a graph on the Overview with one line per drive and a dashed line at 60 °C (where the drive list says "hot").
- SERVICE RESPONSE: a graph on Services with how fast each Hallow service answers, and a gap where it was down.
- Both over 24 hours or 7 days. The history stays on this PC (graphs.json in the settings folder, 7 days) and holds no address,
  account, key, password or serial number. "Not enough history yet" until Hallow NAS has looked at the NAS twice.

WHAT'S NEW IN 1.2.1
- Fixed: closing the window could make the app crash and leave a crash report instead of quitting.

WHAT'S NEW IN 1.2  (needs the Hallow NAS agent 1.1 - Phone access > Update the agent to 1.1)
- GRAPHS: CPU, memory, network and each container's CPU / memory over 24 hours or 7 days, kept on the NAS by the agent.
- STORAGE: each volume and shared folder - used, free, how fast it grows and "full around <date>"; the warning threshold, shared
  with your phones. OLD UPDATE COPIES: the backups earlier updates left on the NAS, with their sizes - you choose which to delete,
  it asks first, and the copy kept for Roll back is never offered.
- ALERTS: now and the last 7 days, with Acknowledge and Mute (an hour, a day, a week or until unmuted - one alert or all of its
  kind). Muted alerts are never notified. New: disk full soon, agent not answering.
- DOCKER: the live log of a container, with search, Copy and Restart (asks first).

WHAT'S NEW IN 1.1
- PHONE ACCESS: installs and updates the Hallow NAS agent on your NAS (a small container that Hallow NAS for Android talks to - same
  SSH path, a dialog that lists every change, a health check and Roll back; your .env is never overwritten), gives you a one-time
  pairing code for the phone app, lists the paired phones, and shows how to reach it from anywhere through your Cloudflare Tunnel.
- DOCKER: every container on the NAS with its log, and start / stop / restart / image update / roll back - each asked first, never for
  the protected ones. Container actions stay off on the agent until you turn them on in its .env (it is read-only by default).
- The agent's alerts (a container stopped unexpectedly or unhealthy, a newer image) show on the Overview.

WHAT'S NEW IN 1.0
- First release: storage, drive health, CPU / memory / temperature / uptime and Docker containers at a glance; the Hallow services
  (Hallow Places, the Hallow Assist relay) with their health, version and one-click updates and rollbacks; the phone-app update
  folders; the Hallow backups on the NAS; quiet tray alerts.

HOW TO INSTALL
1. Right-click the zip > Properties > tick "Unblock" > OK
2. Right-click the zip > Extract All
3. Double-click INSTALL.bat (no admin needed)

SETTING IT UP (UGREEN NAS, UGOS Pro)
1. In UGOS: Control Panel > Terminal > turn on SSH.
2. On this PC, in Windows Terminal:  ssh-keygen -t ed25519 -f %USERPROFILE%\.ssh\hallow_nas   (Enter twice: no passphrase)
3. Put hallow_nas.pub into ~/.ssh/authorized_keys of your NAS account (the README on GitHub has the exact command; you type your
   NAS password there yourself, once).
4. Start Hallow NAS: the NAS address, your account and the key file, then Connect. Compare the fingerprint it shows, then trust it.
Hallow NAS never asks for, types or stores a password.

WHAT IT DOES
- OVERVIEW: what needs a look (a drive's health, a volume over 90% full, a Hallow service down, an update available), storage per
  volume, drive health (smartctl, only through "sudo -n" - otherwise it tells you where UGOS shows it), CPU, memory, temperature,
  uptime, and every Docker container with the Hallow ones first.
- SERVICES: each Hallow service's container, health page and version against its latest release. UPDATE (only when you click,
  after a dialog that lists every change): downloads the release, checks its SHA-256, keeps the current version as a backup on the
  NAS, puts the new one in place, rebuilds it with Docker and checks it answers. If anything fails you see the log and can ROLL BACK
  with one click. Your .env files and data are never touched.
- PHONE APPS: copies the newest Hallow Places / Hallow Assist for Android update from your published folder on this PC to the NAS
  (the APK first, then latest.json), keeping only the newest APK there.
- BACKUPS: when each Hallow backup on the NAS was last written and how big it is - nothing inside is read.
- DOCKER (1.1): every container - state, health, image, log; start / stop / restart / image update / roll back through the agent,
  each asked first. Protected containers (the agent itself, cloudflared and any you add) are never touched.
- PHONE ACCESS (1.1): install / update the Hallow NAS agent, a pairing code for Hallow NAS for Android, the paired phones (Remove
  asks first), the Cloudflare Tunnel steps. No passwords: each phone signs its requests with its own key.
- TRAY (optional, off by default): checks every 15 minutes and tells you quietly about anything new - never during a game.

SAFE BY DESIGN
- Uses only Windows' own ssh / scp with your key. Every command it sends is checked against a short allow-list first: no
  "rm -rf" (except exactly one old update copy you chose), nothing outside the service folders you set, never your .env or data.
  Nothing on the NAS is deleted except an older phone-app APK and the old update copies you choose, and the dialog says so first.

PRIVACY
Everything stays on this PC. Other Hallow apps only see counts and states - never your NAS's address, account or folders.

UNINSTALL
Windows Settings > Apps > Hallow NAS > Uninstall. Nothing on the NAS changes.

Icons: Font Awesome Free by Fonticons, Inc. (CC BY 4.0) - see FontAwesome-LICENSE.txt.
