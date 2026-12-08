# Freshkit

**Fresh start. Your setup.** Freshkit sets up a new or reinstalled Windows 11 PC in one go: apps, drivers, Windows tweaks and your app settings. It's a single portable EXE, so it runs from any folder or a USB stick with nothing to install.

![Apps page](docs/screenshots/apps.png)

## Download

Get `Freshkit.exe` from [Releases](https://github.com/minimalhandle/Freshkit/releases) and run it.

- Windows 11 (x64), an administrator account and an internet connection for installing apps.
- The EXE isn't code-signed yet, so Windows SmartScreen may warn the first time. Choose **More info → Run anyway**.

## What it does

- **App catalog:** browse 271 apps (including emulators, mod managers and game-streaming tools such as RetroArch, Dolphin, PCSX2, Vortex, r2modman and Sunshine) in compact rows with searchable descriptions, source names and installed status. Filter by category or start with a profile. **Add apps** searches winget, Chocolatey, the Microsoft Store and GitHub releases. Apps that need another app (such as OpenRGB plugins) tick it for you.
- **Installation options:** hover over an app row to check its latest available package version. Open the gear to choose an edition, language, package variant or Build Tools workloads. Voicemeeter defaults to Standard and offers Banana and Potato. Revo Uninstaller defaults to Free and offers Pro. Visual Studio 2026 defaults to Community and offers Professional and Enterprise. K-Lite Codec Pack defaults to Standard and offers Basic, Full, and Mega. Freshkit looks up the selected edition's package version, and recipes keep the exact edition you chose.
- **Windows tweaks:** privacy, AI and interface settings and removal of preinstalled apps, powered by [Win11Debloat](https://github.com/Raphire/Win11Debloat). It shows each setting's current state, and you can create a restore point first. It also finds manufacturer utilities and preinstalled trials (HP, Dell, Lenovo, Acer, ASUS, McAfee, Norton and more) and removes the ones you tick.
- **Drivers:** detects NVIDIA, AMD and Intel graphics and AMD chipsets and shows what it will install before it starts. An offline kit can save drivers, Wi-Fi networks and eligible winget installers. Check the kit against your selected apps before reinstalling to see which have cached installers and which need internet.
- **Review before anything runs:** readiness checks, a time and download estimate, and a summary of every change.
- **Progress that survives restarts:** when setup needs a restart, Progress shows the reason and what runs next. Restart from Freshkit or later from Windows. Setup continues after sign-in. Failed items can be retried, and the finish setup checklist gives next steps for verification findings and manual tasks. Save it in the HTML report to keep or share.
- **Updates:** checks winget, Chocolatey, Store and GitHub apps for updates, with optional weekly automatic updates.
- **Settings backup:** shows compact profiles for installed apps with backup support. Use **Close and back up…** to ask selected apps with built-in profiles to exit before saving the ZIP. Answer any save prompts and use the tray menu to quit apps that stay open. Any apps still running appear under **Needs attention** after the backup. Daily backups skip running apps.
- **Reinstalling Windows:** **Capture my current PC** proposes a recipe from installed apps and verified Windows settings. Expand **Grouped entries** to see related package IDs and components. Choose **Prepare reinstall folder** directly in the capture review to save your checked recipe, settings and Steam library locations together. During restore, locate any Steam libraries whose paths changed.
- **Recipes:** save your whole setup as a file and reuse it on any PC (or import one from a link, such as a GitHub gist), compare it with a PC and tick what's missing, or export it for `winget import` / Chocolatey.
- **Light or dark:** follows Windows' app colour mode, and works with screen readers. **Ctrl+1** to **Ctrl+6** switch pages and **Ctrl+F** jumps to search.

| | |
|---|---|
| ![Review setup](docs/screenshots/review.png) | ![Windows tweaks](docs/screenshots/tweaks.png) |
| ![Driver preview](docs/screenshots/drivers.png) | ![Progress](docs/screenshots/progress.png) |
| ![Settings backup](docs/screenshots/settings.png) | ![Installation options](docs/screenshots/app-options.png) |
| ![Light theme](docs/screenshots/light.png) | |

## Where to find things

| To… | Go to |
|---|---|
| Save, load (from a file or link) or compare a recipe, or export for winget/Chocolatey | **Apps → ⋯** (next to Profile) |
| Change an app's language, package variant or options | Select the gear on the app row |
| Prepare for or restore after a Windows reinstall | **Settings backup**, or **Apps → ⋯** |
| Build a recipe from this PC's installed apps and verified settings | **Settings backup → Capture my current PC…**, or **Apps → ⋯** |
| Turn on daily settings backups | **Settings backup → Daily backup** |
| Turn on weekly app updates | **Updates** |
| Remove manufacturer apps and trials | **Windows tweaks → Manufacturer and trial apps** |
| Create or use an offline kit (drivers, Wi-Fi, app installers) | **Drivers & offline kit** |
| Review next steps and save them for later | **Progress → Finish setup checklist** and **Save report…** |

## Good to know

- Run Freshkit from the account you're setting up. When Progress asks for a restart, save any open work and restart when ready. Sign back in to the same account to continue. Keep the EXE and any selected offline kit accessible at the same paths until setup finishes. Cached apps may still need vendor downloads or dependencies. Turn off **Install matching drivers** in Review setup if you only want drivers from the offline kit.
- Freshkit remembers nothing between sessions unless you export a recipe. It never writes files next to the EXE.
- **This PC** in the top bar shows Windows, storage, connection and package manager details. Version lookups use the app's package source and show unavailable when the source can't confirm a version.
- Logs from a setup are kept in `%LOCALAPPDATA%\Freshkit` until you delete them on **Progress**. Backup ZIPs and kits go only where you choose. Wi-Fi exports contain passwords in plain text.

## Command line

```
Freshkit.exe Install setup.freshkit.json   # install a recipe's apps unattended
Freshkit.exe Plan setup.freshkit.json      # preview without installing
Freshkit.exe /?                            # all commands
```

## More

- [Technical reference](docs/technical-reference.md): catalog format, backup rules, limits and building from source
- [Driver support](docs/driver-support.md)

## Licence

Freshkit is released under the [MIT licence](LICENSE). It includes [Win11Debloat](https://github.com/Raphire/Win11Debloat) (MIT) and SVG rendering libraries whose licences are in `vendor/`.
