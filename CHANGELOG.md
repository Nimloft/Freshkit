# Changelog

What changed in each version of Freshkit. Downloads are on the [releases page](https://github.com/Nimloft/Freshkit/releases).

## 1.1.0 (22 December 2026)

### New
- **Freshkit updates itself.** A banner offers new versions from GitHub, checks the download and reopens Freshkit. Version 1.0.0 doesn't have this, so download 1.1.0 once by hand.
- **Copy this PC** saves your installed apps, their settings, drivers and startup choices to one folder. **Restore a copy** sets them up again after reinstalling Windows. It replaces the 1.0.0 reinstall folder.
- **92 more apps** (272 in total), including emulators, mod managers and game-streaming tools. Every app has a description that search also matches.
- **Popular apps** open first in each category, and apps you add are filed under a category.
- **Editions and versions:** choose Voicemeeter, Visual Studio, Revo Uninstaller and K-Lite editions, and see the latest package version.
- **Gaming tweaks, startup apps and a game library drive** for Steam, Epic, GOG and emulators.
- **Manufacturer and trial apps** from HP, Dell, Lenovo, Acer, ASUS, McAfee, Norton and others can be found and removed.
- **Offline app kit** saves winget installers with your drivers and Wi-Fi networks.
- **Setup report and finish setup checklist** to save or share when setup is done.
- **Recipes from a link**, such as a GitHub gist, with optional pinned versions.
- **Settings backup for more than 50 apps**, including a complete Logitech G HUB backup. Open apps are closed for the backup and reopened.
- **Light theme, keyboard shortcuts and screen-reader names.**

### Changed
- Freshkit is now published by Nimloft, with a new About window (select the logo) and a teal design.
- Freshkit is released under the MIT licence.
- The setup review lists apps by name and source. Point at the list to see package IDs and installer options.
- AVG and Avira now come from the Microsoft Store, because their Chocolatey packages were years out of date. The abandoned CCCP codec pack is gone; K-Lite is still there.
- Copy and Clear for the activity log only show while it's open, and Backup tick boxes and dialog scrollbars match the theme.

### Fixed
- Afterclip and Sleekmeeter update again after their move to Nimloft, without having to confirm them first.
- Updates follow GitHub projects that were renamed or moved.
- A beta version is no longer replaced by an older release, and is offered the final release when it's out.
- GitHub apps installed by a setup .exe are no longer updated with an MSI, which could install a second copy.
- A PC copy with only saved settings or drivers can be restored, and a copy's saved drivers are ticked in the review.
- Selecting only manufacturer apps to remove now enables Review setup, and the review counts them.
- Progress no longer says "All done" when the check after setup found something that needs attention.
- Restoring a PC copy with no apps also keeps your startup choices.
- Importing an older recipe no longer hides apps added to Freshkit since it was exported.

## 1.0.0 (27 November 2026)

The first public release: 180 apps, Windows tweaks, drivers, settings backup, recipes and setup that continues after restarts.
