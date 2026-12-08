# Plan: Copy this PC, gaming features and a simpler window

1. Gaming backup profiles in `src/payload/Settings.Profiles.json` (11 profiles, whole-word `versionPattern`).
2. Gaming tweaks: `GamingTweaks.cs` (category and ids), `Debloat.AddGaming`, `src/scripts/GamingTweaks.ps1` (state and apply), `TweakState.ps1` merge, `Job.ps1` step.
3. Startup model: `StartupApps.cs` (read, approval bytes, matching), `src/scripts/Startup.ps1` (elevated changes and post-setup rules), `MainUi.Startup.cs` window, `JobSpec.StartupRules`.
4. Copy this PC: `CaptureChoice` gains package key, version and record; `PcCopy.cs` (settings discovery, `::CONFIG` lines, pins); `MainUi.CopyPc.cs` window; `MainUi.Reinstall.cs` writes the version-2 folder and restores it; `ReinstallManifest` v2.
5. Pinned versions: `PcCopy.ReadPins/WritePins`, `SetupRecipe.Validate`, `Runner.ps1` parsing, install module arguments, recipe preview.
6. Game library drive: `GameLibrary.cs` and its window.
7. Declutter `MainWindow.xaml`: header buttons, Quick select menu, merged backup button, shorter tab names; keep hidden proxies for menu targets.
8. Tests: `tests/CopyPcTests.cs` (core runner), Gaming checks in `TweakTests.cs`, `tests/gaming-startup.ps1`, e2e scenario "Copy this PC, restore, startup apps and game library", updated UI tests.
9. Docs: README, technical reference, screenshots. Run `tests\run-all.ps1` and `git diff --check`, then commit.
