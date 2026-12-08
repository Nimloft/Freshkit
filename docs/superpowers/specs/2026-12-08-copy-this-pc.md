# Copy this PC, gaming features and a simpler window

## Goals
1. One button that copies this PC before a reinstall: every installed app, however it was installed, its settings, which apps start with Windows and the drivers worth keeping. After a fresh Windows install one file brings it all back.
2. The five suggested features: gaming backup profiles, gaming tweaks with their current state, startup cleanup, a game library drive and pinned versions in recipes.
3. Fewer buttons on screen, with nothing taken away.

## Copy this PC
- Replaces **Capture my current PC** and **Prepare for reinstall**. It builds on the capture's audit scan (`AuditScan.Scan` with `Capture`, `PcCapture.Propose`), so catalog apps, winget/Store extras and plain uninstall entries (as manual-checklist apps) are all listed.
- `PcCopy` (no UI) finds settings for apps without a built-in profile: candidate folder names from publisher, name and install folder under `%APPDATA%`/`%LOCALAPPDATA%`; shared, oversized (>300 MB), linked and browser-profile folders are skipped with a note. Found folders become `::CONFIG copy-<slug>` lines, so backup and restore use the engine's existing rules.
- Apps with a built-in profile use it (matched by its `versionPattern`).
- Processes to close are the app's running executables under its install folder, plus the built-in profile's own process list. The copy closes them through `BackupAppClose` only after a confirmation that names them.
- Startup state: `StartupApps.Read` (Run keys for HKCU, HKLM and 32-bit, both Startup folders, `StartupApproved` state). Apps with no enabled entry go to the manifest's `StartupOff` list as name and install-folder name; after setup `Startup.ps1` switches off new matching entries.
- Drivers: optional `KitExport.ps1 -Mode Network|All` into `<folder>\Kit`, recorded as `DriverKit` in the manifest. Restore sets `Engine.KitDir`, so the existing kit stage installs them first.
- Manifest version 2 adds `DriverKit` and `StartupOff`; version 1 still parses.
- Detection stays read-only: the scan closes nothing; closing happens only after **Copy to folder…** and its confirmation.

## Features
- **Gaming profiles:** 11 new built-in backup profiles (Dolphin, PCSX2, DuckStation, PPSSPP, Cemu, RetroArch, xemu, Vortex, r2modman, Steam ROM Manager, Special K), with whole-word name patterns.
- **Gaming tweaks:** a Gaming category moves Win11Debloat's Game Bar and mouse acceleration toggles there and adds Freshkit's Game Mode, GPU scheduling and High performance power plan (`GamingTweaks.ps1`). Detection reports Unknown for missing values. Job.ps1 applies them in their own step and runs Win11Debloat only when vendor work remains.
- **Startup cleanup:** a Startup apps window (Tweaks → Quick select) with a switch per entry. User entries change directly, all-users entries in one elevated `Startup.ps1 -Changes` call. Values are written like Task Manager does, never deleted.
- **Game library drive:** Steam library folder plus `libraryfolders.vdf`, Epic's `DefaultAppInstallLocation` (with a backup copy, only while the launcher is closed), and GOG and emulator folders.
- **Pinned versions:** `::BEGIN_PINS`/`::PIN key|version` in the recipe. Runner.ps1 attaches the version to matching winget or Chocolatey entries, and the install module passes `--version` (and `--allow-downgrade` for Chocolatey). GitHub apps can't be pinned.

## Decluttering
- Apps header: **Copy this PC**, **Restore a copy…**, **Add apps**. Scan and Game library drive move to the **⋯** menu.
- Tweaks: one row with search, **Quick select** (Recommended, Gaming, Privacy, AI, Clear all, Startup apps, Win11Debloat) and Refresh.
- Backup: **Close and back up** merges into **Back up…**, which offers to close apps. Preview becomes a ghost button.
- Shorter tab names: Apps, Tweaks, Drivers, Progress, Updates, Backup.

## Limits
- Startup rules run once after the app installs. Apps that add a startup entry on first launch, or a setup that restarts Windows partway, need the Startup apps window afterwards.
- Settings found by folder name are a best guess; the copy window shows each folder and size so the user can untick it.
- GOG Galaxy's install folder can't be set from outside the app.
