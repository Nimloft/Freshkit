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
        }
    }
}
