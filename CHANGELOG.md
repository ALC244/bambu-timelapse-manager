# Changelog

## Unreleased

- Clarify where to download and how to launch the executable, the editable WSL distribution setting, and local read-only backup access versus printer deletion permissions.

## 0.4.2 — 2026-11-29

- Pause/cancel printer reads, estimates and log reconnection when Docker is unavailable or both services are stopped; resume with a fresh read when a service runs again.
- Animate the quota bar only during actual reads; show static Unknown after failure and Paused while stopped, without accepting stale results.
- Keep local storage and service-status refreshes available while printer monitoring is paused.
- Add isolated cancellation/state tests and demo stop/refresh/restart/recovery checks.

## 0.4.1 — 2026-11-29

- Rename the manual download button from Sync now to Save on PC.

## 0.4.0 — 2026-11-29

- Cleanup dry-run switch with configured/container mode display, explicit deletion confirmation, private backups, post-apply verification and recovery.
- Automatic configuration loading in Settings, effective WSL user display and a taller, more compact window that adapts to the available screen.
- Current-problem banner uses orange and clears recovered probe errors independently; historical log errors stay in the logs.
- Documented FIFO cleanup order and the distinction between persistent real-deletion mode and a manual storage check.

## 0.3.0 — 2026-11-29

- English interface, validation messages, bridge errors, tray menu and confirmation dialog.
- Compatible loading of existing French dark/light preferences.
- New printer-and-play logo, multi-resolution Windows icon and app header branding.
- Shorter English README with features, setup links and reproducible demo screenshots.
- Desktop shortcut script and documentation.
- Safe WPF capture mode with binding, filter, configuration-loading and theme checks.
- Storage estimates no longer assume a fixed USB-device capacity.

## 0.2.0 — 2026-11-29

- Shared settings for printer address, access code and the actual Docker download destination.
- New-code input over stdin, private backups, confirmation, safety checks and recovery after failed updates.
- Removed personal defaults; added local WSL-project discovery and generic examples.
- MIT license, privacy documentation and preparation of a private repository.
- Tests for secrets, permissions, configuration conflicts and recovery.

## 0.1.0 — 2026-11-28

- Initial Windows 11 WPF/MVVM app using .NET 10 LTS.
- WSL, Docker and Compose service dashboard with automatic refresh.
- On-demand sync/storage checks and confirmed service lifecycle actions.
- Read-only FTPS inventory, local backup totals and destination-drive free space.
- Optional estimate of accessible files on printer storage.
- Live logs with search, filters, colors, copy/export, reconnection and bounded memory.
- Dark/light themes, AppData settings, optional startup and system-tray support.
- Demo mode, local diagnostics, .NET/Python tests and a self-contained build script.
