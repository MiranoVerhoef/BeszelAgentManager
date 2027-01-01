# Compact Features UI

All feature tiles retain the same compact styling: title, a short status and
Configure. Disk monitoring remains disabled/Coming soon. Warnings are shown when
relevant; configuration state is not a claim that hardware/API data was collected.

- Temperature: a two-row LHM/PawnIO status panel; explanatory text in **?** help.
  The signed PawnIO 2.0+ prerequisite remains enforced before enabling LHM. Its
  installation prompt is shorter, but Download/Check again/Cancel behavior remains.
  Already enabled configurations can be inspected without an extra success toast.
- SMART: discovery mode and read-only scan status; **?** covers driver/controller
  limitations and preservation of manual settings. Pending changes and restarts
  still receive a concise warning before applying.
- SMART results: device/status rows expand for details. Only an explicitly Passed
  row starts collapsed; warnings, errors, sleeping/virtual and unknown devices keep
  their explanation visible. Empty/truncated reports remain visible. Read-only,
  timeout, cache, scan allowlists and hardware-access behavior are unchanged.
- Power profiles and Proxmox keep the previously selected compact table and
  essentials/Advanced layouts. See their individual guides.

Saving before installation is not applying. Guides preserve unrelated pending
configuration, reject stale edits, and check the completed Apply result before
claiming settings applied. Missing/invalid configuration does not silently become
a successful operation. No new disk probes, repairs or sensor collection changes
are introduced by this UI cleanup.

## Installer checks

1. Open each Configure dialog and its **?** help. Check keyboard navigation,
   light/dark themes, and 100/150/200% DPI for clipped controls.
2. With PawnIO missing, Temperature must still prompt for the official signed
   driver. Cancel must not enable LHM. With it installed, the compact panel should
   show LHM's effective normal value and PawnIO status; Close changes nothing.
3. Check SMART with automatic, explicitly disabled and manual configurations.
   Closing preserves everything; enabling discovery removes only the empty disable
   entry, retaining manual devices/exclusions/intervals and existing pending edits.
4. Run Check drives. Passed rows should be compact and expandable; warnings and
   unavailable/virtual results must not be hidden. A VM's virtual disk does not
   establish physical drive or RAID health. Cached and truncated results remain clear.
5. Test agent missing, pending settings, cancelled/failed Apply and successful
   final-state completion. Recheck Power profiles and Proxmox for regressions.

Unit tests and clean builds do not replace installer, physical-drive, RAID, driver
or hardware sensor checks. Those still require explicit user/VM/hardware approval.
