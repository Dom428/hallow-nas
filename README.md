# Hallow NAS

Your NAS's health and the Hallow services on it, in one window - and updating those services without copying files by hand.
It's part of the Hallow family: a normal window with an optional tray mode, light and dark looks with the Hallow accent, the family
pipe, `status.json` (counts and states only), crash reports that stay on this PC, and its own updates from GitHub that ask first.

Made for a UGREEN NAS (UGOS Pro), and works with any NAS or Linux box that has SSH, `df` and Docker.

## What's new in 1.6

- **A new look**: neutral black or clean white, rounder corners, the pages as icons in a slim bar on the left (hover for the name).
  Settings is at the bottom of the bar, and a small number on an icon says how many things need you there. Everything else works as before.

## What's new in 1.5

- **Switches, tabs and option buttons work for screen readers and other accessibility tools** (before, they only looked switched: nothing was saved).

## What's new in 1.4

Works with the Hallow NAS agent 1.1 as before (no agent update needed) and with Hallow Places as it is (no Places update needed).

- **Hallow Places' phone-app folder next to its `docker-compose.yml`**, like the Assist relay's `android-app`. Until now Places
  served Hallow Places for Android's updates from its data volume, which belongs to root on UGOS, so *Update the NAS folder* was
  often refused there. **Set up android-app** (Services > Phone-app update folders, after its dialog) gives it
  `/volume1/docker/hallow-places/android-app`: Hallow NAS fills it, writes a small `docker-compose.override.yml` next to
  `docker-compose.yml` that mounts it read-only and points Places' `APP_DIR` at it, restarts Places and checks that
  `/app/latest.json` answers from the new folder. Only then does it switch to it - and from then on every phone-app update goes there,
  no root needed. Phones keep the same address.
- **Moving an existing install**: the new folder gets the APK and `latest.json` from your published copy on this PC (size and SHA-256
  checked), or - without one - they are copied once from the old folder in the data volume. The old folder is **left exactly as it
  was** (Services says so); if the check fails, the override is moved aside into `.hallow-nas/undone-<time>` and Places restarts on
  its old folder. Nothing is deleted.
- An override of **your own** is never changed: Services says which lines to add by hand (see *Hallow Places' phone-app folder*).
- The Services page shows where Places reads its phone app from and which version it serves at `/app/latest.json`.

## What's new in 1.3

Works with the Hallow NAS agent 1.1 as before (no agent update needed).

- **Drive temperature** graph on the Overview, under Drives: one line per drive (by its name on the NAS - `sata1`, `nvme0`), with a
  dashed line at **60 °C**, where the drive list already says "hot". It comes from the temperatures Hallow NAS reads anyway
  (smartctl over SSH, or the agent's drives without it).
- **Service response** graph on Services: how long each Hallow service's `/healthz` took to answer, one line per service, with a gap
  where it was down (the legend says in how many checks).
- Both have a **24 hours / 7 days** switch (5-minute steps, or hourly), a legend with now / average / peak in words, and say
  "Not enough history yet" until there are two checks. Checks close together are joined into a line; a longer pause (this PC was
  off) is a gap.
- The history is kept **on this PC only**, in `%APPDATA%\HallowNAS\graphs.json`: 7 days, at most one sample per 5 minutes per drive or
  service, written safely (a `.tmp`, then replaced). It holds drive names, service keys, times and numbers - never an address, an
  account, a key, a password, a drive's model or serial number. Delete it any time to start the graphs again.

## What's new in 1.2.1

- **Fixed: a crash on quit.** Closing the window called Quit while WPF was still closing it, and Quit closed the window again ("Cannot ... Close ... while a Window is closing"). Quit now runs right after the close; a test closes the window the way the X does.

## What's new in 1.2

Needs the **Hallow NAS agent 1.1** (it comes inside the app - *Phone access > Update the agent to 1.1*; see "Updating the agent").

- **Graphs**: CPU, memory and network of the NAS, and each container's CPU and memory, over the last 24 hours (5-minute averages) or
  7 days (hourly) - kept on the NAS by the agent in a small ring buffer, so they're there even when this PC was off. Every chart has
  a legend with its numbers in words (now, average, peak) and a table of every container.
- **Storage**: each volume and, if you like, each shared folder (`FOLDERS` in the agent's `.env`): used, free, how fast it grows and
  **"full around <date>"** from the last 30 days, with a 30-day chart. The **warning threshold** (70-95%) is set here and shared with
  the agent and your phones. A volume that will be full within 30 days (`SOON_DAYS`) raises an alert.
- **Old update copies**: Storage lists the copies earlier updates and rollbacks left in each service's `.hallow-nas` folder
  (`backup-`, `undone-`, `incoming-<time>`) with their sizes. You choose which to delete; a red dialog lists each folder first.
  The copy kept for *Roll back* is never offered, and nothing else is ever deleted (the allow-list only accepts exactly those folders).
- **Alerts**: what needs a look now (with since when), the last 7 days, **Acknowledge** (seen - not "new" any more), **Mute** (this alert
  or every alert of its kind, for an hour / a day / a week / until unmuted) and Unmute. The agent's alerts are acknowledged and muted
  on the agent, so your phones agree; the PC's own ones (over SSH) on this PC. Muted alerts are never notified. New alerts: disk full
  soon, agent unreachable, a newer agent or Hallow service.
- **Live container logs** on the Docker page: the log follows along every few seconds (only the new lines), with search, match count,
  **Copy** (the lines shown) and Restart (asks first, as before).
- `status.json` and the pipe: `alertsNew`, `alertsMuted`, `storageFullSoon`, `fullSoonDays` (counts), and Graphs / Storage / Alerts
  in `open` and the menu.

## What's new in 1.1

- **Phone access**: installs and updates the new **Hallow NAS agent** on the NAS (the same SSH path and allow-list as the services,
  with its dialog, health check and Roll back; `.env` is never overwritten), gives you a one-time pairing code for Hallow NAS for
  Android, lists the paired phones (Remove asks first), and shows how to reach the agent from anywhere through your Cloudflare Tunnel.
- **Docker**: every container on the NAS - its state, health and image, its log, and start / stop / restart / check for a newer image
  / update the image / roll back, each asked first in the app's own dialog. A protected list (the agent itself always) that phones
  respect too. Container actions are off on the agent until you turn them on in its `.env` (read-only by default).
- The agent's alerts join the Overview's: a container that's unhealthy or stopped unexpectedly, a newer image (*Settings > Alerts*).

## What's new in 1.0

- First release: the Overview (storage per volume, drive health, CPU / memory / temperature / uptime, Docker containers with the
  Hallow ones first), Services (each Hallow service's container, health page and version against its latest GitHub release, with
  Update, Roll back and its log), the phone-app update folders, Backups (newest write and size of each Hallow backup on the NAS),
  quiet tray alerts, the family pipe and `status.json`.

## What it does

- **Overview** - what needs a look first (a drive's health, a volume over 90% full, a Hallow service down, an update available, a
  backup that hasn't been written for 8 days), then:
  - **Storage**: each volume (`/volume1`, `/volume2` ...) from `df`: used, free, percent.
  - **Drives**: each drive's own health check and the numbers that matter (reallocated / pending / unreadable sectors, NVMe wear and
    media errors, temperature) from `smartctl`, through `sudo -n` only - Hallow NAS never types a sudo password. When that isn't
    allowed it says *Drive health needs ...* and where UGOS shows it instead (Storage Manager > the drive > its S.M.A.R.T. details).
  - **System**: CPU load, memory, the hottest temperature sensor, uptime.
  - **Containers**: `docker ps -a` - name, state, health, image, how long it's been up. Hallow containers (`hallow-places`,
    `hallow-assist` ...) are marked and listed first.
- **Services** - for each Hallow service (Hallow Places, the Hallow Assist relay):
  - its container, its `/healthz` on your home network (`http://<NAS>:8091/healthz`, `:8090`) and at its public address
    (Cloudflare Tunnel), the version it runs and the latest GitHub release of its repo (`Dom428/hallow-places`,
    `Dom428/hallow-assist`). The service's own version is read from `server/package.json` at the release tag, because Assist's
    release numbers are the Windows app's (1.15) while the relay is 1.3.
  - **Update to x.y** (only on click): downloads the release zip from GitHub and checks it against GitHub's published SHA-256 (the
    family's updater approach; no checksum = not used), finds its `server` folder, reads the service's folder on the NAS, and then
    shows **a dialog listing exactly what will change**: which files and folders are replaced or added, what is left alone (`.env`,
    the data volume, everything else), where the current version is kept, and that it runs `docker compose up -d --build` and checks
    `/healthz`. Only after **Update now**:
    1. the new files are copied (scp) into `<service folder>/.hallow-nas/incoming-<time>`;
    2. the files they replace move into `<service folder>/.hallow-nas/backup-<time>` and the new ones move in (nothing is deleted);
    3. `docker compose up -d --build` in the service folder;
    4. the health check, expecting the new version.
    When a step fails it stops there, shows the output and the last lines of `docker logs`, and offers **Roll back**.
  - **Roll back to x.y** (only on click, with its own dialog): the newer files move aside into `.hallow-nas/undone-<time>`, the backup
    comes back, `docker compose up -d --build`, health check.
  - **Never** copied, moved or overwritten: `.env`, `deploy.env`, any `*.env`, `data`, the phone-app folder, the Docker data volumes.
    A release's own `.env`, `deploy.env`, `data` and tests are left out before anything is copied.
  - **Show log**: the last 60 lines of `docker logs` (read only).
- **Phone-app update folders** - Hallow Places for Android and Hallow Assist for Android update themselves from `latest.json` + the
  APK in a folder on the NAS. Hallow NAS compares the copy you published on this PC (your OneDrive folders
  *Hallow Places for Android\for the NAS app folder* and *Hallow Assist for Android\for the relay app folder*) with the NAS's, and
  **Update the NAS folder** (only on click, with the dialog) checks the APK's size and SHA-256 against its `latest.json`, copies the
  APK and then `latest.json` (last, so a phone never sees a `latest.json` without its APK), and removes the older APK(s) so only the
  newest is there - the dialog says so, and your published copy on this PC stays. Nothing else in that folder is touched.
- **Backups** - the Hallow backups on the NAS, from the folders you point it at (Hallow Keys and Hallow Financials off-PC backups,
  Hallow Photos' NAS copy, Hallow Vault's family backup): the newest write time and the total size. Only the file system's own
  numbers are read - no file is ever opened.
- **Docker** (1.1) - every container, through the Hallow NAS agent (until it runs: `docker ps` over SSH, read only): state, health,
  image and status; **Logs** (the last 200 lines, secrets masked by the agent); the **⋯** menu: start / stop / restart, check for a
  newer image (reads the registry's digest, pulls nothing), update the image and roll it back - each only after the app's own dialog,
  and only when the agent allows actions. **Protected**: never changed from here or a phone (the agent itself always; `PROTECTED` in
  its `.env`; the names you add here). Hallow services update on Services, as before.
- **Phone access** (1.1) - install / update the agent (see *Phone access: the Hallow NAS agent* below), a pairing code, the paired
  phones, the Cloudflare Tunnel steps.
- **Alerts** (tray mode): one quiet notification for each new thing - a drive warning, a volume over 90% full, a Hallow service
  down, an update available. Never while a game runs: it waits until the game ends. Each kind can be switched off.

## Setting it up with a UGREEN NAS (UGOS Pro)

Hallow NAS signs in with an **SSH key**. It never asks for, types or stores a password. If you only have a password, set up a key
once - it takes two minutes:

1. **Turn on SSH on the NAS.** In UGOS: *Control Panel > Terminal* > turn on **SSH** (port 22 unless you change it). Use an account
   in the administrators group. (UGOS may turn SSH off again after a while if you set a time limit there - leave it on for Hallow NAS.)
2. **Make a key on this PC** (Windows Terminal / PowerShell):

   ```
   ssh-keygen -t ed25519 -f $env:USERPROFILE\.ssh\hallow_nas
   ```

   Press Enter twice when it asks for a passphrase. (Hallow NAS runs ssh with `BatchMode=yes`, so it can't type a passphrase.)
3. **Put the key's public half on the NAS** - you type your NAS password here yourself, once, in your own terminal:

   ```
   type $env:USERPROFILE\.ssh\hallow_nas.pub | ssh <account>@<NAS address> "mkdir -p ~/.ssh && chmod 700 ~/.ssh && cat >> ~/.ssh/authorized_keys && chmod 600 ~/.ssh/authorized_keys"
   ```

   If it can't make `~/.ssh`, turn on home folders for users in UGOS (*Control Panel > User*) and try again.
4. **In Hallow NAS** (the Setup page on first start, or *Settings > Connection*): the NAS address, the account, and the key file
   (`hallow_nas`, not the `.pub`), then **Connect**.

### Checking the fingerprint

The first time, Hallow NAS shows the NAS's SSH fingerprint (`SHA256:...`) and connects only after you trust it. To be sure it's
your NAS, compare it with what the NAS itself says - in an SSH session on your home network:

```
ssh-keygen -lf /etc/ssh/ssh_host_ed25519_key.pub
```

Hallow NAS keeps it in its own `known_hosts` (`%APPDATA%\HallowNAS`) and stops if it ever changes. After reinstalling UGOS or
resetting its SSH keys, use *Settings > Connection > Forget the fingerprint* and compare the new one.

### Where the Docker folders are on UGOS

- UGOS's Docker app keeps projects in the **docker** shared folder, normally `/volume1/docker/<app>`. The Hallow services' guides
  use `/volume1/docker/hallow-places` and `/volume1/docker/hallow-assist` - those are Hallow NAS's defaults (*Settings > Services*).
- Named Docker volumes (Hallow Places' `hallow-places-data`) live under `/volume1/@docker/volumes/<name>/_data`. **Find it** next to
  Places' phone-app folder asks Docker (`docker volume inspect`) and fills in `.../_data/app`.
- Hallow NAS only works inside the folders set there (each at least three levels deep - never `/` or `/volume1` itself).

### docker, sudo and drive health

- UGOS often needs `sudo` for `docker` and `smartctl`. Hallow NAS only ever uses `sudo -n` (it never types a password), so it works
  when sudo needs no password for those commands, and otherwise says what's missing.
- **Drive health only**: allow just `smartctl` without a password, in an SSH session (`sudo visudo -f /etc/sudoers.d/hallow-nas`):

  ```
  <account> ALL=(root) NOPASSWD: /usr/sbin/smartctl
  ```

  (check the path with `which smartctl`). If you don't want this, the Overview says so and points to UGOS's own drive health page.
- **docker**: either turn on *Docker needs sudo* in *Settings > Connection* and allow `docker` in the same way, or add the account to
  the `docker` group (`sudo usermod -aG docker <account>`, then sign in again). Both give that account root-level power on the NAS
  through Docker - only do it for your own admin account. Without it, Hallow NAS still shows storage, drive health (if allowed) and
  each service's health page, and you can update a service by hand as its NAS-DEPLOY.md describes.
- **Places' phone-app folder** used to sit inside its Docker volume, which may belong to root - Hallow NAS can't write there (it
  never uses sudo for copies). Since 1.4, *Set up android-app* on Services moves it next to its `docker-compose.yml`; see below.
- Your own settings belong in `.env`: an update replaces `docker-compose.yml` with the release's, like the services' deploy script
  does (the dialog lists it, and the previous one stays in the backup).

### Hallow Places' phone-app folder (1.4)

Hallow Places' server already reads `APP_DIR` (where `/app/latest.json` and the APK come from; default `<data volume>/app`), but its
`docker-compose.yml` doesn't pass it on. *Set up android-app* writes this `docker-compose.override.yml` next to it (Docker Compose reads
it on its own; Places' updates - from Hallow NAS or its `deploy-nas.mjs` - replace `docker-compose.yml` but never this file):

```
services:
  hallow-places:
    environment:
      APP_DIR: "/app-updates"
    volumes:
      - ./android-app:/app-updates:ro
```

- The `android-app` folder is made by your SSH account, so Hallow NAS can write it; Places only reads it (`:ro`; its container runs as
  the `node` user, which can read the usual 755 / 644 permissions).
- **If you already have a `docker-compose.override.yml`** for Places, Hallow NAS leaves it alone: add the `environment` and `volumes`
  lines above under `hallow-places:` yourself, put `latest.json` and the APK into `android-app`, run `docker compose up -d`, then
  *Use android-app* on Services (it checks and switches).
- **To go back**: move `docker-compose.override.yml` out of the folder and run `docker compose up -d` - Places serves its data
  volume's `app` folder again; set the phone-app folder back in *Settings > Services* (Find it).
- The old folder in the data volume isn't used any more after the move; Hallow NAS leaves it as it was. Removing it needs root
  (`sudo rm -r /volume1/@docker/volumes/hallow-places-data/_data/app` in your own SSH session) - or just keep it, it does no harm.

### No SSH?

Type the NAS's shared folder (`\\NAS\docker`) in *Settings > Connection > Shared folder*: the Overview then shows that share's size
and free space, each service's health page is still checked, and a phone-app folder can be a Windows path inside the share (plain
file copies). Updating a service needs SSH, because it runs `docker compose`.

## Phone access: the Hallow NAS agent

Hallow NAS for Android (and the Docker page here) talk to the **Hallow NAS agent**: a small Node server (standard library only - no
npm packages, like Hallow Places) in its own Docker container on the NAS. Its code is in this repo's `agent\` folder and comes inside
`HallowNAS.exe`, so the PC app installs exactly the version it was built with.

### Installing it

- **From the PC app (easiest):** *Phone access > Install the agent*. Over the same SSH path as the services (the same allow-list): the
  agent's files go to `/volume1/docker/hallow-nas-agent` (*Settings > Phone access*) through `.hallow-nas/incoming-<time>`, a new admin
  key is written to `config/admin-token`, then `docker compose up -d --build` and its `/healthz` on port 8095. The dialog lists every
  change first. Later versions: *Update the agent to x.y* (the previous files are kept in `.hallow-nas/backup-<time>`, *Roll back* puts
  them back). `.env` is never copied, moved or overwritten; `data` (paired phones, alerts) stays.
- **By hand:** download `HallowNAS-agent-<version>.zip` from the release (it's the `agent` folder without its tests), unzip it to
  `/volume1/docker/hallow-nas-agent` on the NAS (or copy this repo's `agent` folder without `test`), then in that folder

  ```
  mkdir -p config && head -c 32 /dev/urandom | od -An -tx1 | tr -d ' \n' > config/admin-token   # only if you want admin calls
  docker compose up -d --build
  docker logs hallow-nas-agent      # the one-time pairing code (10 minutes)
  ```

### Updating the agent

- **From the PC app:** *Phone access > Update the agent to x.y* - the dialog lists what's replaced; `.env`, `config` (the admin key)
  and `data` (paired phones, alerts, history) stay; the previous version is kept for *Roll back*.
- **By hand:** unzip `HallowNAS-agent-<version>.zip` over the agent's folder on the NAS (keep your `.env`, `config` and `data`), then
  `docker compose up -d --build` in that folder. `http://<NAS>:8095/healthz` should answer the new version.
- 1.1 keeps its history in `data/history.json` and `data/storage.json` (a few hundred KB). Optional: shared folders on Storage -
  mount each one read-only in a `docker-compose.override.yml` next to `docker-compose.yml` (an agent update replaces
  `docker-compose.yml` but leaves the override alone), and list it in `.env`: `FOLDERS=Photos=/folders/photos`; then
  `docker compose up -d`. The override:

  ```
  services:
    hallow-nas-agent:
      volumes:
        - /volume1/Photos:/folders/photos:ro
  ```

### Settings (`.env` next to its `docker-compose.yml`, see `.env.example`)

| Setting | Default | What it does |
|---|---|---|
| `ALLOW_ACTIONS` | `false` | Container start / stop / restart / image update / roll back. **Off = read-only**: they're refused with a message saying how to turn them on. |
| `PROTECTED` | `cloudflared` | Containers never stopped, restarted or updated from a phone or the PC (the agent itself always is). The PC app's Docker page adds more. |
| `COMPOSE_DIRS` | `/volume1/docker` | Image updates only for containers started by `docker compose` from a compose file inside these folders. |
| `VOLUMES` | `volume1=/data` | Volumes shown: `name=a folder inside the container on that volume`. |
| `BACKUPS` | (none) | `kind=/backups/<folder>[:days]` - newest write time and size of each (mount them read-only). |
| `SERVICES` | Places and the Assist relay on `host.docker.internal` | The Hallow services' `/healthz`. |
| `FOLDERS` | (none) | 1.1: shared folders on Storage: `name=/folders/<folder>` (mount them read-only). Measured every `FOLDER_HOURS` (6). |
| `SOON_DAYS` | `30` | 1.1: an alert when a volume will be full within this many days at its growth rate. |
| `FULL_PERCENT` | `90` | 1.1: the first warning threshold; after that it's set from the PC app or a phone. |

#### Container actions (opt-in)

The compose file mounts the Docker socket **read-only** (`/var/run/docker.sock:/var/run/docker.sock:ro`) for listing. Be aware that
`:ro` alone does **not** stop Docker API calls that change things - so the agent itself refuses every call that isn't a read unless
`ALLOW_ACTIONS=true` (one check in `agent\lib\docker.js`, tested). To turn actions on: `ALLOW_ACTIONS=true` in `.env` **and** remove `:ro`
from the socket line, then `docker compose up -d`. Access to the Docker socket is root-level power on the NAS - that's why it's off by
default, why every action is logged (`data/actions.log` and the container log, with the phone's name), and why the agent runs as root
in a locked-down container (read-only file system, no capabilities, no new privileges): the socket belongs to root.

- Image **updates** only for compose-managed containers in `COMPOSE_DIRS`, never for a Hallow service (those keep the PC app's release
  flow with `.env` kept and the release checked), never for a locally built or digest-pinned image. The agent pulls the image, keeps the
  old one (tagged `<repo>:hallow-prev-<container>`, so it isn't pruned), and recreates the container with the same settings (what only
  the old image set - its own environment defaults, command, labels - is left for the new image to set). If the new one doesn't start,
  the old container comes back by itself. **Roll back** gives the old image its tag back (so `docker compose` uses it too) and recreates.
- **Check for an update** only reads: the registry's manifest digest (`/distribution/<image>/json`) against the image's own - no pull.

### Reaching it from anywhere: Cloudflare Tunnel

Add a public hostname to the tunnel Hallow Places / the Assist relay already use: *Cloudflare Zero Trust > Networks > Tunnels > your
tunnel > Public hostname > Add*: subdomain `nas`, your domain, service **HTTP**, URL `<NAS address>:8095` (or `hallow-nas-agent:8095`
when cloudflared shares its Docker network). `https://nas.<your domain>/healthz` should answer `{"ok":true,...}`. TLS is the tunnel's;
don't put a Cloudflare Access login in front of it (the phone signs every request instead). At home `http://<NAS>:8095` works too.

### What the agent can see on UGOS

- **Host stats** from the host's `/proc` and `/sys` (mounted read-only at `/host/proc`, `/host/sys`): uptime, CPU, memory, the hottest
  temperature sensor.
- **Drives**: the kernel's list (`/sys/block`: model, temperature where a sensor is exposed). **Health is `unknown`** unless a smartctl
  JSON file is left for it - a container can't run smartctl on UGOS. Optional: a UGOS scheduled task (as root) that writes
  `smartctl -j -a /dev/sda > /volume1/docker/hallow-nas-agent/smart/sda.json` (one per drive), and the `./smart:/host/smart:ro` line in
  `docker-compose.yml`. The PC app's own drive health (smartctl over SSH) is unchanged.
- **Volumes**: `statfs` of a folder on each volume (no file is read). **Backups**: metadata only (newest write time, total size).

### The agent's API (for Hallow NAS for Android)

Every answer is JSON (`{"error": "...", "message": "..."}` with 4xx / 5xx), except a container's log (text).

**Pairing** - `POST /api/pair` (the only unsigned call besides `GET /healthz`), body
`{"code": "12345678", "name": "Pixel 9", "publicKey": "<ECDSA P-256 public key>"}` → `{"ok": true, "deviceId": "d...", "id": "d...", "name", "agent", "version"}`.
The key may be X.509 SubjectPublicKeyInfo (DER, base64 or base64url - what Android's `KeyPair.getPublic().getEncoded()` gives), PEM, a
JWK object or a raw 65-byte uncompressed point. The code: 8 digits, one use, 10 minutes; shown in `docker logs hallow-nas-agent` at
start and by the PC app (*Phone access > Get a pairing code*). Spaces in it are fine. Wrong codes: 5 per visitor per 10 minutes (then
429); after 20 wrong guesses in total the code is cancelled. At most 20 phones.

**Signing every other request** - headers `X-Device: <deviceId>`, `X-Time: <unix ms>` and
`X-Sig: base64(ECDSA-P256-SHA256("METHOD\nPATH\nX-Time\nsha256hex(body)"))`, where PATH is the path with its query string as sent
(e.g. `/api/events?since=12`; a signature over the path without the query is accepted too) and `sha256hex` is the lowercase hex
SHA-256 of the raw body (of the empty string for GET). DER signatures (Android's `SHA256withECDSA`) and 64-byte r|s (WebCrypto) both
work. Refused with 401: an unknown or removed device (`unknown-device`), X-Time more than 60 s off (`clock`, with `serverTime`), a bad
signature (`bad-signature`), the same request again (`replay`). Limits: 30 bad / unsigned requests per visitor per 10 minutes, 600
requests per phone per 10 minutes, 30 actions per phone per 10 minutes (429).

| Call | Answer |
|---|---|
| `GET /api/status` | `{agent, version, actions, host: {uptime, cpu, mem, temp}, volumes: [{name, usedBytes, totalBytes}], drives: [{name, model, temp, health: "ok"\|"warning"\|"failing"\|"unknown"}], containers: [{name, image, state, health, startedAt, hallow, updateAvailable, ...}], services: [{id: "places"\|"assist", version, latest, healthy}], backups: [{kind, lastWrite, sizeBytes}], alerts: [{id, level, kind, text, since}]}` |
| `GET /api/containers/<name>/logs?tail=200` | the last lines (1-1000) as text, secrets masked |
| `GET /api/events?since=<id>` | long-poll (up to 25 s): `{events: [{id, at, type: "raised"\|"cleared", alert}], last, open}` - kept 7 days; an id newer than `last` (the agent's data was reset) gets everything kept at once, with `reset: true` |
| `POST /api/containers/<name>/restart` \| `stop` \| `start` | `{ok, container, action}`; 403 `read-only` / `protected`, 404, 409 `busy` |
| `POST /api/containers/<name>/check-update` | `{ok, updateAvailable: true\|false\|null, reason}` (reads only; allowed while read-only) |
| `POST /api/containers/<name>/update` \| `rollback` | `{ok, updated}` / `{ok, rolledBack}`; 403 `not-compose` / `hallow`, 409 `pinned` / `local` / `no-rollback` |
| `GET /api/protected` | `{protected, fixed, user}` |
| `DELETE /api/devices/<own id>` (or `POST .../revoke`) | a phone removing itself |

**Agent 1.1 adds** (`/api/status` then has `"version": "1.1"` and `features: ["history", "storage", "alerts-centre", "logs-since"]`; a
client checks `features` before using these, so a 1.0 agent simply shows "update the agent"):

| Call | Answer |
|---|---|
| `GET /api/history?range=24h` | `7d` | `{range, stepSeconds: 300 | 3600, times: [unix ms...], host: {cpu: [...], mem: [...], rxBps: [...], txBps: [...]}, containers: [{name, cpu: [...], memBytes: [...]}]}` - 288 five-minute or 168 one-hour averages, oldest first, one value per time (`null` = nothing seen then). `cpu` / `mem` in percent of the whole NAS, `rxBps` / `txBps` bytes per second of the NAS's own network interfaces, a container's `cpu` in percent of the whole NAS and `memBytes` without the page cache. Running containers only. |
| `GET /api/storage` | `{fullPercent, soonDays, foldersMeasuredAt, items: [{name, kind: "volume" | "folder", usedBytes, totalBytes, percent, growthBytesPerDay, fullAt, warnAt, partial, measuredAt, points: [[unix ms, usedBytes]...]}]}` - one point per 3 hours, the last 30 days; `fullAt` / `warnAt` (ISO, or `null` = not filling up, under 16 MB a day, more than 5 years away, or less than 2 days / 4 points of history) from a straight-line fit of those 30 days. Folders (`FOLDERS`) are measured with `stat` every `FOLDER_HOURS`; `partial` = stopped at 500 000 entries or a minute. |
| `GET /api/settings` / `PUT /api/settings` `{"fullPercent": 50..99}` | `{fullPercent, soonDays}` - the warning threshold, shared by the PC app and the phones (`data/settings.json`; `FULL_PERCENT` is only its first value). 400 `fullPercent` for anything but a whole number 50-99. |
| `GET /api/alerts?days=7` (1-30) | `{open: [alert + {key, ack, muted}], history: [{key, id, level, kind, text, since, cleared, ack, open, muted}] (newest first), mutes: [{target, until, by, at}]}` |
| `POST /api/alerts/ack` `{"key": 12}` | `{"id": "container:media:exited"}` | `{"all": true}` | `{ok, acked: n}` - acknowledged = seen: it stays listed but isn't new any more (`ack: {at, by}`) |
| `POST /api/alerts/mute` `{"target": "<alert id>" | "kind:<kind>", "hours": 1..8784}` (no `hours` = until unmuted) | `{ok, mutes}` - a muted alert is still listed and kept in the history; raised events and open alerts carry `muted: true` and the apps don't notify it |
| `POST /api/alerts/unmute` `{"target": ...}` | `{ok, mutes}`; 404 `not-muted` |
| `GET /api/containers/<name>/logs?tail=200&timestamps=1&since=<unix seconds[.fraction]>` | only the lines newer than `since`, each starting with its RFC 3339 time (`2026-12-01T10:00:02.000000000Z ...`) when `timestamps=1` - the live tail asks every few seconds with the newest time it has |

Each occurrence of an alert has a `key` (the id of the event that raised it); the history keeps 30 days (500 at most). Kinds now also
`storage` (`storage:volume1:soon`: full within `SOON_DAYS` at its growth rate) and `update:service:<id>` (a Hallow service's newer
release, info). Raised events' `alert` has `key` and `muted`. Phones and the PC app can acknowledge, mute and set the threshold.

In `/api/status`: (1.1: `features`, `fullPercent`, each volume's `fullAt` and `growthBytesPerDay`, each alert's `key`, `ack`, `muted`) `host.uptime` in seconds, `cpu` and `mem` in percent, `temp` in °C (or null); `startedAt` and `lastWrite` ISO times.
Containers also carry `id, status, exitCode, oomKilled, protected, self, canRollback, composeProject`; `actions` says whether
`ALLOW_ACTIONS` is on. Alert levels are `info` (an image update), `warning`, `critical`; kinds `volume`, `drive`, `container`,
`service`, `backup`, `update`; ids are stable (`volume:volume1`, `drive:sdb:warning`, `container:media:exited`, `service:places:down`,
`backup:keys:stale`, `update:media`) and an alert stays until it's resolved. "Exited unexpectedly" = a Hallow container that stopped,
or any container with an exit code other than 0 / 143 or killed for memory - not one stopped from a phone or the PC.

**Admin (the PC app)** - the same text signed with `X-Time` and `X-Admin-Sig: hex(HMAC-SHA256(admin token, text))`; the token
(`config/admin-token`, or `ADMIN_TOKEN` in `.env`) is never sent, and admin calls are refused through the tunnel (home network only).
Admin can call everything above, plus `GET /api/devices`, `DELETE /api/devices/<id>`, `POST /api/pair-code` (`{code, expiresAt,
ttlSeconds}`), `PUT /api/protected` (`{"names": [...]}`) and `GET /api/actions` (the action log).

## Safe by design

- **Only Windows' own OpenSSH client** (`C:\Windows\System32\OpenSSH\ssh.exe`, `scp.exe`, `ssh-keyscan.exe`) - no new libraries, no
  downloads other than a Hallow service's release zip from GitHub (checked against its SHA-256). Hallow NAS starts nothing else.
- **Key only**: `BatchMode=yes`, `PasswordAuthentication=no`, `IdentitiesOnly=yes`, `StrictHostKeyChecking=yes` against its own
  `known_hosts`, written only after you trusted the fingerprint.
- **An allow-list for every remote command**, checked on the finished command text before ssh starts (`src\Remote.cs`): the
  read-only health probe, `smartctl` via `sudo -n`, `ls`, `cat latest.json`, `mkdir -p`, `mv`, `rmdir` (empty folders only),
  `rm -f` of one older phone-app APK, `du -sk` and `rm -rf` of exactly one old copy (1.2: `<service folder>/.hallow-nas/backup-|undone-|incoming-<yyyyMMdd-HHmmss>`, nothing above or inside it, no trailing slash, no `..`), `docker compose up -d --build` right after `cd` into a service folder, `docker logs`,
  `docker volume inspect`; 1.4: `cat` of a service folder's `docker-compose.override.yml` and `cp` of `latest.json` / one APK from one phone-app folder onto
  another's `.hallow-upload-<same name>` (moving Places to `android-app`). No other `rm -r` / `rm -rf`, no pipes, redirects, `;` or `$( )`; every path is a plain absolute path inside the
  folders set in Settings; `.env`, `deploy.env`, `*.env`, `data` and the phone-app folder are never moved or overwritten.
- **Nothing changes without a click and a dialog** that lists every change. Nothing on the NAS is deleted - except older phone-app
  APKs and the old update copies you choose on Storage, and the dialog says so before you confirm.
- It never touches the Cloudflare tunnel, DNS, the data volumes, or UGOS's own settings. Other containers only through the Hallow NAS
  agent's own API (1.1) - each action asked first, refused for the protected ones and while the agent is read-only. The agent's admin
  token is made on this PC, kept here only DPAPI-encrypted for your Windows account, never sent (requests are HMAC-signed), and works
  only on the home network.

## Privacy

Everything stays on this PC. `status.json` (`%APPDATA%\HallowNAS`) and the family pipe carry counts and states only - never the
NAS's address or name, an account, a path, an IP, a container or a drive name:

`app, version, updated, running, setUp, connection ("ssh" / "smb" / "none"), trusted, reachable, problem, checking, lastCheck,
volumes, volumesFull, fullestPercent, drives, driveWarnings, driveHealthKnown, cpuPercent, memoryPercent, temperatureC, uptimeHours,
containers, containersRunning, hallowServices, servicesDown, serviceUpdates, phoneAppUpdates, backups, backupsStale, alerts,
updating, job, lastJobOk, agent, agentVersion, agentKeyOk, phones, containerActions, alertsNew, alertsMuted, storageFullSoon, fullSoonDays, gameRunning, trayMode, look, lastCrash`

(1.1: `agent` = the agent answers, `phones` = how many are paired, `containerActions` = whether the agent allows them - never a
phone's or a container's name. 1.2: `alertsNew` = open alerts not acknowledged or muted, `alertsMuted`, `storageFullSoon` = volumes /
folders full within the agent's `SOON_DAYS`, `fullSoonDays` = the nearest, in days, or null.)

1.3: `graphs.json` (same folder) keeps 7 days of drive temperatures and service response times for the two graphs - drive names
(`sata1`), service keys (`places`), times and numbers only; it is never sent anywhere and is not in `status.json` or the pipe.

## Family pipe

`HallowFamily.NAS.<user>`, or `HallowNAS.exe --cmd <line>`:

| Command | Reply |
|---|---|
| `ping` | `ok {"app":"NAS","version":"1.2","look":"dark"}` |
| `status` | `ok <the status.json JSON>` |
| `check` | `ok` - looks at the NAS now (read only); `error busy updating` / `error not set up` |
| `open [dashboard\|services\|graphs\|storage\|alerts\|docker\|phone\|backups\|settings\|progress]` | `ok` - brings the window up on that page |
| `menu` / `invoke <id>` | Hallow Hub's menu (Overview, Services, Graphs, Storage, Alerts, Docker, Phone access, Backups, Check now, Settings) |
| `quit` | `ok`; refused with `error busy updating` while an update or rollback runs |

### Notes for a Hallow Hub card

- Find it like the other apps: the pipe `HallowFamily.NAS.<user>` (`ping`), else `%APPDATA%\HallowNAS\status.json`.
- A small card: a dot (green when `alerts` is 0 and `reachable`; amber for `volumesFull` / `backupsStale` / `serviceUpdates` /
  `phoneAppUpdates`; red for `driveWarnings` or `servicesDown`), one line such as "2 services · 1 update · 58% full"
  (`hallowServices`, `serviceUpdates`, `fullestPercent`), and "Updating..." while `updating`.
- Buttons: Open (`open dashboard`), Check now (`check`), and the `menu` items. Hub never starts an update - that stays a click in
  Hallow NAS with its dialog.
- 1.2: show `alertsNew` as the badge (not `alerts` - acknowledged and muted ones aren't new), and "full in N days" when
  `storageFullSoon` > 0 (`fullSoonDays`). Extra menu items: Graphs, Storage, Alerts (`open graphs` ...).
- Hallow Setup lists it already (`Dom428/hallow-nas`, the release zip); the card itself is Hallow Hub's to add.

## Tray mode

Off by default. *Settings > Tray and look* (from the next start) or `HallowNAS.exe --tray`: it keeps running in the tray, looks at
the NAS every 15 minutes (5 / 15 / 30 / 60 in Settings - read only), and shows one quiet notification for each new thing.

## Install

Unblock and extract the zip, then double-click `INSTALL.bat` (no admin). Uninstall from Windows Settings > Apps.

## For developers

- `.\build.ps1` builds `HallowNAS.exe` with the C# compiler that ships with Windows (.NET Framework 4.8, C# 5).
- `.\build.ps1 -Tests` also builds `tests\NasTests.exe` and the stand-ins `tests\fake\ssh.exe`, `scp.exe`, `ssh-keyscan.exe`
  (`tests\FakeSsh\FakeSsh.cs`: a made-up NAS in a temp folder that really does the `mkdir` / `mv` / `ls` ..., answers the probe,
  smartctl and docker with recorded made-up outputs, records every command, and refuses anything else or a call without the safe ssh
  options). Health pages and GitHub are a stand-in HTTP server on 127.0.0.1. The tests check the allow-list, that every recorded
  command passes it, that `.env` is never overwritten, update / failure / rollback, the phone-app folder, alerts, privacy and the
  pipe. They never connect to a real NAS and never start Windows' real ssh (`HALLOW_NAS_TESTDIR` test mode only starts the stand-ins).
- The agent (`agent\`): Node 20+ standard library only. `cd agent; npm test` (`node --test`) runs its tests against a stand-in Docker
  socket (`agent\test\fake-docker.mjs`: made-up containers and images in memory, every call recorded), a made-up `/proc` and `/sys`
  in a temp folder, made-up phones with their own keys and a stand-in fetch - never a real Docker, NAS or network. `build.ps1` puts the
  agent's files (not its tests) into `HallowNAS.exe`; `NasTests` checks they match the folder byte for byte and installs them on the
  made-up NAS, with a stand-in agent that checks every admin signature against the token the install wrote there.
- 1.2: `tests\AgentCrossTests.cs` runs the **real** agent (`node agent\test\pc-harness.mjs <made-up token>`: the agent's own fake
  Docker and `/proc`, on 127.0.0.1) and checks the PC's side against it - history, storage, the threshold, acknowledge / mute, the
  live log with `since`. Skipped (it says so) without node. `tools\agent-zip.ps1` makes the agent's release zip.
- 1.3: `tests\Tests13.cs` checks the graphs' history (recording, one sample per 5 minutes, the 7-day cap, down gaps, the file round
  trip, a 1.2 folder without `graphs.json`, nothing private in the file) and draws both charts for 24 hours and 7 days.
- `HallowNAS.exe --snap <folder>` draws every screen (dark + light, 1100 and 760 px wide) from a made-up NAS in-process - nothing is
  started or sent. A bare `--snap` or an unknown flag exits at once.

Icons: Font Awesome Free by Fonticons, Inc. (CC BY 4.0) - see FontAwesome-LICENSE.txt.
