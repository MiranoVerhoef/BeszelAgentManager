# Laptop power profiles

Power profiles are optional and off by default. Configure them under
**Features → Power profiles → Configure...**. Add each setting once in the shared
table and edit **On battery** and **Plugged in** side by side. Rows and the add
picker show the raw environment names, just like Environment Tables. Switches use
**true / false / Use normal** literally: `SKIP_GPU=true` skips GPU collection.
No friendly-name inversion is applied. Existing saved values are unchanged.
The compact Power profiles tile matches the temperature/SMART cards.
The dialog keeps the editable two-column table without explanatory paragraphs or
idle counters. Use **+ Add variable** to open the picker and **?** for help. Faults
and validation errors are still displayed when relevant.
New common switches and intervals get editable paired suggestions; adding a row
does not enable profiles or apply anything until Save. Existing saved values
are preserved. Unlisted/normal values inherit the baseline; removing a row
resets both columns to normal settings.

Example: battery `SMART_INTERVAL=4h`, plugged-in `SMART_INTERVAL=1h`, with
`SKIP_GPU=true` only on battery. Changes can reduce collection activity, but
battery savings depend on hardware and collectors; no particular saving is promised.

## Behavior

- The background service receives native Windows power events and checks the
  current AC/battery status every five seconds as a fallback. It does not launch
  PowerShell, WMI scripts or `sc.exe` for power polling.
- Power source, not charging status, selects the profile. A fully charged laptop
  plugged into AC still uses Plugged in. Windows must report a battery and a known
  source. Missing/unknown power leaves the current environment unchanged.
- Changes require 30 seconds of stable power. Charger flapping and suspend/resume
  reset this window. No power work starts during shutdown or suspend.
- Only a changed effective collection environment causes a write. A running agent
  is restarted through native service control and final state checked. A stopped
  agent gets staged environment values but is never automatically started.
- Equal profiles or values identical to normal settings do not cause restarts.
- Turning profiles off restores normal collection values, independent of whether
  a power source can currently be determined.
- Saving is not the same as completed application: the UI reports the pending
  state and then the service's resulting status. A failed operation attempts to
  roll back the environment, logs a failure and waits five minutes before retrying.
  Shutdown prevents new recovery commands. A mismatched environment pauses
  automation rather than repeatedly overwriting it.

## Logging

Power-profile save requests, service-side saves, automatic transitions and failures
appear in **Logging → Current (app + background service)**, the default live view.
Entries identify their App/Service source. Saving is logged separately from actual
application after the stable-power delay; completion includes the agent's final
state. Selecting an equal profile logs once that no restart was necessary, not on
every poll. No credentials or raw environment values are added to these entries.
Individual app/service files remain selectable and live-refresh independently.
The combined view only reads both files; the service still writes exclusively to
its protected log, including while the UI is closed.

## Normal settings and pending edits

On first setup, the baseline comes from the **currently applied** managed agent
environment, not unsaved or pending Connection/Environment Tables configuration.
Only collection variables are stored; credentials and Hub URLs are not copied
into the power-profile file. Normal **Apply settings** or agent setup updates the
baseline and layers the active profile over it. Configured values remain visible
as normal settings in Environment Tables; Features shows the active power profile.

Profile changes never read pending normal configuration and never write it back.
For example, editing a token without Apply and then unplugging the charger does
not apply the token change. Removing a battery override restores its normal value,
not an assumed default. An empty `SMART_DEVICES` or `NICS` is an explicit collector
disable, not inheritance.

If the applied collection environment was edited outside the manager, automation
pauses. Review and apply normal agent settings before reconfiguring profiles.
Turn profiles off and allow restoration before uninstalling only the background
service; stopping/restarting that service intentionally preserves the last applied
environment. After a service restart, saved profiles and baseline are retained.

## Validation and privileged boundary

- `power.status` accepts no arguments. `power.configure` accepts only validated
  settings and an expected revision; conflicting edits are rejected.
- Fixed collection-variable allowlist, at most 12 overrides per profile,
  256 characters per value, bounded serialized settings and pipe request.
- Credentials, Hub/listen/SSH connection controls, PATH/TEMP, file locations,
  commands and executable paths are not profile options.
- Trailing empty REG_MULTI_SZ terminator entries from NSSM are ignored, never rewritten as
  arguments. Explicit `SMART_DEVICES=` / `NICS=` values remain meaningful disables.
  Internal empty entries, whitespace, malformed names, NUL/CR/LF and unsupported
  variables remain rejected; later entries are never activated across a terminator.
- NUL/CR/LF, duplicate case-insensitive names, unknown JSON fields and unknown
  names are rejected even in disabled profiles. Boolean values use `true`/`false`;
  durations are checked, with SMART_INTERVAL between 1m and 720h.
- Both the UI and broker require PawnIO 2.0+ before enabling an LHM=true profile;
  each effective LHM application checks again.
- Policy, baseline and last-written collection values live in fixed protected
  `ProgramData\BeszelAgentManager.ServiceData\power-profiles.json`, using the
  existing protected-directory/pinned-path controls and atomic replacement.
  Corrupt/unsupported state fails closed for this feature, not the whole service.
  Explicit normal Apply can establish a fresh baseline; a timer never silently
  resets corrupt state or captures an externally modified environment as normal.
- Profile writes, user actions and scheduled mutations share the broker mutation
  gate. No new general-purpose command, path or executable argument is accepted.

## Installer test steps

1. Install the candidate and open Features. Power profiles should be off with no
   overrides; the existing compact temperature/SMART/disk cards should be intact.
2. Configure battery SMART_INTERVAL=4h and plugged-in SMART_INTERVAL=1h, enable
   switching and save. Leave the machine plugged in for 30–40 seconds; inspect the
   resulting Features status and service environment. No routine UAC is expected.
3. Unplug for 30–40 seconds. Confirm battery mode, SMART_INTERVAL=4h, one completed
   restart if necessary and a running agent. Plug in and confirm restoration to 1h.
4. Unplug/replug within 30 seconds. Confirm no unnecessary restart storm. Give
   both profiles identical values and confirm a source change causes no restart.
5. Stop the agent in the manager, switch power source and wait. Confirm values
   are staged while the agent remains stopped. Start it manually and verify the
   staged environment. Do not equate fixture tests with this Windows-service test.
6. Remove one override, or turn profiles off and save. Confirm exact normal values
   return, including removal of a variable that was absent from normal settings.
7. Cancel editing and verify saved profiles did not change. Boolean fields should
   offer true / false / Use normal; use an invalid interval to check refusal without
   mutation. Add one switch and confirm both suggested columns are visible; change
   either independently. SKIP_GPU=true and SKIP_WIFI=true must remain literal true
   values when reopening and saving; the variable picker must show raw names.
   Help should open from **?** without a horizontal scrollbar. Regression coverage still
   rejects invalid booleans and injected/control-character values at the broker.
8. Leave a harmless normal configuration edit pending (do not use a production
   secret for this test). Switch profiles and verify only selected overrides change.
   Then explicitly Apply normal settings and verify the new baseline is retained.
9. Close the UI, switch power, then reopen. Restart the background service and
   reboot; confirm profiles/baseline survive. Suspend/resume should recheck source
   with a fresh stable window. Check shutdown for stray console/crash prompts.
10. A VM/desktop without a reported battery must not automatically change settings.
    Physical charger transitions, sleep/resume, both installer editions and actual
    battery savings still require hardware testing. Core tests cover planning,
    validation, inheritance, unknown power and debounce, not physical hardware.
