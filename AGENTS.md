# Bambu Timelapse Manager — development instructions

## Project

Windows 11 x64 application, C# / .NET 10 LTS, WPF and MVVM. UI, documentation and new comments are in English. Preserve the Core / App / Tests separation. Read README.md before changing infrastructure services.

## Permanent constraints

- Never read or display the raw private `.env` through Windows tools, chat, logs, settings or reports. Existing access codes stay in WSL. A new code may be entered in the masked field and sent over stdin without Windows persistence. Tests use fictitious credentials.
- Keep real infrastructure inspections read-only. Do not test stop/restart/reconfiguration on real services during downloads. Use demo mode and mocks.
- Do not create a parallel Docker project. Only explicit user-confirmed application of settings may update `.env` and the app-managed override, with backups. Preserve the base Compose file and cleanup script.
- Never disable `DRY_RUN`, change real cleanup quotas or delete videos without an explicit user request.
- Test the cleanup-mode switch only in demo or with mocks. Implementing the switch does not authorize activating real deletion on the user's installation. Applying an explicit mode change must require UI confirmation and container-mode verification.
- Use `ProcessStartInfo.ArgumentList`, never concatenated shell commands. Preserve cancellation, timeouts and stdout/stderr handling.
- Keep slow disk/network work asynchronous; never block the WPF thread.
- Report failed measurements as Unknown, never a substitute zero. Distinguish video size, quota and total-storage estimates.
- Preserve redaction before output crosses the WSL boundary and the second C# redaction layer.
- Confirm operations that may interrupt synchronization. Docker UI actions must be mutually exclusive.
- Bind read-only computed WPF values with `Mode=OneWay` when a control's default binding mode is editable.
- Keep loading legacy French theme values working; new settings use Dark/Light.

## Validation and delivery

- Run `./build.ps1` to restore, compile, test and publish; run `./test-wsl.ps1` for isolated Python tests when changing the bridge.
- Local SDK: `.tools/dotnet/dotnet.exe`. Use NuGet.Config and the local `.tools/nuget` cache.
- For WPF changes, run the published app with `--demo --screenshots artifacts/screenshots`, check the exit code and inspect the rendered images. Compilation alone cannot validate WPF bindings.
- User-facing artifact: `publish/BambuTimelapseManager.exe`, self-contained and single-file.
- Do not commit `.tools`, `bin`, `obj`, `publish`, `artifacts`, private settings, real logs, secrets or desktop shortcuts.
- Documentation screenshots must come from forced demo capture with fictitious values. Never commit desktop captures containing personal data.
- Update CHANGELOG.md for functional changes and relevant setup/developer documentation for behavior or command changes.
