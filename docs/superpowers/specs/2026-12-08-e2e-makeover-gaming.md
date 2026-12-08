# End-to-end tests, brand makeover and gaming apps

## Goals
1. A test suite that drives the real window end to end: every page, button, switch, list and text box, with outcomes checked, and that fails when a new control is added without a test.
2. A fresher look that matches the logo, without changing layouts people already know.
3. More of the popular open-source gaming tools in the catalog.

## End-to-end suite
- `tests/E2eTests.cs`, run by `tests/run-e2e.ps1`, compiles the app with build.ps1's own response file (same sources and resources) and builds `MainUi` with its real constructor. The window is shown off-screen, so `Loaded`, layout and templates are real.
- Controls are clicked through `ButtonBase.OnClick`, so ToggleButtons toggle and hidden or disabled controls can't be clicked. Buttons that only exist as menu targets are reached through the **⋯** menu.
- Sandbox: `Engine.DataDirOverride`, `Engine.ResumeRootOverride` and `Engine.RunOnceKey` move all state to a temp folder and a test registry key. `WebRequest.DefaultWebProxy` points at a closed local port, so HTTP fails fast.
- Outside-world seams (always null in the app): `Proc.CaptureHook` / `StreamHook` / `ElevatedHook` answer processes; `Host.LaunchHook`, `OpenFileHook`, `SaveFileHook`, `FolderHook` and `ModalHook` answer shell launches, pickers and tool windows. Elevated jobs record their `job.json` and answer "UAC declined" by default, which exercises the real clean-up path.
- Synthetic engine files (a `runs\<id>.json` report and a `state.json` awaiting restart) drive Progress, Retry, Resume, Restart and Cancel.
- Gates: every named `ButtonBase`, `TextBoxBase` and `Selector` in MainWindow.xaml is exercised; every named button has a click handler; the real RunOnce value and the real data folder are unchanged; the sandbox is removed.
- CI: `.github/workflows/ci.yml` runs `run-all.ps1`, a portable-EXE `List <recipe>` smoke test from an empty folder, and uploads rendered screenshots.

## Makeover
- Accent moves from periwinkle to the logo's teal (`#5EEAD4`), with a teal-to-sky gradient on primary buttons and a soft glow. Light mode keeps contrast through new pairs in `Theme.Fixed`.
- Navigation tabs become pills with Segoe Fluent icons (`Tag`). The open tab is tinted teal. The header has a brand-gradient hairline, and the workspace has a faint teal glow.
- Tweak rows: "Next setup" is muted unless the tweak is picked, and "Current: Applied" is green.
- Shortcuts: Ctrl+1 to Ctrl+6 open pages, and Ctrl+F focuses the app or tweak search. Shortcuts are ignored while a sheet or dialog is open.

## Catalog
24 winget packages, each checked with `winget show` and `tools/check-catalog.ps1`: RetroArch, Dolphin, PCSX2, DuckStation, PPSSPP, Cemu, xemu, melonDS, mGBA, ScummVM, Steam ROM Manager, Vortex, r2modman, Modrinth App, ATLauncher, itch, Sunshine, Special K, CapFrameX, FanControl, LibreHardwareMonitor, AntiMicroX, HidHide and OpenTabletDriver. Logos come from each project's GitHub organisation or repository.

## Limits
- The e2e suite checks what Freshkit asks Windows to do (job files, runner arguments, launches). It does not run the PowerShell engine; the payload tests cover that.
- The CI run on hosted runners hasn't been observed yet; it uses the same commands that pass locally.
