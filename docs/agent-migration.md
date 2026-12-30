# Migrating an original Windows agent

Install agent checks for the original `beszel-agent` Windows service and the
`henrygd.beszel-agent` WinGet uninstall registration. This is separate from the
manager's `Beszel Agent` service. Detection is read-only and never runs WinGet,
an uninstall string, or the discovered agent/NSSM executable.

For a recognized NSSM service running as LocalSystem with inline settings:

1. Choose **Import settings** to fill missing Connection and supported environment
   fields. Existing manager values take priority. Alternatively use current settings.
2. Review the saved settings. The original `PORT` maps to the manager's Listen Port.
   Secrets are neither displayed in migration prompts nor logged.
3. Confirm **Remove old service**. Only the fixed `beszel-agent` registration is
   stopped and deleted through Windows service controls; package/files/logs/default
   agent data are kept. Monitoring pauses until the managed installation completes.
4. Continue the regular **Install agent** confirmation. Test the Hub connection and
   identity. If necessary remove the unused WinGet package later through Installed
   Apps or `winget uninstall --exact --id henrygd.beszel-agent` yourself.

Importing is not installing: cancellation after import keeps saved settings but
does not remove the service. Cancellation after service removal leaves its files
and saved manager configuration; resume Install agent to complete the transition.
An orphaned service left by a WinGet uninstall can follow the same guided flow.
A package with no old service only shows guidance and does not trigger an uninstall.

## Manual migration cases

Custom service accounts, file-based `KEY_FILE`/`TOKEN_FILE`, `DATA_DIR`, unknown
environment settings, custom command arguments and unrecognized/nonlocal applications are not automatically
removed. Back up the original configuration and **fingerprint** before changing
anything. Read credentials as the logged-in user, enter them into Connection, and
use the manager's fingerprint controls for an explicit identity import where
needed. Never give a caller-selected file path or executable to the SYSTEM broker.
Confirm Hub identity before discarding the backup. Arbitrary manual services with
other names, non-NSSM services and RAID/hardware setups are not autodetected.

The driver and runtime prerequisites still apply. A live WinGet/orphan-service
migration and custom-identity recovery require Windows VM testing; pure policy
tests do not establish end-to-end migration compatibility.

## Cached fallback settings

An unused fallback saved without a URL scheme no longer blocks Install or Apply
when fallback is disabled. Control-character/type checks still apply. Before
enabling fallback, enter a full `http://`, `https://`, `ws://` or `wss://` URL with no
embedded credentials. Validation errors identify the affected setting rather than
only returning code 57. Applying settings before agent installation saves the
settings and directs the user to Install agent, without reporting a service change.
