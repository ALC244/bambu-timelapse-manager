# Development

## Build and tests

```powershell
.\build.ps1
.\test-wsl.ps1 -Distribution Debian
```

- `build.ps1`: restore, compile, run .NET tests and publish `publish/BambuTimelapseManager.exe` as a self-contained Windows x64 single file.
- SDK: .NET 10 LTS. The script uses an existing SDK or downloads Microsoft's SDK into `.tools/dotnet` without a system installation.
- NuGet sources: `NuGet.Config`; package cache: `.tools/nuget`.
- `-SkipTests` skips .NET tests for an incremental local build. Run the normal build before publishing.
- Python bridge tests run with fictitious credentials and mocked Docker/FTPS commands. `test-wsl.ps1 -User NAME` selects a Linux user when needed.
- The manual **Build and tests** GitHub workflow validates Windows compilation, WPF demo rendering and Python tests. It does not need a real printer or private configuration.

## Demo and screenshots

```powershell
.\publish\BambuTimelapseManager.exe --demo --settings artifacts\demo-settings.json
.\publish\BambuTimelapseManager.exe --demo --screenshots docs\screenshots
```

- Demo uses simulated state and actions; no WSL, Docker or FTPS commands are run.
- `--screenshots` requires `--demo`, forces fictitious paths/hostnames and bypasses real user preferences.
- Screenshots render the actual WPF views, not the surrounding desktop. The mode also checks renamed log filters, configuration loading, both themes, the confirmation view and binding errors, then exits.
- Capture also checks automatic IP/user/mode loading, explicit false-mode requests and cancellation of the real-deletion confirmation before any preferences are written. Warning banners and the deletion confirmation are included in the output images.
- Demo checks also stop/start simulated services, verify cancellation and rejection of a delayed printer result, prevent scans on Refresh while stopped, and verify resumption after an FTPS failure. Paused and failed-read screenshots are included. No real Docker lifecycle commands are used.
- When invoking this WinExe from a script, use `Start-Process -Wait -PassThru` and check its exit code. Failed captures write `capture-error.txt` in the output directory; never publish that error report without review.
- Regenerate the Windows icon from the source logo with `./tools/update-icon.ps1`.

## Local diagnostics

```powershell
New-Item -ItemType Directory -Path artifacts -Force
.\publish\BambuTimelapseManager.exe --diagnostics artifacts\diagnostic.json
```

- Reads service state, storage and up to five seconds of redacted logs. It does not start, stop or reconfigure services.
- Diagnostic files stay local; review them before sharing. Device addresses, paths and video filenames may still identify your installation.

## Layout

| Directory | Contents |
| --- | --- |
| `src/BambuTimelapseManager.Core` | Models, parsing, process runner, WSL bridge, Docker, storage, logs and settings |
| `src/BambuTimelapseManager.App` | WPF views, view models, commands, themes and desktop integration |
| `tests` | .NET tests and isolated Linux/Python bridge tests |
| `examples/docker` | Generic Compose setup and simulation-only storage audit |
| `docs/assets` | Logo source and design brief |
| `docs/screenshots` | Safe demo screenshots |

## Maintenance notes

- Keep UI text and documentation in English. Preserve migration of legacy French theme values.
- Keep new access codes out of process arguments, settings files, exception descriptions and logs.
- Inspect real infrastructure read-only. Use demo/mocks when testing actions that interrupt transfers.
- Quota and target labels currently match `AppSettings.QuotaBytes` / `TargetBytes` (30/10 decimal GB). Update both constants and UI labels when changing the displayed assumptions; the app does not edit the real cleanup quotas.
- Logs retain the service's original language. Last sync/check times are inferred from recognized messages, not a persistent synchronization history.
- WPF computed properties bound to editable control values must use `Mode=OneWay`.
