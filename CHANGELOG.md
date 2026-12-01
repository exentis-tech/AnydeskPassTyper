# Changelog

## [2.0.0] - 2026-12-01
### Added
- Native Windows app (single exe) replacing the PowerShell prototype.
- Quick bar: always on top and non-activating (doesn't steal focus from AnyDesk).
- One stored credential (username + password), changeable with **✎ Change**.
- *Username + Tab + Password* action.
- Typing restricted to AnyDesk windows (configurable via `AllowedProcesses`).
- Layout-aware typing: AZERTY/QWERTY/QWERTZ, AltGr, dead keys; Unicode mode.
- Validation before typing, focus guard, Caps Lock guard, modifier-release wait.
- DPAPI-encrypted storage, audit log, central HKLM policy.
- MSI installer (WiX), GitHub Actions build and release.
- About window: developed by Marwen Mahmoud, with the project link.

### Removed
- "Press Enter after typing" option.

## [1.0.0]
- PowerShell tray prototype.
