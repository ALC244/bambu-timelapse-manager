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
| `bambu-storage-cleanup` | Audit printer storage; configure `DRY_RUN=true` and mount `/data` read-only |

## Connect an existing installation

1. Launch the executable and open **Settings**.
2. Enter your WSL distribution and absolute Linux Compose directory. The WSL user is optional.
3. Click **Load Docker configuration**. Both services must have a bind mount to the same `/data` directory; cleanup must use a read-only mount.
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
- The included cleanup example **only simulates cleanup**. It verifies local copies with SHA-256 and reports possible deletions; it never deletes files, even if its environment is changed. Your existing cleanup service may behave differently.

## What Settings changes

- Private values live in the Compose project's `.env`: `PRINTER_HOST`, `ACCESS_CODE` and `BTM_VIDEO_DIRECTORY_WSL`.
- The app creates its own marked `compose.override.yaml` to replace the two `/data` bind mounts. Cleanup stays read-only. The base Compose file and cleanup script are kept intact.
- Applying changes requires a standard `compose.yaml`/`compose.yml`, `DRY_RUN=true`, `KEEP_REMOTE=true` and images already available locally.
- A custom override or `COMPOSE_FILE` configuration is refused rather than overwritten. Manage those installations manually.
- The app checks for external changes since loading, validates the effective configuration, then runs `up -d --no-build --no-deps --pull never` for the two services.
- Files are backed up privately in `.btm-backups/` before changes. Failed updates restore the previous files and attempt to reapply the previous service configuration.
- Existing video files are never moved by a destination change. Canceling a request cannot undo an operation Docker has already accepted.

## Private files and preferences

- Windows preferences: `%APPDATA%\BambuTimelapseManager\settings.json`. Includes WSL connection details, appearance and a cached video folder; no printer access code.
- WSL secrets: the project's `.env`, stored as `0600` after an app-managed update.
- WSL backups: `.btm-backups/`, directory `0700`, files `0600`. Backups may contain old access codes. Keep them private.
- Closing the app leaves Docker services running. Minimizing can keep the app in the system tray; double-click its tray icon to restore it.
- Start with Windows is opt-in and uses the current user's Run registry key. Keep the executable at the same path after enabling it.

## Troubleshooting and recovery

- **WSL/Docker unavailable:** check the distribution, optional user, Compose path and Docker integration.
- **FTPS unavailable:** check power, network access, port 990 and the access code. Measurements remain Unknown when a request fails.
- **Unknown last sync/check:** the event was not observed in the available log tail; it does not mean it never happened.
- **Configuration changed:** click Load Docker configuration again before saving.
- **Interrupted reconfiguration:** check service status. If automatic recovery failed, restore the relevant private `.env` and managed override from `.btm-backups/`, then reapply the known configuration manually when downloads can be interrupted.
- Validate Compose without printing credentials with `docker compose config --quiet`. Do not share the full resolved configuration or private `.env`.

See [security notes](../SECURITY.md) before sharing logs, diagnostics or screenshots.
