# Plan: settings backup close, G HUB and profiles

1. Engine (`Settings.Core.psm1`): `Assert-SettingsRule` with the `PROGRAMDATA` allowlist, `Get-SettingsAllRules` (`legacyRules`), `Stop-SettingsApps`, `-ForceClose` on backup and restore, `replace` mirroring, staged ProgramData copy (`Invoke-SettingsElevatedCopy`, `Get-SettingsElevatedCopyScript`, injectable `-ElevatedCopy`). Plumb `-ForceClose` through `Settings.ps1` and `Runner.ps1` (shipped, un-overridden ids only; no `PROGRAMDATA` in session rules).
2. App: `BackupAppClose` snapshot/request/reopen with test hooks; Backup, Restore, setup restore and Copy this PC pass `ForceClose` and reopen; shared confirmation text.
3. G HUB profile per GHubBackuperator; drop the catalog's G HUB `CONFIG` lines; keep old lines working by the repeat rule in C# and Runner.
4. List: alphabetical, short names, sizes, open-app status; `PROGRAMDATA` in discovery roots.
5. 19 new profiles.
6. Tests: `tests/settings-force-close.ps1` (new), `settings-roundtrip.ps1` (old G HUB lines), `CoreTests` (repeat rule, ProgramData rejection, short names, size), `E2eTests` (close prompt, `-ForceClose`, reopen, nothing open). Docs: README, technical reference. Full `run-all.ps1`, `git diff --check`, commit, build.
