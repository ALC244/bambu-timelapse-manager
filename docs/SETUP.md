# Setup and configuration

## Requirements

- Windows 11 x64 for the desktop app.
- WSL 2 with a working Linux distribution; Debian is the default choice in Settings.
- Docker Compose v2, Python 3 and curl available **inside that distribution**.
- A reachable Bambu Lab printer with timelapse recording enabled and FTPS access on port 990.
- A Windows backup folder that already exists and is visible from WSL, for example `C:\Timelapses` → `/mnt/c/Timelapses`.

The app does not install WSL or Docker. It uses two services in the same existing Compose project:

| Service | Purpose |
| --- | --- |
| `bambu-timelapse-sync` | Download timelapses; `KEEP_REMOTE=true` keeps the originals |
| `bambu-storage-cleanup` | Audit printer storage; configure `DRY_RUN=true` and mount the local backup folder at `/data` read-only |

## Cleanup access and deletion

- **Local backups on the PC:** both containers see this folder as `/data`. Sync writes downloaded videos there. Cleanup only reads the copies to check their size and checksum, so its `/data` mount is read-only (`:ro`). This protects the backups from modification or deletion by the cleanup container.
- **Videos on the printer:** accessed separately over FTPS. An active cleanup implementation would need permission to delete files on the printer; the local `/data` mount does not control that permission.
- **Bundled cleanup example:** simulation only. It reports which printer videos could be deleted after verification, but contains no deletion operation. Changing `DRY_RUN` does not enable deletion in this example. An existing external cleanup service may behave differently; check its implementation and dry-run setting.

## Connect an existing installation

1. Double-click **`BambuTimelapseManager.exe`** and open **Settings**.
2. Edit **WSL distribution** to match an installed distribution, such as `Debian` or `Ubuntu`. Run `wsl --list --quiet` in PowerShell to list installed names. Enter the absolute Linux Compose directory in that distribution. The WSL user is optional. Selecting a distribution does not install it or migrate containers.
3. Click **Load Docker configuration**, including after changing the WSL connection. Both services must mount the same local backup folder at `/data`; cleanup's mount must be read-only.
4. Review the printer IP/hostname and Windows destination. Leave the access-code field empty to preserve the existing code.
5. Save. Changes to connection values require confirmation before services are reconfigured. Theme and refresh changes alone do not restart services.

On first launch, the app checks for `~/docker/bambu-timelapse-sync` in the default Debian user's home. If found, it reads the actual Docker destination. Otherwise, enter your path in Settings.

## Start a new technical installation

Use this only for a new setup; keep an existing project intact.

- Copy `examples/docker/` to a private Compose directory in WSL.
- Create the Windows backup folder.
- Copy `.env.example` to `.env` and edit your private values:
  - `PRINTER_HOST`: your printer IP/hostname.
  - `ACCESS_CODE`: the printer's LAN access code.
  - `BTM_VIDEO_DIRECTORY_WSL`: the Linux path of the Windows backup folder.
- Protect the file, then build and start the example services:

```bash
chmod 600 .env
docker compose up -d --build
docker compose ps
```

- Point the desktop app at this Compose directory.
- Review the third-party sync image and its options before starting it. Replace `latest` with a verified version or digest for reproducible installations.
- The included cleanup example is **simulation only**; see [cleanup access and deletion](#cleanup-access-and-deletion).

## What Settings changes

- Settings automatically loads the printer IP/hostname, destination, configured dry-run switch and container mode. The effective WSL user is displayed separately; leaving the editable user field blank preserves use of the distribution's default user.
- **Dry run checked:** simulate cleanup. **Unchecked:** allow the existing cleanup service to delete printer videos according to its rules. Click Save and accept the explicit real-deletion warning to apply the change. Recreating services may immediately start a cleanup cycle; real-deletion mode remains enabled for later cycles. Changing the checkbox alone does not change Docker.
- The app verifies the container's mode after applying an explicit mode change and restores the prior configuration if verification fails. Restoring files cannot undo a deletion already accepted by the printer.
- The original cleanup script uses FIFO order: timestamped filenames are checked from oldest to newest, with the newest video excluded. At 30 decimal GB of printer timelapses it aims for 10 GB, considering only stable videos with verified local copies. Checks run hourly. The desktop app preserves that script and its thresholds; other cleanup implementations may have different rules. The bundled audit follows the same selection order but never deletes.
- Use **Check storage** on the dashboard to request a cycle after reviewing the mode. In real-deletion or unknown mode, this requires another confirmation.
- Private values live in the Compose project's `.env`: `PRINTER_HOST`, `ACCESS_CODE` and `BTM_VIDEO_DIRECTORY_WSL`.
- The app creates its own marked `compose.override.yaml` to replace the two `/data` bind mounts. Cleanup's access to the local backup folder stays read-only. The base Compose file and cleanup script are kept intact.
- Applying changes requires a standard `compose.yaml`/`compose.yml`, `KEEP_REMOTE=true` and images already available locally. Connection changes require `DRY_RUN=true`; explicitly confirmed mode changes can enable real deletion.
- A custom override or `COMPOSE_FILE` configuration is refused rather than overwritten. Manage those installations manually.
- The app checks for external changes since loading, validates the effective configuration, then runs `up -d --no-build --no-deps --pull never` for the two services.
- Files are backed up privately in `.btm-backups/` before changes. Failed updates restore the previous files and attempt to reapply the previous service configuration.
- Existing video files are never moved by a destination change. Canceling a request cannot undo an operation Docker has already accepted.

## Private files and preferences

- Windows preferences: `%APPDATA%\BambuTimelapseManager\settings.json`. Includes WSL connection details, appearance and a cached video folder; no printer access code.
- WSL secrets: the project's `.env`, stored as `0600` after an app-managed update.
- WSL backups: `.btm-backups/`, directory `0700`, files `0600`. Backups may contain old access codes. Keep them private.
- Closing the app leaves Docker services running. Minimizing can keep the app in the system tray; double-click its tray icon to restore it.
- Stopping both services pauses and cancels the app's FTPS reads, disables storage estimates and pauses live-log reconnection. Docker/WSL status and local backup totals keep refreshing. Refresh does not scan the printer while paused. Starting either service resumes monitoring and requests a fresh read; old in-flight results are discarded.
- A failed FTPS read shows Unknown with a static bar. The moving quota bar indicates a read in progress, not an unknown measurement. Stopped monitoring shows Paused and clears obsolete FTPS warnings.
- Start with Windows is opt-in and uses the current user's Run registry key. Keep the executable at the same path after enabling it.

## Troubleshooting and recovery

- **WSL/Docker unavailable:** check the distribution, optional user, Compose path and Docker integration.
- **FTPS unavailable:** check power, network access, port 990 and the access code. Measurements remain Unknown when a request fails.
- **Current issue banner:** storage/connection warnings clear when the relevant probe succeeds again. Historical service errors remain in the log. A successful Docker status probe does not hide an unresolved FTPS or disk error.
- **Unknown last sync/check:** the event was not observed in the available log tail; it does not mean it never happened.
- **Configuration changed:** click Load Docker configuration again before saving.
- **Interrupted reconfiguration:** check service status. If automatic recovery failed, restore the relevant private `.env` and managed override from `.btm-backups/`, then reapply the known configuration manually when downloads can be interrupted.
- Validate Compose without printing credentials with `docker compose config --quiet`. Do not share the full resolved configuration or private `.env`.

See [security notes](../SECURITY.md) before sharing logs, diagnostics or screenshots.
