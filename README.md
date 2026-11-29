<p align="center"><img src="docs/assets/logo.png" width="104" alt="Bambu Timelapse Manager logo"></p>

# Bambu Timelapse Manager

**A Windows dashboard for Bambu Lab timelapse backups, storage and live logs.**

- Built for **Windows 11 x64**, with **C# / .NET 10 / WPF**.
- Controls your existing **WSL + Docker Compose** services.
- Runs locally: no web server or cloud account required by the app.
- Independent project, not affiliated with Bambu Lab. **MIT license.**

![Dashboard with simulated data](docs/screenshots/dashboard.png)

*Demo data. [Light theme preview](docs/screenshots/dashboard-light.png).*

## Features

- **Service dashboard:** WSL, Docker, container status, healthchecks and uptime.
- **Quick actions:** start, stop, restart, Save on PC (download new timelapses), check storage and refresh.
- **Live logs:** service filter, search, level colors, auto-scroll, copy and export; automatic reconnection and a 2,000-line limit.
- **Current issues:** an orange banner clears recovered connection/storage errors while preserving historical messages in the logs.
- **Storage overview:** remote timelapse count/size, local backups and free destination-drive space.
- **Monitoring pause:** printer scans and live-log reconnection pause when Docker is unavailable or both services are stopped. Monitoring resumes automatically when a service runs again. The quota bar animates only during an actual printer read.
- **Optional storage estimate:** scan accessible printer files; partial results are clearly labeled.
- **Shared settings:** automatically load the printer address, effective WSL user, actual Docker destination and cleanup mode. Toggle dry run with explicit confirmation before real deletion.
- **Desktop integration:** dark/light themes, system tray, optional start with Windows and a desktop shortcut script.
- **Demo mode:** explore the interface without connecting to WSL, Docker or a printer.

## Run on Windows

1. Open [Releases](https://github.com/ALC244/bambu-timelapse-manager/releases), expand **Assets** for the desired version and download **`BambuTimelapseManager.exe`**. You can also [build the executable](#development).
2. Keep **`BambuTimelapseManager.exe`** in a stable folder, then double-click **`BambuTimelapseManager.exe`** to launch the app. The .NET runtime is included; there is no installer.
3. Have **WSL 2, Docker Compose v2, Python 3 and curl** available in your chosen WSL distribution. The two services must already exist. See [setup instructions](docs/SETUP.md) for an example installation.
4. Open **Settings → Load Docker configuration**, then review the printer address and download folder.

**Optional desktop shortcut**, from the repository after building:

```powershell
.\create-shortcut.ps1
```

For an executable stored elsewhere, use `-ExecutablePath 'C:\Apps\BambuTimelapseManager.exe'`. The shortcut targets the normal app; it does not start demo mode.

## Configure your printer

- **WSL distribution is editable:** enter the name of an installed distribution, such as `Debian` or `Ubuntu`, and its Compose project directory. This selects where commands run; it does not install a distribution or move containers. Leave the WSL user blank to use that distribution's default user.
- Settings loads Docker configuration automatically. Click **Load Docker configuration** again after changing the WSL connection. The existing access code is never displayed.
- Change the IP/hostname or destination, or enter a new code. **Blank code = keep the current code.**
- Click **Save** and confirm service changes. Services may restart; existing videos stay in their current folder. New downloads use the new destination.

![Settings with a fictitious printer and folder](docs/screenshots/settings.png)

More details: [configuration, prerequisites and recovery](docs/SETUP.md).

## Safety and limitations

- Service changes require confirmation, private backups, **`KEEP_REMOTE=true`** and a read-only mount of the **local backup folder** for cleanup. Ordinary connection changes require dry-run mode. Explicit mode changes can enable real deletion after a separate warning.
- Cleanup reads local backups to check them. Deletion on the printer would use separate FTPS permissions. The bundled cleanup example **only simulates deletions** and never deletes files. See [how cleanup access works](docs/SETUP.md#cleanup-access-and-deletion).
- Existing credentials stay in WSL. New codes travel over process stdin and are not saved in Windows settings or command arguments. Private configuration and diagnostics are excluded from Git.
- FTPS traffic is encrypted, but the printer certificate is **not currently verified**. Use a trusted local network. See [SECURITY.md](SECURITY.md).
- Storage errors show **Unknown**, not zero. The optional total estimate covers accessible files, not actual USB free space. Sizes use decimal GB.
- The displayed **30 GB quota / 10 GB cleanup target** reflect the original service configuration; they are currently constants in the app.
- Windows-only interface. Developed with an X2D setup; compatibility with other models needs verification. Development builds are unsigned.

## Development

```powershell
.\build.ps1                 # Restore, build, test and publish to publish/
.\test-wsl.ps1              # Isolated Python tests in WSL; Docker calls are mocked
.\publish\BambuTimelapseManager.exe --demo
```

- The build script uses .NET 10 or installs the official SDK locally in `.tools`; no system SDK installation is required.
- [Developer guide](docs/DEVELOPMENT.md): architecture, commands and reproducible demo screenshots.
- [Changelog](CHANGELOG.md) · [MIT license](LICENSE) · [Third-party notices](THIRD_PARTY_NOTICES.md).
