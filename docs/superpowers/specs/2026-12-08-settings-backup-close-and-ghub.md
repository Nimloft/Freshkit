# Settings backup: close apps, complete G HUB, clearer list, more apps

## Asked for
1. Close the selected apps automatically, force-closing them if needed, so their settings can be backed up.
2. List the settings more clearly, in alphabetical order.
3. Support more apps.
4. Back up Logitech G HUB the way `D:\Scripts\GHubBackuperator` does.
5. Any other improvements.

## Behaviour
- **Closing.** Back up, Restore and Copy this PC name the open apps that have a built-in profile in their confirmation. Freshkit asks each one to close (`CloseMainWindow`, so save prompts work), waits 10 seconds, then passes their ids as `-ForceClose`; the engine kills what is left in the same session (never protected system processes or Freshkit) and closes respawning processes again before each rule. Programs that were open are recorded first (top-level process image path, parent from a Toolhelp snapshot, startup-entry arguments for windowless tray apps) and started again through `Host.Launch` when the run finishes, unless they're already running. Previews never close anything; daily backups still skip open apps. Session `CONFIG` profiles, and built-in profiles given extra processes by a session line, are never force-closed (Runner filters the ids).
- **G HUB** (GHubBackuperator): processes `lghub`, `lghub_agent`, `lghub_system_tray`; folders `%LOCALAPPDATA%\LGHUB`, `%APPDATA%\G HUB`, `%APPDATA%\lghub` (mirrored on restore, like the script's delete-then-copy) and `%ProgramData%\LGHUB` (top-level JSON). Caches, crash reports, cookies, `builds` and `depots` are excluded (about 20 MB instead of 1.5 GB). The earlier file rules stay as `legacyRules` so older backups restore. ProgramData writes need administrator rights: those files are staged and copied by one elevated PowerShell that only accepts targets inside the allowed folders and re-checks hashes; declining is reported on the row.
- **Engine fields.** `replace` (mirror a folder rule on restore, only when the backup holds files for it), `legacyRules` (accepted for validation and restore only), `PROGRAMDATA` root (built-in profiles, allowlisted folders, never session rules).
- **Old lists.** `CONFIG` lines that only repeat a built-in profile's current or earlier locations keep the built-in profile (C# `BackupCatalog.Load` and `Runner.ps1`). The catalog's own G HUB lines are removed.
- **List.** Rows are sorted by name and show the short name; the tooltip shows what the profile covers and its locations. Status shows the estimated size ("Settings found · 2.1 MB"); open built-in apps show "Open · closed for backup" instead of needing attention.
- **New profiles (19).** VS Code, PowerToys, Everything, SumatraPDF, Greenshot, Audacity, HandBrake, Spotify, KeePassXC, KeePass 2, Paint.NET, foobar2000, MPC-HC, PotPlayer, HWiNFO, Obsidian, Sublime Text, Ditto, IrfanView. Each leaves out caches, tokens and private data (password databases, clipboard history, VS Code `globalStorage`).

## Limits
- What a reopened app shows (which window, which tab) is up to the app; Freshkit restarts the same program, not its state.
- The elevated copy can't be exercised in tests without a UAC prompt; tests cover its staging, its script parsing and its refusal of targets outside ProgramData.
