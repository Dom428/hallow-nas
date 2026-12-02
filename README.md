# Hallow NAS

Your NAS's health and the Hallow services on it, in one window - and updating those services without copying files by hand.
It's part of the Hallow family: a normal window with an optional tray mode, light and dark looks with the Hallow accent, the family
pipe, `status.json` (counts and states only), crash reports that stay on this PC, and its own updates from GitHub that ask first.

Made for a UGREEN NAS (UGOS Pro), and works with any NAS or Linux box that has SSH, `df` and Docker.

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
- **Places' phone-app folder** sits inside its Docker volume, which may belong to root. If copying there says *permission denied*,
  Hallow NAS can't write it (it never uses sudo for copies) - copy those two files by hand as before. A later Hallow Places release
  could mount an `android-app` folder next to its `docker-compose.yml`, the way the Assist relay does (see ROADMAP).
- Your own settings belong in `.env`: an update replaces `docker-compose.yml` with the release's, like the services' deploy script
  does (the dialog lists it, and the previous one stays in the backup).

### No SSH?

Type the NAS's shared folder (`\\NAS\docker`) in *Settings > Connection > Shared folder*: the Overview then shows that share's size
and free space, each service's health page is still checked, and a phone-app folder can be a Windows path inside the share (plain
file copies). Updating a service needs SSH, because it runs `docker compose`.

## Safe by design

- **Only Windows' own OpenSSH client** (`C:\Windows\System32\OpenSSH\ssh.exe`, `scp.exe`, `ssh-keyscan.exe`) - no new libraries, no
  downloads other than a Hallow service's release zip from GitHub (checked against its SHA-256). Hallow NAS starts nothing else.
- **Key only**: `BatchMode=yes`, `PasswordAuthentication=no`, `IdentitiesOnly=yes`, `StrictHostKeyChecking=yes` against its own
  `known_hosts`, written only after you trusted the fingerprint.
- **An allow-list for every remote command**, checked on the finished command text before ssh starts (`src\Remote.cs`): the
  read-only health probe, `smartctl` via `sudo -n`, `ls`, `cat latest.json`, `mkdir -p`, `mv`, `rmdir` (empty folders only),
  `rm -f` of one older phone-app APK, `docker compose up -d --build` right after `cd` into a service folder, `docker logs`,
  `docker volume inspect`. No `rm -r` / `rm -rf`, no pipes, redirects, `;` or `$( )`; every path is a plain absolute path inside the
  folders set in Settings; `.env`, `deploy.env`, `*.env`, `data` and the phone-app folder are never moved or overwritten.
- **Nothing changes without a click and a dialog** that lists every change. Nothing on the NAS is deleted - except older phone-app
  APKs, and the dialog says so before you confirm.
- It never touches the Cloudflare tunnel, DNS, other containers, the data volumes, or UGOS's own settings.

## Privacy

Everything stays on this PC. `status.json` (`%APPDATA%\HallowNAS`) and the family pipe carry counts and states only - never the
NAS's address or name, an account, a path, an IP, a container or a drive name:

`app, version, updated, running, setUp, connection ("ssh" / "smb" / "none"), trusted, reachable, problem, checking, lastCheck,
volumes, volumesFull, fullestPercent, drives, driveWarnings, driveHealthKnown, cpuPercent, memoryPercent, temperatureC, uptimeHours,
containers, containersRunning, hallowServices, servicesDown, serviceUpdates, phoneAppUpdates, backups, backupsStale, alerts,
updating, job, lastJobOk, gameRunning, trayMode, look, lastCrash`

## Family pipe

`HallowFamily.NAS.<user>`, or `HallowNAS.exe --cmd <line>`:

| Command | Reply |
|---|---|
| `ping` | `ok {"app":"NAS","version":"1.0","look":"dark"}` |
| `status` | `ok <the status.json JSON>` |
| `check` | `ok` - looks at the NAS now (read only); `error busy updating` / `error not set up` |
| `open [dashboard\|services\|backups\|settings\|progress]` | `ok` - brings the window up on that page |
| `menu` / `invoke <id>` | Hallow Hub's menu (Overview, Services, Backups, Check now, Settings) |
| `quit` | `ok`; refused with `error busy updating` while an update or rollback runs |

### Notes for a Hallow Hub card (later)

- Find it like the other apps: the pipe `HallowFamily.NAS.<user>` (`ping`), else `%APPDATA%\HallowNAS\status.json`.
- A small card: a dot (green when `alerts` is 0 and `reachable`; amber for `volumesFull` / `backupsStale` / `serviceUpdates` /
  `phoneAppUpdates`; red for `driveWarnings` or `servicesDown`), one line such as "2 services · 1 update · 58% full"
  (`hallowServices`, `serviceUpdates`, `fullestPercent`), and "Updating..." while `updating`.
- Buttons: Open (`open dashboard`), Check now (`check`), and the `menu` items. Hub never starts an update - that stays a click in
  Hallow NAS with its dialog.
- Setup / Hallow Updates can list it as `Dom428/hallow-nas` once that repo has releases.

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
- `HallowNAS.exe --snap <folder>` draws every screen (dark + light, 1100 and 760 px wide) from a made-up NAS in-process - nothing is
  started or sent. A bare `--snap` or an unknown flag exits at once.

Icons: Font Awesome Free by Fonticons, Inc. (CC BY 4.0) - see FontAwesome-LICENSE.txt.
