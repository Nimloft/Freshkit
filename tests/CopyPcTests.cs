using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
namespace Freshkit
{
    /// Copy this PC, startup apps, pinned versions, game library and gaming tweaks: the models only.
    internal static class CopyPcTests
    {
        public static void Run(Action<bool, string> check)
        {
            // Startup approval bytes (Explorer's StartupApproved values).
            check(StartupApps.IsEnabled(null) && StartupApps.IsEnabled(new byte[0]), "A startup entry without an approval value is enabled");
            check(StartupApps.IsEnabled(new byte[] { 2, 0, 0, 0 }) && StartupApps.IsEnabled(new byte[] { 6 }), "Even first bytes mean enabled");
            check(!StartupApps.IsEnabled(new byte[] { 3, 0, 0, 0 }), "Odd first bytes mean disabled");
            var off = StartupApps.Approval(false, new DateTime(2026, 12, 8, 0, 0, 0, DateTimeKind.Utc));
            var on = StartupApps.Approval(true, DateTime.UtcNow);
            check(off.Length == 12 && !StartupApps.IsEnabled(off) && BitConverter.ToInt64(off, 4) != 0, "Disabling writes 12 bytes with a timestamp");
            check(on.Length == 12 && StartupApps.IsEnabled(on), "Enabling writes an enabled value");

            // Matching startup entries to apps.
            check(StartupApps.Token("Discord 1.0.9 (x64)") == "discord" && StartupApps.Token("Steam.lnk") == "steam", "Startup names lose versions, architecture and extensions");
            var steam = new StartupEntry { Scope = "HKCU", Name = "Steam", Command = "\"C:\\Program Files (x86)\\Steam\\steam.exe\" -silent" };
            var helper = new StartupEntry { Scope = "HKCU", Name = "Updater", Command = "\"C:\\Apps\\Tool Box\\update.exe\"" };
            check(StartupApps.Matches(steam, "Steam", null), "Startup entries match apps by name");
            check(StartupApps.Matches(helper, "Something Else", "C:\\Apps\\Tool Box\\"), "Startup entries match apps by install folder");
            check(!StartupApps.Matches(helper, "Something Else", "C:\\Apps\\Tool"), "A folder prefix alone isn't a match");
            check(!StartupApps.Matches(helper, "Something Else", "C:\\Bad|Path<>"), "Invalid install folders never throw or match");
            check(!StartupApps.Matches(new StartupEntry { Name = "Ab" }, "Ab", null), "Very short names don't match by name");
            var entries = new List<StartupEntry> { steam, new StartupEntry { Scope = "HKCU", Name = "Discord", Enabled = false } };
            check(StartupApps.StartsWithWindows(entries, "Steam", null) && !StartupApps.StartsWithWindows(entries, "Discord", null), "Only enabled entries count as starting with Windows");
            check(StartupApps.FolderName("\"C:\\Games\\Steam\\\"") == "Steam" && StartupApps.FolderName("C:\\") == "" && StartupApps.FolderName(null) == "", "Folder names are leaf names, never a drive");

            // Settings folder candidates and recipe lines.
            check(PcCopy.ProfileId("Some App 2.0!") == "copy-some-app-2-0" && PcCopy.ProfileId("") == "copy-app", "Copied settings get a stable profile id");
            check(PcCopy.DisplayName("Tool Box 3.4.1 (x64)") == "Tool Box" && PcCopy.DisplayName("A|B") == "A B", "Display names lose versions and separators");
            var candidates = PcCopy.Candidates("Tool Box 3.4", "Acme Software, Inc.", "C:\\Program Files\\ToolBoxApp");
            check(candidates.Count > 0 && candidates[0] == "Acme\\Tool Box" && candidates.Contains("ToolBoxApp") && candidates.Contains("ToolBox"), "Candidates try publisher, name and install folder (" + string.Join(", ", candidates.ToArray()) + ")");
            check(!PcCopy.Candidates("Microsoft", "", "").Contains("Microsoft") && !PcCopy.Candidates("..", "", "").Any(), "Shared folders and unsafe names are never candidates");

            string temp = Path.Combine(Path.GetTempPath(), "Freshkit-copy-" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(Path.Combine(temp, "Roaming\\Tool Box\\cache"));
                File.WriteAllText(Path.Combine(temp, "Roaming\\Tool Box\\settings.json"), "{}");
                File.WriteAllText(Path.Combine(temp, "Roaming\\Tool Box\\run.log"), "ignored");
                File.WriteAllText(Path.Combine(temp, "Roaming\\Tool Box\\cache\\x.bin"), "ignored");
                Directory.CreateDirectory(Path.Combine(temp, "Local\\Tool Box\\User Data"));
                var item = new CopyItem { Choice = new CaptureChoice { Name = "Tool Box 3.4", IsApp = true } };
                PcCopy.FindSettings(item, new Dictionary<string, string> { { "APPDATA", Path.Combine(temp, "Roaming") }, { "LOCALAPPDATA", Path.Combine(temp, "Local") } });
                check(item.Found.Count == 1 && item.Found[0].Root == "APPDATA" && item.Found[0].Path == "Tool Box" && item.Files == 1, "Settings folders are found and measured like the backup engine copies them");
                check(item.SettingsNote.Contains("browser profile"), "Browser profiles are skipped with a reason");
                item.Processes.Add("toolbox.exe"); item.Processes.Add("bad name");
                string list = PcCopy.AddSettingsRules("::BEGIN_CONFIG\r\n::END_CONFIG\r\n", new[] { item });
                check(list.Contains("::CONFIG copy-tool-box|Tool Box|APPDATA|Tool Box|toolbox.exe\r\n::END_CONFIG"), "Found folders become ::CONFIG lines with safe process names");
                check(PcCopy.AddSettingsRules("::PACKAGE x", new[] { item }).Contains("::BEGIN_CONFIG\r\n::CONFIG copy-tool-box"), "A recipe without a settings section gets one");
            }
            finally { if (Directory.Exists(temp)) Directory.Delete(temp, true); }

            // Built-in profiles cover the new gaming apps.
            var patterns = PcCopy.BuiltInPatterns();
            foreach (string id in new[] { "dolphin", "pcsx2", "duckstation", "ppsspp", "cemu", "retroarch", "vortex", "r2modman", "steam-rom-manager", "specialk", "xemu" })
                check(patterns.ContainsKey(id), "Settings profile exists for " + id);
            var profiles = new List<BackupProfile> { new BackupProfile { Id = "dolphin", Name = "Dolphin" } };
            check(PcCopy.BuiltInFor("Dolphin 2412", profiles, patterns) != null && PcCopy.BuiltInFor("Dolphins Game", profiles, patterns) == null, "Built-in profiles match by their uninstall-name pattern");

            // Pinned versions.
            var pins = new Dictionary<string, string> { { "winget:Acme.Tool", "1.2.3" }, { "github:acme/tool", "1.0" }, { "choco:thing", "Unknown" }, { "choco:other", "4.5" } };
            string pinned = PcCopy.WritePins("::PACKAGE a\r\n", pins);
            var read = PcCopy.ReadPins(pinned);
            check(read.Count == 2 && read["winget:Acme.Tool"] == "1.2.3" && read["choco:other"] == "4.5", "Pins round-trip and skip GitHub apps and unknown versions");
            check(PcCopy.ReadPins(PcCopy.WritePins(pinned, new Dictionary<string, string>())).Count == 0, "Writing no pins removes the section");
            bool bad = false;
            try { PcCopy.ReadPins("::BEGIN_PINS\r\n::PIN winget:x|1.0; rm\r\n::END_PINS\r\n"); } catch (InvalidDataException) { bad = true; }
            check(bad, "Pins with unsafe version text are rejected");

            // Manifest version 2.
            var manifest = new ReinstallManifest { CreatedUtc = "2026-12-08T00:00:00Z", DriverKit = "Kit" };
            manifest.StartupOff.Add(new StartupRule { App = "Steam", Folder = "Steam" });
            var parsed = ReinstallManifest.Parse(manifest.Serialize());
            check(parsed.Version == 2 && parsed.DriverKit == "Kit" && parsed.StartupOff.Count == 1 && parsed.StartupOff[0].App == "Steam", "PC copy manifests keep the driver kit and startup choices");
            Func<string, bool> rejects = delegate (string text) { try { ReinstallManifest.Parse(text); return false; } catch (InvalidDataException) { return true; } };
            check(rejects("{\"Format\":\"FreshkitReinstall\",\"Version\":2,\"Recipe\":\"setup.freshkit.json\",\"DriverKit\":\"..\\\\Kit\"}"), "The driver kit must be in the copy folder");
            check(rejects("{\"Format\":\"FreshkitReinstall\",\"Version\":2,\"Recipe\":\"setup.freshkit.json\",\"StartupOff\":[{\"App\":\"a|b\",\"Folder\":\"x\"}]}"), "Startup rules can't contain separators");
            check(rejects("{\"Format\":\"FreshkitReinstall\",\"Version\":2,\"Recipe\":\"setup.freshkit.json\",\"StartupOff\":[{\"App\":\"a\",\"Folder\":\"C:\\\\x\"}]}"), "Startup folders are folder names, not paths");

            // Game library drive.
            check(GameLibrary.Check("relative") != null && GameLibrary.Check("C:\\") != null, "Game libraries need a folder, not a drive or relative path");
            check(GameLibrary.Check(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles) + "\\Games") != null, "Game libraries stay out of Program Files");
            string ini = "[Launcher]\r\nOther=1\r\n[Next]\r\nA=b\r\n";
            string set = GameLibrary.SetIniValue(ini, "Launcher", "DefaultAppInstallLocation", "D:\\Games\\Epic");
            check(set == "[Launcher]\r\nOther=1\r\nDefaultAppInstallLocation=D:\\Games\\Epic\r\n[Next]\r\nA=b\r\n", "INI keys are added inside their section");
            check(GameLibrary.SetIniValue(set, "launcher", "defaultappinstalllocation", "E:\\Epic").Contains("DefaultAppInstallLocation=E:\\Epic") && GameLibrary.SetIniValue(set, "Launcher", "DefaultAppInstallLocation", "E:\\Epic").Split('\n').Length == set.Split('\n').Length, "Existing INI keys are replaced in place");
            check(GameLibrary.SetIniValue("", "Launcher", "K", "v") == "[Launcher]\r\nK=v\r\n", "A missing section is added");

            check(GamingTweaks.IsGaming("FreshkitGpuScheduling") && !GamingTweaks.IsGaming("DisableTelemetry"), "Freshkit gaming tweaks are recognised");
            TidyChecks(check);
        }

        static CaptureChoice App(string name, string key, string version, InstalledRecord record = null)
        {
            return new CaptureChoice { Name = name, Detail = key ?? "Manual install", IsApp = true, PackageKey = key, Version = version, Record = record,
                Apply = r => { if (key == null) r.ManualApps.Add(name); else r.Apps.Add(key); } };
        }

        static void TidyChecks(Action<bool, string> check)
        {
            // Copy this PC: only what a person installed, once each.
            var steamGame = new InstalledRecord { Name = "Stray", UninstallString = "\"C:\\Program Files (x86)\\Steam\\steam.exe\" steam://uninstall/1332010", RegistryPath = "LocalMachine|Registry64|Steam App 1332010" };
            var epicGame = new InstalledRecord { Name = "Fortnite", UninstallString = "EpicGamesLauncher.exe \"com.epicgames.launcher://apps/fn:x:Fortnite?action=uninstall\"" };
            var shared = new InstalledRecord { Name = "Node.js" };
            var choices = new List<CaptureChoice> {
                App("WindowsAppRuntime.1.7", "winget:Microsoft.WindowsAppRuntime.1.7", "1.7.9"),
                App("Microsoft.UI.Xaml.2.8", "winget:Microsoft.UI.Xaml.2.8", "8.2501"),
                App("App Installer", "winget:Microsoft.AppInstaller", "1.30"),
                App("Windows SDK AddOn", null, "10.1.0.0"),
                App("Windows Software Development Kit - Windows 10.0.26100.9457", null, "10.1.26100"),
                App("vs_CoreEditorFonts", null, "17.7.40001"),
                App("Mozilla Maintenance Service", null, "160.0.1"),
                App("Microsoft Edge", "msedge", "143.0"),
                App("NVIDIA Graphics Driver 621.47", null, "621.47"),
                App("AMD Chipset Software", null, "8.11.26.148"),
                App("Visual C++ 2015-2022", "vcredist140", "14.52"),
                App("Microsoft Visual C++ 2013 Redistributable (x64) - 12.0.40660", "winget:Microsoft.VCRedist.2013.x64", "12.0.40660"),
                App("Microsoft Visual C++ 2010  x86 Redistributable - 10.0.40219", null, "10.0.40219"),
                App(".NET Desktop Runtime 8", "dotnet-8.0-desktopruntime", "8.0.34"),
                App("Microsoft Windows Desktop Runtime - 8.0.34 (x86)", "winget:Microsoft.DotNet.DesktopRuntime.8", "8.0.34"),
                App("Microsoft Windows Desktop Runtime 10.0.15 (x64)", null, "10.0.15"),
                App(".NET Desktop Runtime (latest)", "dotnet-desktopruntime", "11.0"),
                App("Microsoft Windows Desktop Runtime 11.0.0 (x86)", "winget:Microsoft.DotNet.DesktopRuntime.11", "11.0.0"),
                App("Voicemeeter", "winget:VB-Audio.Voicemeeter.Potato", "Unknown"),
                App("Voicemeeter, The Virtual Mixing Console", null, null),
                App("Steam Link", null, null),
                App("Claude", "claude", "6.28899.6"),
                App("Claude", "winget:Anthropic.Claude", "18.35363.2.0"),
                App("PuTTY", "winget:PuTTY.PuTTY", "0.85.0.0"),
                App("PuTTY release 0.85 (64-bit)", null, "0.85.0.0"),
                App("Node.js LTS", "nodejs-lts", "26.13.1", shared),
                App("Node.js Current", "nodejs.install", "26.13.1", shared),
                App("Python 3.12", "winget:Python.Python.3.12", "3.12.8"),
                App("Python 3.13", "winget:Python.Python.3.13", "3.13.1"),
                App("Steam", "winget:Valve.Steam", "2.10"),
                App("Steamworks Common Redistributables", null, "1.0"),
                App("Stray", null, null, steamGame),
                App("Fortnite", null, null, epicGame),
                App("Sleekmeeter", null, "0.23.0-beta.6"),
                new CaptureChoice { Name = "Disable telemetry", Detail = "Verified Windows setting" }
            };
            var aside = new List<SetAside>();
            var catalog = new[] { "vcredist-all", "vcredist140", "dotnet-8.0-desktopruntime", "dotnet-desktopruntime", "claude", "nodejs-lts", "nodejs.install", "msedge" };
            var apps = CopyList.Tidy(choices, catalog, aside);
            Func<string, int> count = name => apps.Count(a => a.Name == name);
            string names = string.Join(", ", apps.Select(a => a.Name).ToArray());
            check(apps.All(a => a.IsApp), "Windows settings stay out of the app list");
            foreach (string hidden in new[] { "WindowsAppRuntime.1.7", "Microsoft.UI.Xaml.2.8", "App Installer", "Windows SDK AddOn", "vs_CoreEditorFonts", "Mozilla Maintenance Service", "Microsoft Edge", "NVIDIA Graphics Driver 621.47", "AMD Chipset Software", "Steamworks Common Redistributables" })
                check(count(hidden) == 0 && aside.Exists(s => s.Name == hidden), "Set aside, with a reason: " + hidden);
            check(aside.Find(s => s.Name == "AMD Chipset Software").Reason == CopyList.Driver && aside.Find(s => s.Name == "App Installer").Reason == CopyList.WindowsPart, "Set-aside reasons say why");
            check(aside.Exists(s => s.Name == "Stray" && s.Reason == CopyList.Game) && aside.Exists(s => s.Name == "Fortnite" && s.Reason == CopyList.Game), "Launcher games are set aside for their launcher");
            var vc = apps.Where(a => a.Name.StartsWith("Visual C++")).ToList();
            check(vc.Count == 1 && vc[0].Bundle && vc[0].PackageKey == "vcredist-all" && vc[0].Grouped.Count == 3, "Visual C++ runtimes become one all-versions row (" + names + ")");
            var dotnet = apps.Where(a => a.Name.Contains(".NET")).ToList();
            check(dotnet.Count == 1 && dotnet[0].Bundle && dotnet[0].Detail == "versions 8, 11", ".NET runtimes become one row with one package per version (" + (dotnet.Count == 1 ? dotnet[0].Detail : names) + ")");
            var recipe = new SetupRecipe();
            dotnet[0].Apply(recipe);
            check(recipe.Apps.Count == 2 && recipe.Apps.Contains("dotnet-8.0-desktopruntime") && recipe.Apps.Contains("winget:Microsoft.DotNet.DesktopRuntime.11") && recipe.ManualApps.Count == 0, ".NET row installs each kept version once and no manual entries");
            check(count("Voicemeeter") == 1 && count("Voicemeeter, The Virtual Mixing Console") == 0 && count("Steam Link") == 1, "A package and its uninstall entry are one row");
            var claude = apps.Where(a => a.Name == "Claude").ToList();
            check(claude.Count == 1 && claude[0].PackageKey == "claude" && claude[0].Version == null, "The same app from two sources is one row, without a stale version to pin");
            check(count("PuTTY") == 1 && count("PuTTY release 0.85 (64-bit)") == 0, "A longer uninstall name with the same version joins its package");
            check(apps.Count(a => a.Name.StartsWith("Node.js")) == 1, "LTS and Current packages of one install are one row");
            check(count("Python 3.12") == 1 && count("Python 3.13") == 1, "Different versions of an app stay separate");
            check(CopyList.Reason(App("Outlook for Windows", "winget:Microsoft.Outlook", "1.2026")) == CopyList.WindowsPart, "The Outlook that comes with Windows is set aside");
            check(count("Steam") == 1 && count("Sleekmeeter") == 1, "Real apps stay, with or without a package (" + names + ")");
            check(apps.Count == 11, "Copy list size (" + names + ")");
            check(CopyList.SameAppToken("Mozilla Firefox (x64 en-GB)") == "mozillafirefox" && CopyList.SameAppToken("Node.js LTS") == "nodejs", "Same-app names ignore architecture, language and channel");
        }
    }
}
