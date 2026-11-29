# Security and privacy

## Credentials and local data

- Existing printer access codes are read only inside WSL. Windows receives the printer address, destination and an indicator that a code exists.
- New codes entered in Settings pass temporarily through Windows memory and WSL stdin. They are not persisted in Windows settings, command arguments or logs.
- `.env` remains readable by authorized Linux accounts. App-managed updates store it as `0600`.
- Private configuration backups live in the WSL project's `.btm-backups/` (`0700` directory, `0600` files). They may contain old access codes; keep them private.
- Logs are redacted in WSL and again in C#. Still review exports before sharing: device addresses, paths and filenames can identify an installation.

## Known limitations

- FTPS uses the printer's self-signed certificate without validating its identity. Traffic is encrypted; server identity is not authenticated. Use a trusted local network. Certificate/public-key pinning remains a future improvement.
- Development executables are unsigned.
- Guided configuration requires `KEEP_REMOTE=true` and a read-only mount of the local backup folder for cleanup. Ordinary connection changes require `DRY_RUN=true`. Explicit mode changes can disable dry run after a warning and user confirmation. This mount does not govern FTPS deletion permissions on the printer. The bundled cleanup example never deletes files. Custom Compose overrides are refused rather than overwritten.
- A system interruption during reconfiguration can require manual restoration from `.btm-backups/`. Check Docker state after an interrupted update.

## Before publishing or sharing

- Review Git files, changes and history; `.gitignore` does not remove files already committed.
- Never force-add private `.env`, settings, logs, diagnostics, backups, keys or desktop shortcuts.
- Keep examples fictitious. Use forced demo capture for documentation screenshots; never capture the surrounding desktop for a release.
- Use a GitHub `noreply` commit email if a personal address must stay private.
- Verify executable contents and build metadata as well as sources before distributing a binary.
- If a secret is exposed, rotate it before cleaning repository history.

Report vulnerabilities privately using GitHub's private reporting feature if available. Do not open public issues containing credentials or private diagnostics.
