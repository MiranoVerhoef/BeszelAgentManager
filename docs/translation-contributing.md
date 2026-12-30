# Translation contribution baseline

Status: integration requirements, not an announcement of available languages.
The current application remains English until the localization foundation is
reviewed, tested and merged.

## Existing contribution

[PR #76](https://github.com/MiranoVerhoef/BeszelAgentManager/pull/76), contributed
by KazeLiu, introduces English and Simplified Chinese resources, an MRT-based
lookup layer for the unpackaged WinUI application, a language preference and
independent Inno Setup language selection. Preserve the contributor's credit.

Review baseline: head `55e3aa5819d340c7003b72666e529dc00c2439fc`. At review time,
GitHub reports merge conflicts. It does not cover the newer Features, SMART and
power-profile interfaces, nor this release's migration and diagnostics messages.
These are integration gaps, not defects in the translated wording. This document
does not merge that PR or change its title, description or branch.

## Architecture requirements

1. English (`en-US`) is the canonical source catalog. Use BCP 47 resource locales
   such as `zh-Hans`, not a separate implementation per language.
2. Keep stable resource keys in `Strings/<locale>/Resources.resw`. Translate full
   sentences and retain translator comments explaining context and placeholders.
3. Use one display-only resource lookup for XAML, dialogs, tray menus, accessibility
   labels, tooltips and C# notifications. Missing translations fall back to English.
   A missing English key must be visible in development and must not crash startup.
4. Preserve format placeholders, including repeated arguments, alignment and format
   specifiers. Do not construct sentences by concatenating translated fragments.
5. Translate display text only. Never translate protocol actions, error codes,
   service names, environment names, persisted identifiers, JSON keys, paths,
   `true`/`false`, version strings, hashes or cryptographic trust material. Select
   behavior using stable IDs/Tags, never translated labels.
6. Language changes must not restart/reconfigure the agent or alter its applied
   fingerprint. Save only the language preference against the latest configuration;
   preserve unrelated fields, pending edits, credentials and unknown extensions.
   Invalid existing configuration must not be silently replaced with defaults.
7. Unsupported or malformed language preferences fall back to English. A changed
   preference can offer a manager restart now/later through the shared dialog queue.
   Keep hidden launch, close-to-tray and single-instance behavior intact.
8. Installer language and application language remain independent. Both Bundled
   and Lite ship the same UI resources. Retain upstream `.isl` license/translator
   attribution. External release notes, raw Windows/service errors and diagnostic
   logs can remain in their original language.

Do not silently enable localization by copying translated UI files over English.
Do not merge unrelated update or privileged-service changes as a translation-only
change. Review any necessary configuration-write refactor separately, with focused
tests for concurrency, failed saves, temporary files and per-user debug overrides.

## Coverage and acceptance gates

- Catalog checks: unique keys (including case-insensitive duplicates), valid XML,
  nonempty values, identical English/locale key sets and equivalent composite-format
  placeholders. Check every resource lookup references an existing English key.
- Fallback checks: missing locale/key, unavailable resource subtree and malformed
  language setting do not discard configuration or prevent opening the manager.
- Coverage: Connection, Environment Tables (including search/picker), Features,
  hardware prerequisites, SMART diagnostics, power profiles, Logging, Agent Logging,
  Extra, migration, update/security prompts, tray and installer/uninstaller.
- Save checks: language change during update checks does not overwrite unrelated
  settings; cancelled/failed save does not claim success or lose secrets.
- Layout checks: long translations, 100/150/200% DPI, minimum window size, keyboard
  navigation, accessible labels, light/dark themes and no clipped dialog buttons.
  RTL languages additionally need an explicit directionality/layout review.
- Build checks: Core tests, Debug/Release WinUI builds, Bundled/Lite installers and
  clean-install/upgrade tests. Native resource loading must be tested from the
  installed unpackaged application, not only from unit tests.

These are required gates for integrating the foundation; the catalog/runtime
checks are not claimed to exist on the current English-only branch.

## Issue and pull-request workflow

1. Open a **Translation request** issue with language/BCP 47 locale, scope and a
   willing native-language reviewer. Diagnostics are not required for wording work.
   Use the bug form with reviewed diagnostics for runtime failures instead.
2. Coordinate on that issue to avoid competing catalog copies. Start from the
   current resource foundation once accepted, not an older full-page snapshot.
3. Keep changes to locale resources and language-specific docs/installer messages.
   If a shared English key is missing, add it with the same key across catalogs.
   Describe any required foundation change explicitly rather than hiding it in
   translated code. Link the issue in the concise PR Summary.
4. Maintainer integration branches and PR titles use only the planned version
   number. Existing contributor branches/PR metadata are preserved, not renamed
   retroactively. Use the translation PR template for scope and test evidence.
5. Require native-language wording review plus technical resource/layout checks.
   Publish a test installer with numbered steps and await approval before stable.

Until PR #76 is rebased and the acceptance gates pass, do not claim universal
language support or replace its work with a parallel localization implementation.
