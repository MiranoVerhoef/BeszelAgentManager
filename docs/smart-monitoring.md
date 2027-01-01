# SMART setup and validation

The guide enables the upstream Windows agent's existing automatic discovery;
it does not replace the agent collector or promise access through every controller.
SMART diagnostics are independent, on demand, and do not change configuration.

## Security boundaries

- `smart.diagnose` accepts no arguments. The broker supplies all commands and targets.
- Only a scan from the bundled tool can select a target. Standard local smartctl
  names and `ata`, `scsi`, `sat`, `nvme` types are allowlisted. RAID-specific types,
  unknown paths, CR/LF and command-shaped values are not probed.
- The helper uses the fixed installed executable, pins its file and ancestors,
  rejects reparse/hard-link substitutions, requires protected ACLs, and verifies
  its compiled-in SHA-256 before execution. Handles remain held for the scan.
- No shell, PATH, temporary extracted tool, user credentials or custom environment.
- Commands are fixed `--scan --json` and
  `--all --json --nocheck=standby,3 --device <discovered-type> <discovered-name>`.
- No self-tests, SMART enabling/disabling, firmware operations, repairs, controller
  force options or driver installation. Scan/type detection can still interact
  with hardware; standby skipping is best effort, not a universal no-wakeup promise.
- One scan at a time, one-minute cache, 16 targets, ten-second child timeout,
  two-minute overall deadline, bounded stdout/stderr and JSON depth. A child is
  terminated on timeout or output overflow. Agent actions remain responsive.
- Only summarized model/status data is returned. Raw output and serial numbers
  are not exposed in the UI or written to the log.

The build preparation script fetches official smartmontools 7.5 assets over HTTPS,
verifies pinned SHA-256 hashes, and extracts only the x64 smartctl and license/credit
files. It never executes the vendor installer or bundles smartd/update scripts.
The matching source tarball accompanies the executable. Both distribution editions
include these files, covered by the normal installer manifest and approved release
metadata. No runtime third-party download is introduced.

## Regression coverage

Synthetic representative JSON tests cover ATA/SATA, NVMe, SCSI, unsupported
RAID/CSMI paths, duplicate/bounded discovery, injection-shaped scan entries,
sleeping and virtual devices, missing/malformed health, nonzero status-bit warnings,
and negative legacy metadata. A negative optional statistic does not erase a valid
overall-health assessment; it is not interpreted as a valid power-on-hours value.
Configuration tests cover default discovery, explicit disabling, active/custom
precedence, idempotent enabling and preservation of manual controller settings.
These are not physical-controller compatibility tests.

## Installer test steps

1. Install the candidate on Windows and open Features. Temperature, SMART and
   disabled Disk monitoring cards should keep the same compact layout.
2. With no SMART variables, confirm **Automatic**. Open Configure and close
   it; configuration and service state must not change.
3. Choose **Check drives**. Confirm bounded completion, no UAC, and meaningful
   Passed / Recorded errors / Health warning / Sleeping / Unavailable / Unverified
   results. Passed rows start collapsed; warnings, virtual/sleeping/unknown and
   unavailable rows start expanded. Use **?** for scan limitations and caching.
   No devices is valid on a VM. Do not equate virtual disks with physical
   drive health. Retry within a minute and confirm the cached result.
4. On a physical SATA/NVMe machine, compare the overall assessment with an official
   read-only smartctl result and check that Beszel Hub receives its own SMART data.
   This physical-machine check cannot be replaced with a virtual disk fixture.
5. Add an empty SMART_DEVICES entry, apply, then run setup. Enable discovery and
   confirm only the empty disabling entry is removed; the agent restarts after
   consent. Cancel must leave the saved configuration untouched.
6. With manual SMART_DEVICES, separator, exclusions and interval configured, repeat
   setup; verify all values remain unchanged. Other pending changes must be clearly
   mentioned before applying. Missing agent: save setup, then install from Connection.
7. Unsupported/RAID targets must remain unverified, with no forced probes. Actual
   RAID pass-through needs a separate hardware/controller/Windows-driver test;
   an Unraid/QEMU guest alone is not evidence of physical RAID support.
8. Test repeated checks and normal service controls while a check runs. Verify no
   idle SMART polling, duplicate concurrent scans or stray child processes after
   timeout/service shutdown. Check logs for unexpected failures.
9. In an isolated VM, verify caller-supplied diagnostic arguments are rejected and
   a modified tool, junction or user-writable tool folder prevents execution.
10. Upgrade Bundled and Lite, verify the smartmontools license and source archive
    accompany the tool, then uninstall and confirm the dependency is removed.

Installer, LocalSystem, physical-drive, standby and RAID checks require explicit
test results. A successful build or fixture test does not mark them passed.
