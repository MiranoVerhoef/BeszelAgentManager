# BeszelAgentManager 4

BeszelAgentManager is a Windows desktop application for installing, configuring, updating, and monitoring the [Beszel](https://beszel.dev) agent.

Version 4 is a native .NET 10 and WinUI 3 application. Routine administrative actions are performed by a secured LocalSystem background service, so starting, stopping, updating, and configuring the agent does not repeatedly show UAC prompts.

## Features

- Install, update, select supported versions, force-reinstall, or uninstall the Beszel agent. Privileged downgrades are blocked.
- Configure `KEY`, `TOKEN`, `HUB_URL`, `LISTEN`, and supported advanced environment variables, including Beszel v0.22 stopped-container reporting and Proxmox API settings.
- Windows Wi-Fi signal collection uses the agent's native WLAN support. Linux-only environment options are labelled in the picker; boolean overrides use literal `true` and `false`.
- Start, stop, and restart the agent from the UI or tray.
- Apply NSSM service and Windows Firewall settings.
- Automatically switch to an IP fallback when primary Hub DNS fails, then restore the primary after five successful checks.
- Optionally reduce unreachable-Hub WebSocket retries with a persistent 1-to-60-minute backoff.
- Schedule automatic agent updates, periodic restarts, and daily log rotation in the background service.
- View manager and agent logs, rotate logs, and export reviewed diagnostics from Logging.
- Detect original WinGet/NSSM agent installations and offer explicit, guided migration of supported inline settings without automatic package removal.
- View or reset the agent service's fingerprint through the secured background broker.
- Install the latest approved manager release through signed metadata verification, with edition-preserving updates and unelevated reopening.
- Browse older manager releases for explicit manual installation.
- Optional manager-update notifications, prerelease checks, skipped versions, and tray status.
- Optional Windows Defender exclusion with explicit consent.
- Third-party antivirus allowlist instructions covering application, data, and process paths.
- Guided temperature and SMART setup under Features, with read-only drive-health diagnostics.
- Guided Proxmox setup under Features, using the existing agent's environment settings with a masked API token and explicit TLS-risk consent.
- Optional battery and plugged-in power profiles with selectable collection overrides and automatic restoration of normal settings.
- Start hidden with Windows, close to tray, open the Hub URL, and display live service state.

## Supported systems

- Windows 10 version 1809 or later, x64
- Windows 11, x64
- Windows Server 2019, 2022, or 2025 with Desktop Experience, x64
- Windows Server Core is not supported because the manager requires a graphical desktop session
- Administrator access for initial installation, upgrade, uninstall, and **Edit service…**
- Network access to GitHub releases and the configured Beszel Hub

## Installation

Choose one installer from the project’s GitHub release and download `SHA256SUMS.txt`:

- `BeszelAgentManagerSetup.exe` — Bundled edition; includes the .NET 10 runtime.
- `BeszelAgentManagerSetup-Lite.exe` — Lite edition; smaller download for systems that already have Microsoft .NET 10 Desktop Runtime x64. If it is missing, setup offers to open Microsoft’s download page and stops until the runtime is installed.

1. Verify the installer SHA-256 against `SHA256SUMS.txt`.
2. Run the installer and approve UAC.
3. Open the Connection page and enter the Hub connection settings.
4. Select **Install agent** or **Apply settings**.

The installer places the manager under:

```text
C:\Program Files\BeszelAgentManager
```

The agent is installed under:

```text
C:\Program Files\Beszel-Agent
```

Manager configuration and UI logs are stored under:

```text
C:\ProgramData\BeszelAgentManager
```

LocalSystem-owned logs, state, policy, and staging are stored read-only for the authorized user under:

```text
C:\ProgramData\BeszelAgentManager.ServiceData
```

## Background service

`BeszelAgentManager Background` runs as LocalSystem and exposes a versioned local named-pipe protocol. Installation records the installing Windows account’s SID in an administrator-protected policy file. Only that account and SYSTEM can connect, and the service verifies the connected client identity again before accepting an allowlisted action.

The broker handles:

- agent installation, upgrades, and uninstall;
- service start, stop, restart, NSSM configuration, and firewall changes;
- log rotation and fingerprint viewing/reset;
- optional Defender exclusion changes;
- scheduled updates, restarts, DNS failover, and log rotation.

**Edit service…** intentionally remains a UAC action because the NSSM editor must run interactively in the signed-in user’s desktop session.

See [Architecture](docs/architecture.md) and [Security](docs/security.md) for details.

## Scheduling

Schedules run inside the background service; Windows Scheduled Tasks are not used.

- DNS fallback check: every minute
- Automatic agent update: configurable from 1 to 720 hours
- Periodic agent restart: configurable in minutes or hours, up to 168 hours
- Agent log rotation: daily at 00:05 local time

Optional WebSocket offline backoff is configured under **Extra**. After 12 consecutive `WebSocket connection failed` events, the background service pauses the agent and retries after 1, 2, 5, 10, 30, then 60 minutes. A successful connection immediately resets the delay. A Windows network-address change bypasses the current delay after a three-second trailing debounce, allowing adapters to settle before retrying. Disabling the option resumes an agent that the manager paused. Scheduled agent updates and periodic restarts are deferred while the backoff is active.

`EXIT_ON_DNS_ERROR` is an alternative agent-owned retry strategy and cannot be enabled together with manager WebSocket offline backoff.

Last-run and next-due state is persisted in the protected service-data directory. Enabling a schedule starts its interval from the enable time rather than running immediately.

## Updates

Agent assets are selected only from the official Beszel GitHub repository. Every install, upgrade, and scheduled update downloads the release's versioned checksum file and verifies `beszel-agent_windows_amd64.zip` with SHA-256 before extraction. Missing or mismatched checksums are rejected. Broker-driven downgrades are blocked.

Manager update checks use only the hardcoded project repository. Bundled installations select the standard installer; Lite installations select the Lite installer from a protected installation marker. The background service verifies project-signed TUF metadata, installer hash/size, freshness, and persistent rollback history before launching a fixed installer command. Missing, expired, or invalid metadata stops installation; there is no unsigned fallback. Success requires post-install version, edition, and service verification.

Automatic manager updates are authorized by release metadata signed with the project's private keys. The application verifies these signatures against its embedded trusted public keys and checks the exact installer hashes, rejecting automatic updates that have not been approved by the project.

This is separate from Windows Authenticode publisher signing: the `.exe` files are not yet Windows publisher-signed, so Windows may still show publisher or SmartScreen warnings. Authenticode signing is planned for a future release, subject to the project's acceptance by an open-source code-signing foundation or program.

Existing installations need a manual bootstrap upgrade to this trust-enabled build. See [signed update operation](docs/signed-updates.md) for release approval, limited-key freshness renewal, and recovery.

## Uninstall behavior

Manager uninstall removes the WinUI application, broker service, broker policy, Defender exclusion, legacy scheduled tasks, shortcuts, autostart entry, update staging, and manager state. Silent uninstall preserves historical agent logs and the stable NSSM wrapper so an independently running agent is not broken.

Agent uninstall is a separate action in the manager and offers a keep/remove logs choice.

## Optional GitHub authentication

A GitHub personal access token with no scopes can be saved to increase public API rate limits. It is encrypted with Windows DPAPI for the current user. The `GITHUB_TOKEN` environment variable overrides the saved token.

## Build from source

Prerequisites:

- Windows 10/11 x64
- .NET 10 SDK
- Inno Setup 6
- 7-Zip (to extract the checksum-pinned SMART diagnostic dependency; no vendor installer is executed)
- PowerShell 7 recommended

Restore, test, and build:

```powershell
.\tools\Prepare-SmartDiagnostics.ps1
dotnet restore BeszelAgentManager.sln
dotnet test tests\BeszelAgentManager.Core.Tests\BeszelAgentManager.Core.Tests.csproj -c Release
dotnet build BeszelAgentManager.sln -c Release -p:Platform=x64
```

Build the Bundled WinUI application:

```powershell
dotnet build src\BeszelAgentManager.WinUI\BeszelAgentManager.WinUI.csproj `
  -c Release `
  -p:Platform=x64 `
  -r win-x64 `
  --self-contained true

New-Item -ItemType Directory -Path 'build\winui-dist' -Force | Out-Null
Copy-Item `
  'src\BeszelAgentManager.WinUI\bin\x64\Release\net10.0-windows10.0.26100.0\win-x64\*' `
  'build\winui-dist' `
  -Recurse -Force
Remove-Item 'build\winui-dist\BeszelAgentManager.Helper.*' -Force -ErrorAction SilentlyContinue
```

Place the official x64 NSSM 2.24 binary at `build\winui-dist\nssm.exe`, then compile the installer:

```powershell
.\installer\New-FileManifest.ps1 -DistDir 'build\winui-dist'
& "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe" `
  installer\BeszelAgentManager.iss `
  /DAppVersion="$((Get-Content VERSION -Raw).Trim())" `
  /DDistDir="$((Resolve-Path 'build\winui-dist').Path)"
```

Output:

```text
installer-dist\BeszelAgentManagerSetup.exe
```

For Lite, start with clean WinUI and Helper output directories before rebuilding with `--self-contained false`. Stage the output and NSSM in `build\winui-lite-dist`, generate its manifest with `New-FileManifest.ps1`, and compile with `/DLiteInstaller`. This avoids including stale Bundled runtime files and produces:

```text
installer-dist\BeszelAgentManagerSetup-Lite.exe
```

## PawnIO prerequisite

For Windows hardware sensors, `LHM=true` requires **PawnIO 2.0 or newer**.
The manager checks PawnIO's machine-wide installation registration before enabling
LHM or installing/applying an LHM-enabled configuration. Missing, outdated or
unreadable registration blocks that operation and offers the [official PawnIO
download page](https://pawnio.eu/) and a recheck. Choose the official signed
edition; administrator approval and a reboot may be required. Driver installation
is an explicit user action, not an unattended background-service download.
Registration does not guarantee every sensor works: Windows security policy or
unsupported hardware can still prevent readings. Other collectors such as NVML
and SMART are not made dependent on PawnIO. Disabling LHM remains possible.

### SMART monitoring

Open **Features → Set up SMART...** to review automatic discovery or check drives.
The Windows agent already bundles smartctl and discovers supported drives. The
guide removes an explicit empty `SMART_DEVICES` only after consent; manual targets,
`SMART_DEVICES_SEPARATOR`, `EXCLUDE_SMART` and `SMART_INTERVAL` are preserved.
Applying settings restarts the agent and applies any other saved pending changes.

**Check drives** runs a separate, on-demand read-only diagnostic through the
background broker. It uses checksum-pinned smartctl 7.5 from the protected manager
installation, not the agent's temporary extracted copy or PATH. It reads at most
16 standard targets, skips standby drives where supported, and caches results for
one minute. It never runs self-tests, changes drive settings, installs drivers or
forces controller probing. Missing data is not reported as healthy; virtual-disk
data is not proof of physical drive health. The diagnostic snapshot is independent
of what the agent has successfully sent to the Hub.

USB bridges and RAID controllers may hide physical disks. Controller-specific
targets are displayed as **Unverified**, not automatically probed or fixed. Array
health is separate from individual drive SMART, and physical RAID compatibility
still requires tests with that controller and Windows driver. Disk-monitoring setup
remains **Coming soon**.

The bundled smartctl is an unmodified smartmontools 7.5 executable, GPL-2.0-or-later.
Its license, author credits and corresponding source archive are installed beside
it under `app\helper\smartmontools`. Build-time dependency and executable hashes
are pinned; replacing the approved version requires source changes and a new
tested release. See [SMART validation](docs/smart-monitoring.md).

### Laptop power profiles

Open **Features → Power profiles → Configure...** to choose independent overrides
for **On battery** and **Plugged in** side by side, adding each setting just once.
Switches use Yes/No, with editable paired suggestions. Profiles are off by default. Only listed
collection variables change; removing an entry inherits its normal setting.
For example, set battery `SMART_INTERVAL=4h` and plugged-in `SMART_INTERVAL=1h`,
or select `SKIP_GPU=true` on battery. An explicitly empty `SMART_DEVICES` or `NICS`
disables that collector; an absent override inherits the normal value.

The background service handles switching while the UI is closed, after 30 seconds
of stable power. A running agent restarts only when effective values differ; a
stopped agent is never started. Unknown power/no battery leaves the current
environment unchanged. Turning profiles off restores normal collection values.
Saving profiles does not apply unrelated pending edits from Environment Tables
or Connection. Normal Apply settings updates the saved baseline and retains the
active profile's overrides. LHM overrides still require PawnIO.

See [power-profile behavior, security and installer tests](docs/power-profiles.md).

## Proxmox and Beszel 0.22

This beta aligns the manager version to 4.22.0. The five added variables are
`DOCKER_STOPPED_CONTAINERS`, `PROXMOX_TOKEN`, `PROXMOX_URL`, `PROXMOX_NODE`, and
`PROXMOX_INSECURE_TLS`. See [Proxmox setup and test steps](docs/proxmox.md).
Hub and agent 0.22+ are required for Proxmox reporting. Guests are associated with
the existing agent's system, not automatically registered as separate hosts.

## Support and contributions

For bug reports, open **Logging → Export diagnostics** (called Export Support Bundle
in older versions), review the ZIP and attach it through the bug-report form.
Configuration strings and credentials are redacted on a best-effort basis; paths,
hostnames or other personal data can remain in logs. Never upload the original
config.json or signing keys. If startup/export fails, explain that in the report.
Reports missing a ZIP are marked `needs-diagnostics`, not automatically closed.
Report security problems privately through GitHub Security Advisories.

See [agent migration](docs/agent-migration.md) for WinGet/manual transition limits
and [the translation baseline](docs/translation-contributing.md) for language
requests, contribution scope and review requirements. Translation integration is
still under review; this is not an announcement of available languages.

## Releasing

Every RC and stable release follows the [release procedure](docs/releasing.md):
test the exact installer assets, obtain approval, sign update metadata locally,
verify the assembled draft, then publish only with explicit approval. See
[signed updates](docs/signed-updates.md) for the trust model and freshness renewal.
Project-signed metadata is separate from Windows executable publisher signing.

## Credits

- BeszelAgentManager: Verhoef
- Beszel: [beszel.dev](https://beszel.dev)
