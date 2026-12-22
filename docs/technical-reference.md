# Freshkit technical reference

Detailed behaviour, file formats and limits. For an overview, see the [README](../README.md).

Freshkit is a standalone portable Windows 11 setup app. Copy **only `Freshkit.exe`** to another PC or USB drive. The UI, app catalog, backup definitions, install engine, helper scripts, Win11Debloat and icon are embedded. It uses the .NET Framework 4.x and Windows PowerShell 5.1 supplied with Windows; app installation needs internet access.

## Built-in catalog

`src/Freshkit.lists.txt` holds the catalog that is embedded at build time. `::DISABLED` lines are listed but unticked, and a `::GROUP Name` line files the packages below it under that Apps page category. The format still accepts `::PACKAGE`/`::WINGET`/`::GITHUB` lines for ticked entries (a recipe or **Edit list** can use them), but the built-in catalog uses none. Apps added from search, from **Add apps found on this PC** or by **Copy this PC** are filed under a category: the built-in category for a known ID first, then keywords in the app's name and search description (for example "web browser", "video editor", "password"). The line goes at the end of that category's `::GROUP` in the right section, and a new `::GROUP` is started when the section has none. Apps that match nothing go above the first group. A line outside any group (from a recipe, a restored copy or an older build) is filed by the same guess when the list is shown, and appears under Other only when nothing matches. The search description of an app added this session is kept in memory for its row and for that guess; it is not saved with the list.

**Popular apps view:** the Apps page opens on **Popular apps**: each category shows its popular apps (`PopularApps.Keys` in `src/app/Data.cs`, three or four per category) plus any app that is ticked. **Show N more** in a category's header lists the rest of it until **Show fewer**; that choice lasts for the session. **All apps**, a single category, **Selected** and any search show every matching app, and clearing the search goes back to the view you were on.

- **Nothing ticked by default:** Freshkit opens with an empty selection. Pick apps yourself, start from a starter profile, or import a recipe.
- **What's listed:** every app from ninite.com. Architecture variants are folded into one x64 entry (Freshkit targets Windows 11 x64), and the Node.js 22/24 entries become *Node.js LTS* next to the existing *Node.js Current*. Streaming, audio and PC-tuning apps are also listed unticked: Voicemeeter, Elgato Stream Deck, Elgato Studio, Elgato 4K Capture Utility, MSI Afterburner (Guru3D's official build, without the Norton offer that MSI's website installer adds), RivaTuner Statistics Server, Ludusavi, Microsoft 365 Apps, Windows Terminal, Rustup, the OpenRGB Effects Plugin (needs OpenRGB) and Visual Studio Build Tools 2026. Common new-PC apps from their publishers' winget packages are listed too: browsers (Opera GX, Zen, LibreWolf, Tor Browser), game launchers and tools (GOG GALAXY, EA app, Ubisoft Connect, Battle.net, Xbox, Minecraft, Prism Launcher, CurseForge, Heroic, Parsec, Moonlight), peripheral software (Corsair iCUE, SteelSeries GG, Logi Options+), media (Plex, Kodi, Jellyfin, PotPlayer, MPC-HC, Shotcut, Kdenlive), notes and documents (Notion, Obsidian, Joplin, ONLYOFFICE, calibre, Kindle), system tools (CPU-Z, GPU-Z, HWiNFO, CrystalDiskInfo/Mark, Rufus, Ventoy and more), developer tools (PowerShell 7, Visual Studio 2026, JetBrains Toolbox, Android Studio, Go, Postman, VSCodium), VPNs (Proton VPN, NordVPN, Mullvad) and cloud apps (Proton Drive, MEGA, Nextcloud). Medal.TV, Razer Synapse and DBeaver have no winget package, so they aren't listed. Build Tools installs the C++ build tools workload (`Microsoft.VisualStudio.Workload.VCTools` with recommended components); change the workloads under its Installation options. VB-CABLE has no winget or Chocolatey package, so it isn't in the catalog. The NVIDIA App installs from winget's Store source (`XP8CLZL93F5Z4P`) but isn't in Microsoft's public Store catalog, so the catalog health check can't verify it; add it from search or a recipe instead. Personal picks belong in a recipe or a session profile.
- **Sources, winget first:** each app uses winget when the publisher's winget package is as new as Chocolatey's (162 apps, including 4 Microsoft Store apps; e.g. Firefox via Mozilla's `Mozilla.Firefox`; other languages are chosen under Installation options), otherwise Chocolatey (83). GitHub releases add 2. Chocolatey is kept where it is newer, where versions can't be compared, for all runtimes, for install-order pairs (OpenRGB/PawnIO, Streamlink/Twitch GUI), for Spotify (its installer refuses to run as administrator) and for Python 3 (winget pins one minor version). The reviewed mapping is recorded in `tools/winget-migration.json`. Within each category apps are listed alphabetically, whatever their source.
- **Microsoft Store apps:** apps that are Store-only or clearly newer there (WhatsApp, Blip, iCloud) are `::WINGET` entries using Store product IDs (`9…` or `XP…`); the engine installs those from winget's `msstore` source. Search reads Store versions and logos from Microsoft's public Store catalog, and version comparison skips date-style versions (2026.1109) against semantic ones (11.42) so a lookalike or differently-versioned listing isn't wrongly preferred. The Store is a last resort: search uses it only when it is the only source, or when its release is newer at the major/minor level; same or unknown versions keep the regular installer (e.g. Spotify, ChatGPT and Windows App come from winget). GitHub projects are never merged with same-named apps from other sources.
- **GitHub releases:** `::GITHUB owner/repo|Display name|Optional silent arguments` installs the latest release's installer. Freshkit prefers an x64 or architecture-neutral `.msi`, then a `setup`/`install` `.exe`, skipping ARM, 32-bit and portable builds. It verifies the download's size and GitHub's SHA-256 digest when one is published, and records the Authenticode status in the log. MSI, NSIS and Inno Setup installers are run silently automatically; any other installer type needs its silent switches as the third field. The display name must match Installed apps, which is how Freshkit detects an existing install. GitHub releases aren't reviewed by a package repository, so add projects you trust. Sleekmeeter and Afterclip are included this way, unticked.
- **Starter profiles:** *essentials*, *gaming*, *developer* and *office & family* in the Profile picker, and as buttons on the Apps page while nothing is ticked (dismiss with ×; it stays hidden until Freshkit restarts). They omit `tweaks=`/`remove=`, so applying one changes only the app selection.
- **App dependencies:** `::REQUIRES app|needed,needed` lines (in `::BEGIN_REQUIRES`) use selection keys (`choco-id`, `winget:Id`, `github:owner/repo`). Ticking an app also ticks what it needs, including what those apps need, and the activity log says so. Unticking never cascades, and profiles, recipes and **Select all** apply exactly what they list. Built in: OpenRGB Effects Plugin → OpenRGB → PawnIO, and Streamlink Twitch GUI → Streamlink.

## Session-only customization

Freshkit never automatically reads or creates `Freshkit.lists.txt` or `FreshkitKit` beside the EXE. App additions/removals, edited rules and saved profiles last until the app closes. Reopening loads the embedded list with nothing ticked. The **⋯** menu next to Profile holds **Edit list** (an in-app session editor), **Reset** (restores the built-in list) and session profile commands.

An active install keeps a temporary snapshot of its exact selection so it can continue after a restart and retry failures. That snapshot is job recovery data, not persistent preferences for the next setup.

**Copy this PC** (**Apps → Copy this PC**, or **Backup → Reinstalling Windows?**) reads the installed-app inventories, current tweak state, startup entries and running processes in the background. Nothing is closed or changed while it looks. It proposes apps supported by package or repository evidence, and includes exact IDs reported by the built-in winget and Store sources even when they are absent from Freshkit's catalog. Visible uninstall entries without confirmed packages go in the recipe's manual checklist, so every installed app is listed however it was installed. Windows choices require all features in one option to be verified.

The list is then tidied (`src/app/CopyList.cs`) so it shows what a person installed, once each:

- **Not copied**, listed with the reason under *Not copied* at the end: parts of Windows (Windows App Runtime, UI.Xaml, VCLibs, App Installer, Edge, OneDrive, GameInput, Xbox and similar), dependencies that the apps needing them install (Windows SDK parts, Visual Studio components such as `vs_…`, maintenance and update services, Python's MSI parts), driver software from AMD, NVIDIA, Intel, Realtek and similar (the Drivers step installs current versions), and games whose uninstall entry belongs to Steam, Epic, Ubisoft, Amazon or GOG Galaxy (reinstall them from the launcher).
- **Bundled:** every Visual C++ redistributable becomes one *Visual C++ runtimes (all versions)* row. Every .NET runtime becomes one *.NET runtimes* row that installs one package per major version found; .NET entries with no package are left to the apps that need them.
- **Merged:** entries for one app become one row; the row says how many related entries it covers and its tooltip lists them. That covers a package and its uninstall entry (same name, or a longer name with the same version, such as *PuTTY release 0.85 (64-bit)*), LTS and Current packages of one install, and the same app found through two package sources. Two sources that report different versions (a self-updating app) show no version and aren't pinned. Different versions from one source, such as Python 3.12 and 3.13, stay separate.
- **Variants:** an installed language, edition or version of a catalog app (Firefox en-GB, Voicemeeter Potato, Build Tools 2022) is that catalog row switched to the variant, as **Installation options** would switch it, never a second app.

For each app it then looks for settings:

- An app with a built-in backup profile (matched by the profile's uninstall-name pattern) uses that profile.
- Other apps are matched to a folder under `%APPDATA%` or `%LOCALAPPDATA%` named after the publisher and app (`Publisher\App`), the app, its install folder's name or the app without spaces. The first folder with files wins in each root. Shared folders (`Microsoft`, `Packages`, `Programs`, vendor driver folders and so on), the app's own install folder, browser profiles (`User Data`), folders containing links and folders larger than 300 MB are skipped with a note. Files matching the engine's default exclusions (logs, temp files, caches, cookies and saved logins) aren't counted. Found folders become `::CONFIG copy-<name>|<Display name>|<Root>|<Path>|<processes>` lines in the copy's recipe, so backup and restore use the same rules as hand-written ones. Processes are the app's running executables under its install folder.
- An app **starts with Windows** when an enabled entry in the Run keys (per user, all users and 32-bit) or a Startup folder matches its name or runs from its install folder. Apps that don't start with Windows are recorded by name and install-folder name.

Untick any app or setting, choose the options, then **Copy to folder…**. Freshkit lists the apps it will close and asks first (up to 30 seconds for save prompts; apps still open are skipped), warns when the folder already holds a copy or is on the Windows drive, then writes:

| File | Contents |
|---|---|
| `setup.freshkit.json` | The checked apps, Windows settings and added settings rules, with pinned versions when **Pin exact versions** is on. |
| `settings-backup-….zip` | Settings of the ticked apps (when **Back up app settings** is on). |
| `Kit\` | Network drivers, or all third-party drivers, exported with `pnputil` (administrator permission is asked). |
| `freshkit-reinstall.json` | Version 2 manifest: recipe, backup, `DriverKit`, Steam libraries off the Windows drive and `StartupOff` (apps that didn't start with Windows). |

**Use as my selection** applies the checked results to this session without writing anything.

After reinstalling, **Restore a copy…** (Apps, or Backup) opens `freshkit-reinstall.json`, previews the recipe like Import, applies it, fills in the settings backup and the saved driver kit for Review setup and opens the review. The setup job installs saved drivers first. After the app installs succeed, it switches off new startup entries that match apps listed in `StartupOff` (the same name and folder rule, in `src/scripts/Startup.ps1`). Apps that add a startup entry only the first time they run can be switched off later in **Tweaks → Quick select → Startup apps…**. When setup has to restart Windows partway, this step can be missed; check Startup apps afterwards. Version-1 folders made by older versions still restore. The optional `ManualApps` field is compatible with older recipes.

**Pinned versions:** a recipe can hold a `::BEGIN_PINS` section with `::PIN <key>|<version>` lines (`winget:<Id>` or a Chocolatey package ID). Pinned winget apps install with `--version`, and Chocolatey apps with `--version=` and `--allow-downgrade`. Setup leaves an already-installed pinned app at its version instead of upgrading it. Pins live in the recipe only, so the **Updates** page and weekly updates still offer newer versions. GitHub apps always install the latest release, so they can't be pinned. Versions are limited to letters, digits and `.+_-`.

**Explicit setup recipes:** use **⋯ → Export setup recipe…** to save the current catalog and selected apps, Windows tweaks/removals, restore-point/Edge options and backup-profile selections as a `.freshkit.json` file. **Import setup recipe…** validates the file and previews the selected apps, source IDs and installer arguments before **Apply to session**. Import only changes selections; use **Review setup** to start installation. Recipes contain definitions and selections, not settings-backup contents or driver/Wi-Fi kits. They can include custom paths and installer arguments, so review them before sharing. Freshkit never automatically reads a recipe on startup.

The same import action accepts winget export JSON from the built-in `winget` and `msstore` sources. It replaces the app selection and adds missing IDs to the session catalog, preserving current Windows and backup selections. Version pins are ignored; setup uses current releases. Custom package sources and malformed files are rejected before changing the session.

**Steam libraries after a reinstall:** when setup from a PC copy finishes, the saved Steam libraries that still exist are added to Steam's `steamapps\libraryfolders.vdf` (the previous file is kept as `libraryfolders.vdf.freshkit-backup`), so Steam finds installed games on its next start instead of downloading them again. If Steam is running, missing or the file can't be written, the activity log explains how to add the folders in Steam's Storage settings; setup isn't affected. Freshkit reads the folder only when you choose it.

**Export for winget / Chocolatey:** **⋯ → Export for winget / Chocolatey…** saves the ticked apps for PCs without Freshkit: `<name>.winget.json` for `winget import -i` (winget and Microsoft Store apps) and `<name>.packages.config` for `choco install <file> -y` (Chocolatey apps, with their package parameters). GitHub releases aren't included, and winget import can't carry installer overrides; the export lists both. Freshkit can import the winget file back.

**Your own setup as a recipe:** keep Freshkit's defaults neutral and put personal choices in a recipe: select apps (including ones added from search), Windows tweaks such as *Disable Fast Startup*, removals and backup profiles, add your own `::CONFIG` backup rules with **Edit list**, then **Export setup recipe…**. The recipe carries the whole session catalog, so custom apps, installer options and backup rules travel with it. Applying a recipe also adds built-in apps its catalog lacks (for example apps added to Freshkit after the recipe was exported), unticked, with any missing dependencies and starter profiles. A version the recipe chose, such as Build Tools 2022, isn't joined by the default version.

**Integrated tweak controls:** opening **Windows tweaks** starts a read-only background check of the embedded Win11Debloat registry definitions. Each control separates its **Current** state from the selected **Next setup** action. Detection never selects changes for you. Confirmed current settings stay selected in profiles and recipes but are skipped when building a job; unknown or different settings remain pending. The setup review lists what will apply and what will be skipped. Registry state cannot prove every action's side effects: telemetry, Bing, Copilot, optional Windows features, Widgets and Store search suggestions remain Unknown when the complete action cannot be verified. **Refresh detection** also refreshes removable-app installation state without elevation.

**Installation options:** right-click an app card and choose **Installation options…**. The editor distinguishes Chocolatey package parameters, winget installer overrides and GitHub installer arguments; winget and GitHub EXE overrides must include the installer's silent switches, GitHub MSI properties are appended to the fixed silent invocation, and Store apps take no overrides. Arguments are saved to this session's catalog, appear in setup review, and travel with recipes and job/restart snapshots. Package sources and download URLs can't be changed here. Firefox offers verified language choices, including separate winget locale packages. Chocolatey Firefox offers shortcut and maintenance-service options; Chocolatey Git offers shell-integration and Git LFS options. The editor previews the package and arguments that will be saved, preserves custom advanced arguments, and provides **Reset defaults**. Locale changes also update selected session profiles; duplicate package identities are rejected before changing the catalog. These options configure the next installation request; an existing installation may retain its language or components. **Visual Studio Build Tools** shows its workloads as checkboxes (C++, .NET desktop, MSBuild, web, Node.js, WinUI, .NET MAUI, Linux C++, data, Azure, Office and extension build tools) plus *Include recommended components*; they become `--add` arguments after the silent switches, and other custom arguments, such as single `--add` components, are kept. The catalog default is the C++ workload with recommended components. **Version** picks another version of the same app where several exist: Visual Studio Build Tools 2026, 2022 or 2019 (winget), and Python 3 latest, 3.14, 3.13, 3.12 or 3.11 (Chocolatey). Switching renames the entry (e.g. *Visual Studio Build Tools 2022*), keeps the chosen workloads (.NET MAUI maps to its 2022 ID) and updates profiles and dependencies that name it. Build Tools 2019 has no workload checkboxes; add its workloads as `--add` arguments. Runtimes that install side by side (.NET, Java, Visual C++) stay separate entries.

**Edition** selects a separate winget package for Voicemeeter, Revo Uninstaller, or Visual Studio 2026, or a Chocolatey package for K-Lite Codec Pack. New sessions default to Standard, Free, Community, and Standard respectively. The row shows the chosen edition under one app name, and installation options check that edition's latest available package version. Existing recipes keep their exact package IDs.

**Driver preview:** **Drivers → Scan hardware** opens a read-only preview of detected hardware, installed Windows driver versions, proposed packages, available package versions and manufacturer support links. Driver installation opens the same preview before explicit continuation. Setup review also scans before starting with drivers enabled. Windows driver and Chocolatey package versions use different numbering and are never treated as an update comparison. Missing inventory or metadata is shown explicitly; execution still validates supported hardware.

The preview shows one card per proposed installer, so AMD chipset devices sharing a package appear together. Expand **Devices covered by this proposal** to see every device, hardware ID and installed driver version. Different installers and hardware without a reviewed automatic package remain separate. Setup review summarizes installers and device counts.

**Preflight checks:** setup review runs read-only checks for system/temporary drive free space, standard Windows pending-restart signals, required source HTTPS endpoints, winget availability and running apps named in the chosen settings backup. Results show warnings and suggested actions, with **Recheck** and a Windows Storage settings link when space needs attention. Passed checks collapse into a short list. Checks never reboot, close apps or repair sources. Starting waits for checks to finish; results older than two minutes require rechecking. Warnings can be reviewed and continued. Source connectivity does not guarantee individual package availability; disk guidance (5 GB system / 2 GB temporary space) is a heuristic, not a download or installed-size estimate. The install/restore engine retains its own validation.

**Setup comparison:** **Apps → Compare** checks the current selected apps, Windows settings/removals and backup profiles against this PC. **Profile ⋯ → Compare recipe with this PC…** reads a saved Freshkit recipe or supported winget export without importing it. Results distinguish verified presence, missing apps, different settings, unavailable/running backup settings and unknown evidence. Comparison uses the loaded recipe's own backup definitions and never changes the active catalog, selections or Windows settings. **Only show items needing attention or confirmation** filters results; clear it to see verified checks. **Recheck** captures fresh evidence. When apps are reported **Missing**, **Select N missing apps** replaces the Apps selection with just those apps (on the compared recipe's catalog, so its installer options come too) and leaves Windows and backup selections alone. Apps with Unknown status are never ticked this way.

**Setup estimate:** setup review shows a rough time range and download size for the selected apps, from typical installer sizes plus known figures for large ones (Visual Studio Build Tools, Microsoft 365, Docker Desktop and others). **Check download sizes** asks winget for each selected winget app's installer URL and reads its size from the download server (a HEAD request; nothing is downloaded or installed). Measured sizes replace typical ones. Chocolatey and Store sizes stay typical.

**Post-setup verification:** after setup and any settings restoration finish, Progress automatically checks the original requested apps, actual Windows changes, present-device problem codes and pending restart signals. Terminal failures before an engine report also receive verification. Original targets survive targeted retries and restart recovery. **Finish setup checklist** opens the results. **Verify again** repeats the read-only scan. Reports remain available for the current session and do not create a persistent setup history.

**Finish setup checklist** shows the verification results with next steps. Device problems lead to Device Manager, pending servicing to Windows Update, and skipped settings restores to the targeted retry flow. Manual app entries and relevant Windows settings are included in the HTML setup report.

When a saved Steam library path is missing, restore offers a folder picker before applying the recipe. A replacement folder must contain `steamapps`. Freshkit writes the resolved paths to Steam after setup, when Steam is closed, and keeps the previous VDF as a backup. Progress offers a retry if Steam is running or an available library could not be added.

Desktop jobs stop at a saved restart checkpoint until the user restarts Windows. Progress shows the checkpoint reason and next queued item. Desktop continuation starts at same-account sign-in even while offline. Legacy command-line runs retain their automatic restart behavior.

The offline-readiness view on Drivers and Review uses the same manifest and silent-install checks as the installer. Review reflects selected upgrades, which still use their online package source. Cached operations may require dependencies or vendor downloads. Winget/GitHub-only desktop jobs with matching-driver installation turned off skip Chocolatey bootstrap. A cached desktop installer can use its local uninstall registration even when App Installer is unavailable.

App verification checks local package/uninstall registration, not whether an app launches, is the latest release, or accepted its installer arguments. GitHub needs a confirmed repository identity. Name-only desktop matches require a complete registry inventory. Store products lacking an exact local identity remain Unknown. Unsupported tweak effects remain Unknown; app-removal checks cover the current user's inventory. Device checks label disabled hardware separately from missing drivers and do not compare INF and installer package versions. Partial, inaccessible, translated or truncated inventories are explained rather than treated as successful checks.

Each tweak section offers **Select all** and **Clear** for its displayed controls. Mutually exclusive settings use the first supported option when selected, matching Win11Debloat's bulk-selection behavior. **Quick select** offers the vendor's **Privacy and suggested content** and **AI features** categories without changing other categories. Under Remove preinstalled apps, **Only show installed apps** matches exact Appx package names or winget IDs, including aliases. Filtering preserves selections; the count warns about hidden selections. Unknown inventory results remain visible and are explained in the detection status.

**Graphics drivers:** AMD Adrenalin support is retained and tested; reviewed Intel Arc A/B and Core Ultra Series 1/2 device IDs now use the current Intel graphics package. NVIDIA graphics use NVIDIA's full installer, so NVIDIA App gets all its components (PhysX is still left out); a PC set up by an earlier Freshkit version, whose NVIDIA App only shows "There was a problem with NVIDIA App", is repaired on the next run. Hybrid systems can select multiple matching vendors. That includes the small Radeon graphics built into desktop Ryzen 7000/9000 processors next to an NVIDIA or Intel card: it gets AMD Software too, because Windows Update doesn't reliably supply its driver and AMD offers no silent driver-only install. Without it, Device Manager shows the built-in graphics as a Microsoft Basic Display Adapter with a warning. A driver counts as installed only when Windows' own uninstall entry shows it, at the same version Chocolatey recorded for NVIDIA and AMD Software; an installer cut short by a crash or power cut is reinstalled rather than reported as installed. After installing any driver, setup restarts Windows once before installing apps, so the new drivers load cleanly. Older or unreviewed Intel adapters receive OEM/Intel driver-selection guidance. AMD's existing vendor-based detection does not establish compatibility for every legacy/workstation/OEM GPU. See [driver support and verification limits](driver-support.md).

The selected **Modular F** logo is used by the sidebar and multi-size Windows icon. Artwork, alternatives and generation prompts are retained under `src/freshkit-logo.png` and `docs/logo-concepts/`; `tools/make-icon.ps1` packages the selected PNG into `src/app.ico`.

The sidebar slogan is **Fresh start. Your setup.** Its **This PC** panel shows Windows edition/release, a separate build/revision line, architecture, system-drive free space, Chocolatey, winget availability and connection state. Details wrap, and navigation can scroll in shorter windows. Builds notify Explorer about the changed executable; use `powershell -ExecutionPolicy Bypass -File build.ps1 -RefreshIconCache` when Windows has retained an older cached icon. This sends Shell notifications without deleting cache files or restarting Explorer.

**Installed app identity:** GitHub projects require their repository URL in Windows' uninstall metadata or an explicit association with a particular uninstall entry. A name or release-version coincidence is insufficient. Search displays **Possible match · Link installed app** for an unambiguous name-only match; confirm the publisher/version and exact repository before linking. Links are stored on this PC in `%LOCALAPPDATA%\Freshkit\installed-identities.json`, separately from session selections, and are invalidated if the registration's stable metadata changes. Successful GitHub installs record this association for later updates. Unconfirmed projects are excluded from automatic updates and reported as needing confirmation. A GitHub app with no installed match at all is installed normally, even when app upgrades are turned on.

Search displays results as each source completes, cancels outstanding requests when replaced or closed, and uses a shared 30-second deadline. Unavailable or timed-out sources produce an incomplete-search notice. Update sources run concurrently; failed checks remain visible even when no updates were found. Successful results from a partially failed source are retained. GitHub release metadata expires after five minutes and update checks fetch it afresh. The versioned icon cache ignores older images that may have been attributed by display name.

Large weekly-update payloads are compressed inside the scheduled command, retaining GitHub updates without companion scripts. Re-enable weekly updates to replace an existing task with the current updater; building the EXE does not modify scheduled tasks.

**Background progress:** while a setup runs, the Freshkit taskbar button shows its progress. The bar is green with the share of apps and drivers finished, moves continuously during preparation stages, turns yellow while waiting for a restart and red if the install stops. Once at least two packages have finished and 30 seconds have passed, Progress adds a rough time left (for example *about 6 minutes left*). The estimate uses the pace of the current run, so it starts again after a restart or retry. When a setup finishes while Freshkit isn't the active window, the taskbar button flashes and a Windows notification gives the result (installed/failed/skipped, or that it needs attention). Clicking the notification opens Progress. No notice is shown for a restart that continues setup or for a declined administrator prompt. The notification icon is temporary and is removed when the notification closes.

**Installed apps on start:** when Freshkit opens (and no install is running) it runs the same read-only check as **Scan this PC** in the background and marks installed apps. It never changes the selection; **Scan this PC** still offers to copy this PC's apps.

**App descriptions:** `src/app-descriptions.txt` (embedded) holds one line per built-in app as `selection-key|description`, using the same keys as profiles (`choco-id`, `winget:Id`, `github:owner/repo`). Cards show the description (the package ID moves to the tooltip) and search matches it. Apps added from search have no description and show their ID.

**Manufacturer and trial apps:** Windows tweaks lists HP, Dell, Lenovo, Acer and ASUS utilities and preinstalled McAfee, Norton, WildTangent and similar offers that are installed on this PC (uninstall entries and this user's Store-style packages, matched against rules in `src/app/OemApps.cs`). Detection is read-only and ticks nothing. Drivers, Fn-key utilities and printer apps such as HP Smart are never listed, and tools that set battery or fan behaviour carry a note. Ticked apps are removed in the Windows tweaks stage of setup (or with **Apply now**): MSI products with `msiexec /x {code} /qn`, other uninstall entries only through a registered `QuietUninstallString`, and Store-style packages for this user and as provisioned packages for new users. The elevated job re-reads each uninstall entry and refuses one whose name changed. A removal that fails is logged and setup carries on. Apps with no silent uninstaller are listed but can't be ticked; remove those in Settings › Apps. When only these removals run, a restore point is created first if **Create a restore point** is on.

**Gaming tweaks:** the Gaming category on Tweaks holds Win11Debloat's *Disable Game Bar integration* and *Disable mouse acceleration*, plus three Freshkit settings in `src/scripts/GamingTweaks.ps1`:

| Setting | Applied when | Change |
|---|---|---|
| Game Mode on | `HKCU\Software\Microsoft\GameBar\AutoGameModeEnabled` is 1 (0 is off) | Sets it to 1. |
| Hardware-accelerated GPU scheduling | `HKLM\SYSTEM\CurrentControlSet\Control\GraphicsDrivers\HwSchMode` is 2 (1 is off) | Sets it to 2; takes effect after a restart and needs a supported GPU and driver. |
| High performance power plan | The active plan is High performance or Ultimate Performance | `powercfg /setactive` on High performance, restoring the plan with `-duplicatescheme` when Windows has hidden it. |

A missing or unexpected value reads as Unknown, because Windows' default differs between builds and drivers. Freshkit settings run in their own step before Win11Debloat, which only starts when there is vendor work left.

**Startup apps:** **Tweaks → Quick select → Startup apps…** lists the Run-key entries (your account, all users and 32-bit) and Startup-folder shortcuts with their state, read from Explorer's `StartupApproved` values like Task Manager. Switching an entry writes the same `StartupApproved` value Task Manager uses, so nothing is deleted and it can be switched back. Your own entries change straight away; entries for all users are changed in one elevated step. Opening the window changes nothing.

**Game library drive:** **Apps → ⋯ → Game library drive…** takes a folder such as `D:\Games` (not a drive root, the Windows folder or Program Files) and, for each ticked launcher:

- Steam: creates `SteamLibrary\steamapps` and adds it to Steam's library list (as for reinstall restores; Steam must be closed).
- Epic Games: creates `Epic Games` and sets `DefaultAppInstallLocation` in the launcher's `GameUserSettings.ini` to it, keeping a `.freshkit-backup` copy. When the launcher is running or hasn't been set up yet, only the folder is created.
- GOG Galaxy: creates `GOG Games`. Choose it in Galaxy under *Settings → Installing, updating*, which Freshkit can't change.
- Emulators: creates `Emulators\ROMs` and `Emulators\BIOS`.

Existing games aren't moved.

**Offline app kit:** **Create offline kit** can also include installers for the ticked winget apps. It runs `winget download` for each into `<kit>\Apps\<winget ID>`, which saves the installer and its manifest. Store apps can't be downloaded and always install online. When setup uses the kit (**Use offline kit** in the review), each of those apps installs from the kit first. The silent switches come from the app's installation options, then the manifest's `Silent` switch, then the installer type (NSIS `/S`, Inno `/VERYSILENT …`, Burn `/quiet`, MSI `/qn`, MSIX via Add-AppxPackage). The install counts only when winget's installed list or Windows' uninstall list shows the app. If there's no known silent switch, the installer fails or the app isn't confirmed, setup falls back to the normal online install. The kit path is part of the saved plan, so it still applies after a restart.

**Setup report:** **Progress → Save report…** writes a single HTML page with the result counts, stages, every app and driver (failures first) and verification issues. The user folder path, user name and computer name are replaced with placeholders. Detailed logs stay in `%LOCALAPPDATA%\Freshkit\logs`.

**Recipe from a link:** **Apps → ⋯ → Import setup recipe from link…** accepts `https` links only (no credentials in the link, no localhost). GitHub gist pages become `gist.githubusercontent.com/…/raw` and GitHub file pages become `raw.githubusercontent.com` links. Downloads are limited to 4 MB, 20 seconds and https-only redirects, and the usual preview appears before anything changes.

**Light and dark:** Freshkit follows Windows' app mode (`AppsUseLightTheme`) at start-up and stores nothing. The light palette is derived from the dark one in `src/app/Theme.cs`; tests keep text, accents and button labels at 4.5:1 contrast or better. App cards expose their name and description to screen readers, and icon-only buttons have accessible names.
## Pages

| Page | Features |
|---|---|
| Apps | 247 built-in apps (nothing ticked by default; every app Ninite offers, common new-PC apps, and Sleekmeeter and Afterclip from GitHub) in a category rail with live counts, a Selected view, responsive cards with logos and installed badges, an installed-app scan, starter and session profiles, and a setup review before starting. **Add apps** is one search box across Chocolatey, winget, the Microsoft Store and GitHub releases: each app appears once, from the source with its newest release, with a source badge, publisher, an Installed badge (with version) when it's already on the PC, and a Website link (https only). Other sources and their versions are noted; owner/repo or a github.com link finds a project directly. |
| Tweaks | Gaming settings, embedded Win11Debloat settings, removable preinstalled apps and manufacturer apps, with optional restore point. **Quick select** holds the Recommended, Gaming, Privacy and AI presets, Clear all, Startup apps and the Win11Debloat window. |
| Drivers | Hardware scan and driver installation. Optional driver/Wi-Fi exports go to a folder you explicitly choose; choose a saved kit to use it in the current session. |
| Progress | Seven-stage checklist: offline drivers, Wi-Fi, tweaks, Chocolatey setup, hardware drivers, apps/runtimes and settings restore. Per-app results, restart recovery, failed-step details and targeted retries. Taskbar progress, a time-left estimate and a finish notification when Freshkit is in the background. |
| Updates | Update checks for Chocolatey, winget, Microsoft Store apps (installed MSIX version vs the Store catalog) and GitHub-release apps (Installed apps version vs the latest release), selected updates and optional weekly automatic updates. Store and GitHub updates only touch apps that are already installed; the weekly task carries its own copy of the GitHub updater so it still works without the EXE. |
| Backup | Installed apps with a backup profile, alphabetically, by short name (the tooltip says what each one covers and where). Each shows settings found with the estimated uncompressed size, open (closed for the backup and reopened), nothing to back up or a scan error. Back up and restore close open apps first and reopen them afterwards; inspect and preview ZIPs. Optional daily backup to a folder you choose. **Reinstalling Windows?** card for Copy this PC and Restore a copy. |

Native driver, Wi-Fi, tweak and update failures are checked. A failed prerequisite blocks later stages until retried. Driver/app failures remain visible while independent package work can finish. Retry preserves completed stages and narrows package work using the report belonging to that setup. Interrupted settings restoration is marked failed when reopening and can be retried.

**Review setup** lists selected apps, tweaks and removals and lets you choose driver installation, app upgrades, an available offline kit and optional settings restore. Edit links return to your selections. Opening or closing the review never starts a job; **Start setup** begins the reviewed work.

Run Freshkit from the administrator account you are setting up and approve UAC from that account. Setup stops before making changes if the prompt is approved with a different account's credentials. Use Progress to see when the app has reached a restart checkpoint. Save open work, restart when ready, and sign back in to the same account to continue. After any restart during setup, including a crash or power cut, Freshkit reopens on Progress when you sign in, then finishes the install and restores your app settings. Keep the EXE and any selected offline kit at their original paths. If a resumed install is interrupted, **Continue saved install** checks the interrupted item and carries on with the rest.

A winget install counts as installed only once the app appears in winget's installed list. Some installers (Discord, for example) finish registering a little after winget returns, so Freshkit keeps checking for up to two minutes before reporting a failure. Discord also opens itself after installing and, on that first run, asks for administrator rights to register its *Discord System Helper* service; setup registers that service itself (only if the helper carries Discord's valid signature), so no UAC prompt interrupts the install. If Discord hasn't downloaded the helper within 90 seconds, the result says Discord may still ask the first time it opens. Streamlink Twitch GUI's installer creates no Start menu entry when run silently, so setup adds one for all users (unless one already exists); running setup again with it selected adds the shortcut to a PC set up earlier. Common winget error codes are explained in the result, for example a checksum mismatch when a publisher has replaced its download before winget's catalog has been updated.

## Portability and outputs

Built-in apps ship with bundled 96px logos (`src/icons`, provenance in `src/icons/sources.json`); `tools/add-missing-icons.ps1` fetches logos for new catalog entries using only Windows PowerShell. App logos load in the background in search results, the installed-app scan, and app cards. Freshkit uses bundled logos for its built-in apps, then cached or installed-program icons, then Chocolatey metadata or a winget package's website icon. PNG, ICO and SVG images are supported. Downloaded icons are cached under `%LOCALAPPDATA%\Freshkit\icons` for offline reuse; unavailable icons keep the app's initial. Icon downloads never block adding an app. SVG rendering libraries and their license notices are embedded in the EXE (see `vendor/icons`).

- **The EXE has no required companion files.** Copying it alone is sufficient.
- **Optional user outputs:** settings backup ZIPs, pre-restore safety ZIPs and driver/Wi-Fi exports. These are your data; they are not needed to launch Freshkit. Driver exports may be several GB. Wi-Fi exports contain passwords in plain text.
- **Temporary execution files:** embedded scripts extract to uniquely named temp folders and are cleaned up. During a setup, `%LOCALAPPDATA%\Freshkit` contains job state, stage results and logs; `%ProgramData%\FreshWindowsSetupResume` contains protected reboot snapshots and a temporary scheduled task. Successful jobs clean their traces. Failed jobs retain logs and a retry recipe until deleted on Progress.
- **Optional weekly updates:** the scheduled task is self-contained and keeps working when the EXE/USB is removed. Its logs are retained on failure.
- **Win11Debloat:** integrated tweaks use `-SkipRegistryBackup`. Its temporary data is removed unless it existed before Freshkit. Use the optional restore point if you want Windows recovery protection.

Existing companion lists and kits from earlier releases can be kept as archived data. Their automatic loading is intentionally disabled.

## Settings backup rules

Built-in definitions are independent of the selected packages. An incomplete session list cannot hide newly shipped backup profiles. An explicit `CONFIG` block overrides that named profile; `NOCONFIG` explicitly disables it for the session. `CONFIG` lines that only repeat a built-in profile's own current or earlier locations (for example the five G HUB lines older lists carried) keep the built-in profile, so lists saved before a profile was improved get the improved one.

Use **Edit list** to add session rules between `::BEGIN_CONFIG` and `::END_CONFIG`:

```
::CONFIG app-id|Display name|Root|Relative path|processes to close (optional)
::CONFIG myapp|My App|APPDATA|MyApp\settings.json|myapp
::CONFIG myapp|My App|APPDATA|MyApp\profiles
```

Roots: `APPDATA`, `LOCALAPPDATA`, `USERPROFILE`, `DOCUMENTS` or app-specific `HKCU` keys. Paths must remain within their root and cannot follow links. Display names should match Windows Installed Apps; metadata uses Chocolatey registration where available. Restore validates the archive and its checksums, saves existing settings to a safety ZIP and skips incompatible major versions unless explicitly allowed.

**Closing apps.** **Back up…**, **Restore** and **Copy this PC** check which selected apps with a built-in profile are open and say so before anything happens. Freshkit then asks them to close (a normal window close, so save prompts still appear), waits up to 10 seconds, and the engine force-closes whatever is left (`-ForceClose` ids, same Windows session only, never system processes or Freshkit). Apps that restart themselves, such as G HUB's agent, are closed again right before each folder is read or written. Afterwards Freshkit starts the programs that were open again: top-level programs only (a helper started by the same app is left to it), skipping any that are already running, and tray apps that had no window are started with the arguments of their own startup entry (G HUB starts with `--background`). Session (`CONFIG`) profiles are never force-closed, and neither is a built-in profile a session line gives extra processes; open apps of those are skipped as before. Setup's own restore force-closes apps that started themselves after installing and reopens them. Previews never close anything, and daily backups skip apps that are open.

**Profile fields.** `replace: true` on a folder rule mirrors it on restore: after the safety ZIP, files in that folder that the backup doesn't have are deleted (excluded files such as caches stay), so the app comes back exactly as it was backed up. A folder is only mirrored when the backup actually holds files for it. `legacyRules` lists locations an earlier version of the profile used; they aren't backed up any more, but older backups that contain them still validate and restore. The `PROGRAMDATA` root is allowed only for built-in profiles and only for known app folders (`LGHUB`); session rules can't use it. Standard users can read those folders but not write them, so a restore stages those files and copies them in one elevated PowerShell (one UAC prompt), which accepts only targets inside the allowed folders and re-checks each file's SHA-256. If the prompt is declined, the rest of the app's settings are still restored and the row says which files weren't.

Included profiles cover 7-Zip, Git, GitHub CLI preferences, Notepad++, OBS Studio, OpenRGB, PuTTY, VLC, WinSCP, Chatterino, Streamlink and:

- Visual Studio Code: `%APPDATA%\Code\User` (settings, keybindings, snippets, profiles). Workspace state, local history and `globalStorage` (sign-in tokens) are left out; extensions are not copied.
- PowerToys: `%LOCALAPPDATA%\Microsoft\PowerToys` without logs and downloaded updates.
- Everything (installed, storing settings in `%APPDATA%`): `Everything.ini`, bookmarks, filters and search history; the index is rebuilt.
- SumatraPDF, Greenshot, Audacity (preferences and macros), HandBrake (presets and preferences), Spotify (desktop app preferences), Obsidian (the list of vaults; vault settings travel with each vault), Sublime Text (`Packages\User`; Package Control reinstalls packages) and IrfanView: their settings files.
- KeePassXC and KeePass 2: app settings only. Password databases are your own files and are never copied.
- foobar2000 2.x: the `%APPDATA%\foobar2000-v2` profile (configuration, playlists, library and components installed there).
- Paint.NET, MPC-HC, PotPlayer, HWiNFO and Ditto: their `HKCU\Software` keys. Ditto's clipboard history database is left out.

- ShareX: `ApplicationConfig.json` and `HotkeysConfig.json` from `Documents\ShareX`. `UploadersConfig.json`, which holds upload service tokens, is left out.
- qBittorrent: `qBittorrent.ini`, categories and RSS download rules. Torrents in progress are not included, and the ini can hold a Web UI password hash when the Web UI is on.
- Flow Launcher: `%APPDATA%\FlowLauncher\Settings` (settings and plugin settings, which can contain API keys); plugins and logs are not included.
- PowerShell 7: the current-user profile scripts in `Documents\PowerShell`.
- f.lux: `HKCU\Software\Michael Herf\flux\Preferences`.
- Twinkle Tray: `%APPDATA%\twinkle-tray\settings.json`.

- Logitech G HUB: follows the GHubBackuperator script. G HUB, its agent and tray process are closed (the agent restarts itself, so it is closed again before each folder), then `%LOCALAPPDATA%\LGHUB` (settings database with devices, profiles, assignments and macros, Lua scripts, integrations), `%APPDATA%\G HUB` (the interface's local storage), `%APPDATA%\lghub` and the top-level JSON in `%ProgramData%\LGHUB` are copied. Restore mirrors the three user folders. Icon and web caches, crash reports, cookies and the downloaded G HUB builds and depots (about 1.5 GB) are left out, so a backup is around 20 MB. Restoring the ProgramData files asks for administrator approval once. Backups made with the earlier G HUB profile (database files and scripts only) still restore.
- Afterclip: settings and library metadata; excludes API token files.
- Sleekmeeter: settings, audio events, scenes and sounds.
- mpv: `%APPDATA%\mpv`, including configuration, scripts and shaders; excludes logs, caches and playback resume state.
- Firefox: the whole roaming Firefox folder (profiles.ini, bookmarks, history, extensions and their data, preferences, open tabs). Saved passwords (`logins.json`, `key4.db`), cookies, caches, crash reports, telemetry and downloadable codecs are excluded; Firefox Sync covers passwords. Close Firefox first.
- Elgato Stream Deck: button profiles, installed plugins and icon packs. Quit Stream Deck from its tray icon first.
- Voicemeeter: the `VoiceMeeter…Default.xml` settings Voicemeeter saves when it closes. There is no running-app check because Voicemeeter normally runs all the time, so a backup takes the last saved file; restore before Voicemeeter first starts (as setup does).
- Playnite: configuration, game library and extension data; its own backup ZIPs and browser cache are left out.
- Elgato Studio and Windows Terminal: their settings files. Both are Microsoft Store packages, so Freshkit recognises them by package name (`appxName` in the profile) instead of an uninstall entry.
- Gaming: Dolphin, PCSX2, DuckStation, PPSSPP, Cemu, RetroArch, xemu, Vortex, r2modman, Steam ROM Manager and Special K. These cover settings, controller mappings, memory cards and saves kept in the user's profile folders. Shader caches, logs and dumps are left out, and Vortex leaves out downloaded and staged mods; r2modman profiles include their installed mods, so they can be large. Portable installs that keep everything beside the EXE aren't covered; RetroArch is covered only when its files are in `%APPDATA%`. The DuckStation and Cemu paths follow their community guides.

**Daily backup:** on the Settings backup page, choose a folder, a time and how many backups to keep, then **Turn on**. A scheduled task named *Freshkit daily settings backup* runs as you (no administrator rights), backs up the selected profiles (all when none are selected) to `settings-backup-auto-YYYYMMDD-HHMMSS.zip` and deletes only the oldest automatic backups beyond the number to keep. It uses its own copy of the settings engine and this session's backup rules in `%LOCALAPPDATA%\Freshkit\ScheduledBackup`, so it keeps working without the EXE or USB stick. It runs while you're signed in and catches up after the PC was off; apps that are open at that time are skipped, and a failed run leaves a log in `%LOCALAPPDATA%\Freshkit\logs`. **Turn off** removes the task and the engine copy; your backups stay.

Discovery estimates the same selected paths/exclusions; file sizes can change before backup. Registry values are counted separately from file bytes.

## Command line

```
Freshkit.exe Install | Plan | List <recipe.json>
Freshkit.exe Home
Freshkit.exe Plan | List | Drivers | DriverPlan | Bootstrap | SettingsList
Freshkit.exe Resume | CancelResume [RunId]
Freshkit.exe Backup | BackupPlan | Restore | RestorePlan | Inspect [ZipPath] [ALL|id,id]
```

CLI runs use the embedded catalog and ignore companion lists. `Install`, `Plan` and `List` take a Freshkit recipe or winget export (`Freshkit.exe Install setup.freshkit.json`); the run uses that recipe's catalog and app selection, including installer options. Windows tweaks, removals and backup selections in a recipe apply only through the window, and the command line says so. Without a recipe these three commands stop, because the built-in catalog ticks nothing. Driver and settings commands work as before. Install targets Windows 11 x64; preview commands are read-only.

## Source layout

| Path | Responsibility |
|---|---|
| `src/app/*.cs` | C# 5 WPF UI, CLI, session state, backup discovery and job progress/retry models. |
| `src/MainWindow.xaml` | Embedded runtime-loaded WPF layout/theme. |
| `src/Runner.ps1` | Session catalog snapshot and engine bridge; explicit backup-rule overrides. |
| `src/payload/` | Install, driver, reboot recovery, settings backup and structured status engine. |
| `src/scripts/` | Elevated job, updates, schedule and kit export helpers. |
| `src/Freshkit.lists.txt` | Build-time embedded defaults; not a release companion file. |
| `vendor/Win11Debloat/` | Vendored MIT source; provenance in `FRESHKIT-VENDOR.txt`. |
| `build.ps1` | Compiles the standalone EXE using in-box `csc.exe`. |
| `tests/` | Safe synthetic checks; no package installation or Windows settings changes. |

## Build and verify

```
powershell -ExecutionPolicy Bypass -File build.ps1
powershell -ExecutionPolicy Bypass -File tests\run-core.ps1
powershell -ExecutionPolicy Bypass -File tests\run-ui.ps1
powershell -ExecutionPolicy Bypass -File tests\job-status.ps1
powershell -ExecutionPolicy Bypass -File tests\engine-progress.ps1
powershell -ExecutionPolicy Bypass -File tests\settings-roundtrip.ps1
powershell -ExecutionPolicy Bypass -File tests\settings-reinstall.ps1
powershell -ExecutionPolicy Bypass -File tests\identity.ps1
powershell -ExecutionPolicy Bypass -File tests\schedule-payload.ps1
powershell -ExecutionPolicy Bypass -File tests\run-app-options.ps1
powershell -ExecutionPolicy Bypass -File tests\app-options-payload.ps1
powershell -ExecutionPolicy Bypass -File tests\drivers.ps1
powershell -ExecutionPolicy Bypass -File tests\run-driver-preview.ps1
powershell -ExecutionPolicy Bypass -File tests\run-preflight.ps1
powershell -ExecutionPolicy Bypass -File tests\run-audit.ps1
powershell -ExecutionPolicy Bypass -File tests\audit-scan.ps1
powershell -ExecutionPolicy Bypass -File tests\driver-preview.ps1
powershell -ExecutionPolicy Bypass -File tests\tweak-state.ps1
```

The tests cover session isolation, catalog merging, settings discovery/exclusions, stage failure/retry handling, report binding, interrupted restore and a synthetic backup/restore round trip. Real installer/reboot behaviour should additionally be exercised in a disposable Windows VM.

UI checks use synthetic search completions and build job specifications without running installers. Add `-Render` to `tests\run-ui.ps1` to save WPF screen previews in `obj\ui-previews`, including the minimum-size layout.

### Releasing

```
powershell -ExecutionPolicy Bypass -File tools\release.ps1 -Version 1.2.0            # dry run: checks, tests, build, SHA-256
powershell -ExecutionPolicy Bypass -File tools\release.ps1 -Version 1.2.0 -Publish   # tags, pushes the tag, publishes the release
```

Update `AssemblyVersion`/`AssemblyFileVersion` in `src/app/Program.cs` and write `docs/releases/v<version>.md` first; release from an up-to-date `main` with no local changes. The script builds into `obj\release`, so a running `dist\Freshkit.exe` doesn't block it. `.github/workflows/release.yml` runs the same script on GitHub when a `v*.*.*` tag is pushed, and does nothing if the release was already published from a PC.

### Catalog health check

```
powershell -ExecutionPolicy Bypass -File tools\check-catalog.ps1
```

Run it before a release (needs internet; changes nothing). It reports an **error** when a Chocolatey package has no current version, a Store product or winget ID no longer exists, a GitHub entry's latest release has no usable installer, or a logo is unreadable, and a **warning** for Chocolatey packages not updated in two years (`-StaleDays`), missing logos or unrecorded logo sources. Exit code 1 means at least one error. Some stale warnings are expected (old Visual C++ runtimes are frozen; Steam updates itself). Without winget on the PC, winget IDs are checked against the manifest folders in `microsoft/winget-pkgs` (set `GITHUB_TOKEN` for a higher API limit).

`.github/workflows/catalog-health.yml` runs the check every Monday, on demand, and on pull requests that change the catalog, logos or the script. A failed run means an entry was removed or renamed upstream, and GitHub emails the repository owner; the run summary has the full report.

### GitHub requests

Release lookups use github.com's own pages (`/releases/latest` and `expanded_assets`, which include each file's SHA-256), so searches and installs don't use the API's 60-requests-an-hour allowance; the API is a fallback, and repository search uses the separate search allowance. When GitHub redirects a renamed or transferred repository to its new address, Freshkit follows it.

**Identifying Nimloft's own apps:** their uninstall entries have no repository link, so an app from a Nimloft/ repository also counts as identified when its name matches and either the entry's publisher or the app's own EXE (company name) is Nimloft. GitHub updates never replace a beta with an older release, and an app installed by a setup .exe is updated with the .exe rather than an MSI.

**Freshkit's own updates:** on start (when online and no setup is active) Freshkit reads the latest release of Nimloft/Freshkit and shows a banner when it is newer. **Updates → Freshkit** checks on request. Nothing is downloaded until the person chooses **Update**. The download must come from GitHub over https, match the SHA-256 GitHub publishes for Freshkit.exe, and report the release's version. The running EXE is renamed to .old, the new one takes its name, and the .old file is deleted on the next start. If the folder can't be written to, the current version stays and Freshkit links to the download page. Updating is refused while a setup or task is active. The EXE isn't code-signed, so the checksum shows the file is the one on GitHub, not who built it.

**Apps that moved to Nimloft:** Afterclip and SleekMeeter are now `Nimloft/Afterclip` and `Nimloft/SleekMeeter`. Saved links, recipes and uninstall entries that name the old owner (`minimalhandle`) are treated as the new repositories. The list is in `Data.CurrentRepo` (`src/app/Data.cs`) and `Get-SetupCurrentRepo` (`Install-Chocolatey.Core.psm1`).

## Version control

The project is a git repository (`main`). `obj/` and `dist/` are build output and ignored; `.gitattributes` stores files byte-for-byte because scripts and the catalog depend on their existing line endings and encodings.

## Updating Win11Debloat

Replace `vendor\Win11Debloat` with the new release (exclude `.git`, `.github`, `Tests`, `Tools` and `Scripts\Get.ps1`), update its provenance file and rebuild. Labels, defaults and available tweaks come from the embedded vendor configuration.
