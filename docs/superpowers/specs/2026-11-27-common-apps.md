# Common new-PC apps

## Goal
List the apps people commonly install on a new Windows PC that the catalog lacked, unticked like every other app.

## Changes
- 67 apps from their publishers' winget packages (Xbox from the Microsoft Store), each ID checked with
  `winget show --exact`: browsers, game launchers and tools, peripheral software, media, notes and documents, system
  tools, developer tools, VPNs and cloud apps. Catalog: 247 apps.
- Not added: Medal.TV, Razer Synapse and DBeaver have no winget package.
- Logos: Chocolatey's curated package icons where available; otherwise the publisher's GitHub organisation logo or
  site icon (Battle.net, 48px). SteelSeries' black logo is recoloured white for the dark cards. All recorded in
  `src/icons/sources.json`.
- `build.ps1` and `tests/run-ui.ps1` pass compiler arguments through a response file: one `/resource` per logo now
  exceeds Windows' 32,767-character command line.
