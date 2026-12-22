# Freshkit

<a href="https://nimloft.com/"><img src="docs/branding/nimloft-mark.svg" width="20" height="20" align="absmiddle" alt=""></a> By [Nimloft](https://nimloft.com/)

**Fresh start. Your setup.** Freshkit sets up a new or reinstalled Windows 11 PC in one go: apps, drivers, Windows tweaks and your app settings. It's a single portable EXE, so it runs from any folder or a USB stick with nothing to install.

![Apps page](docs/screenshots/apps.png)

## Download

Get `Freshkit.exe` from [Releases](https://github.com/Nimloft/Freshkit/releases/latest) and run it.

- Windows 11 (x64), an administrator account and an internet connection for installing apps.
- The EXE isn't code-signed yet, so Windows SmartScreen may warn the first time. Choose **More info → Run anyway**.

## What it does

- **App catalog:** browse 272 apps (including emulators, mod managers and game-streaming tools such as RetroArch, Dolphin, PCSX2, Vortex, r2modman and Sunshine) in compact rows with searchable descriptions, source names and installed status. The page opens on the popular apps in each category; **Show more** lists the rest of a category, and **All apps** or a search covers the whole catalog. Filter by category or start with a profile. **Add apps** searches winget, Chocolatey, the Microsoft Store and GitHub releases, and files each app you add under its category. Apps that need another app (such as OpenRGB plugins) tick it for you.
- **Installation options:** hover over an app row to check its latest available package version. Open the gear to choose an edition, language, package variant or Build Tools workloads. Voicemeeter defaults to Standard and offers Banana and Potato. Revo Uninstaller defaults to Free and offers Pro. Visual Studio 2026 defaults to Community and offers Professional and Enterprise. K-Lite Codec Pack defaults to Standard and offers Basic, Full, and Mega. Freshkit looks up the selected edition's package version, and recipes keep the exact edition you chose.
- **Tweaks:** gaming, privacy, AI and interface settings and removal of preinstalled apps, powered by [Win11Debloat](https://github.com/Raphire/Win11Debloat). Gaming covers Game Mode, hardware-accelerated GPU scheduling, mouse acceleration, Game Bar and the High performance power plan. It shows each setting's current state, and you can create a restore point first. **Quick select → Startup apps…** switches programs that start with Windows on or off. It also finds manufacturer utilities and preinstalled trials (HP, Dell, Lenovo, Acer, ASUS, McAfee, Norton and more) and removes the ones you tick.
- **Drivers:** detects NVIDIA, AMD and Intel graphics and AMD chipsets and shows what it will install before it starts. An offline kit can save drivers, Wi-Fi networks and eligible winget installers. Check the kit against your selected apps before reinstalling to see which have cached installers and which need internet.
- **Review before anything runs:** readiness checks, a time and download estimate, and a summary of every change.
- **Progress that survives restarts:** when setup needs a restart, Progress shows the reason and what runs next. Restart from Freshkit or later from Windows. Setup continues after sign-in. Failed items can be retried, and the finish setup checklist gives next steps for verification findings and manual tasks. Save it in the HTML report to keep or share.
- **Updates:** checks winget, Chocolatey, Store and GitHub apps for updates, with optional weekly automatic updates.
- **Copy this PC:** one button finds every installed app, however it was installed (winget, Chocolatey, Store, GitHub or a plain installer), with its settings folder and whether it starts with Windows. Untick anything you don't want, then choose **Copy to folder…**. Freshkit asks before closing the apps it needs to, backs up their settings and can save network or all drivers. After a fresh Windows install, **Restore a copy…** installs the same apps (at the exact versions if you chose to pin them), restores their settings, installs the saved drivers and stops apps that didn't start with Windows before from starting now. Steam libraries on other drives are added back too.
- **Freshkit updates itself:** when a new version is out, a banner offers it. **Update** downloads it from GitHub, checks it and reopens Freshkit.
- **Settings backup:** lists installed apps with backup support alphabetically, with what was found and its size. It covers more than 50 apps, including VS Code, PowerToys, emulators and mod managers. **Back up…** and **Restore** close the selected apps that are open (after 10 seconds to answer save prompts, they are force-closed) and reopen them when finished. Logitech G HUB is backed up completely, the way GHubBackuperator does it. Daily backups skip running apps.
- **Game library drive:** pick a folder such as `D:\Games` and Freshkit sets it up for Steam and Epic and creates folders for GOG and for emulator ROMs and BIOS files.
- **Recipes:** save your whole setup as a file and reuse it on any PC (or import one from a link, such as a GitHub gist), compare it with a PC and tick what's missing, or export it for `winget import` / Chocolatey.
- **Light or dark:** follows Windows' app colour mode, and works with screen readers. **Ctrl+1** to **Ctrl+6** switch pages and **Ctrl+F** jumps to search.

| | |
|---|---|
| ![Review setup](docs/screenshots/review.png) | ![Tweaks](docs/screenshots/tweaks.png) |
| ![Driver preview](docs/screenshots/drivers.png) | ![Progress](docs/screenshots/progress.png) |
| ![Settings backup](docs/screenshots/settings.png) | ![Installation options](docs/screenshots/app-options.png) |
| ![Light theme](docs/screenshots/light.png) | |

## Where to find things

| To… | Go to |
|---|---|
| Save, load (from a file or link) or compare a recipe, or export for winget/Chocolatey | **Apps → ⋯** (next to Profile) |
| Change an app's language, package variant or options | Select the gear on the app row |
| Copy this PC before a reinstall, or restore it afterwards | **Apps → Copy this PC** and **Restore a copy…**, or **Backup** |
| Set up a game library drive | **Apps → ⋯ → Game library drive…** |
| Switch off apps that start with Windows | **Tweaks → Quick select → Startup apps…** |
| Turn on daily settings backups | **Backup → Daily backup** |
| Turn on weekly app updates | **Updates** |
| Remove manufacturer apps and trials | **Tweaks → Manufacturer and trial apps** |
| Create or use an offline kit (drivers, Wi-Fi, app installers) | **Drivers** |
| Review next steps and save them for later | **Progress → Finish setup checklist** and **Save report…** |

## Good to know

- Run Freshkit from the account you're setting up. When Progress asks for a restart, save any open work and restart when ready. Sign back in to the same account to continue. Keep the EXE and any selected offline kit accessible at the same paths until setup finishes. Cached apps may still need vendor downloads or dependencies. Turn off **Install matching drivers** in Review setup if you only want drivers from the offline kit.
- Freshkit remembers nothing between sessions unless you export a recipe. It writes nothing next to the EXE, except while updating itself.
- **This PC** in the top bar shows Windows, storage, connection and package manager details. Version lookups use the app's package source and show unavailable when the source can't confirm a version.
- Logs from a setup are kept in `%LOCALAPPDATA%\Freshkit` until you delete them on **Progress**. Backup ZIPs and kits go only where you choose. Wi-Fi exports contain passwords in plain text.

## Command line

```
Freshkit.exe Install setup.freshkit.json   # install a recipe's apps unattended
Freshkit.exe Plan setup.freshkit.json      # preview without installing
Freshkit.exe /?                            # all commands
```

## More

- [Changelog](CHANGELOG.md)
- [Technical reference](docs/technical-reference.md): catalog format, backup rules, limits and building from source
- [Driver support](docs/driver-support.md)

## Help and support

Ask in the [Nimloft Discord](https://discord.gg/9C76hdZ5qu) or open an [issue](https://github.com/Nimloft/Freshkit/issues). Freshkit is free. If it's useful to you, you can support it on [Ko-fi](https://ko-fi.com/nimloft).

## Privacy

Freshkit sends nothing to Nimloft. The [privacy policy](https://nimloft.com/privacy#more-apps) lists everything it connects to.

## How it's made

AI tools write most of Nimloft's code. We decide what each app should do and test it by hand on real PCs, which has taken hundreds of hours across our apps so far. If something doesn't work as it should, open an [issue](https://github.com/Nimloft/Freshkit/issues).

## Licence

Freshkit is released under the [MIT licence](LICENSE). It includes [Win11Debloat](https://github.com/Raphire/Win11Debloat) (MIT) and SVG rendering libraries whose licences are in `vendor/`.
