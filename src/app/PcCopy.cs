// Freshkit - Copy this PC: everything about one app that a PC copy keeps (package, settings folders, running
// processes, startup state), and the recipe lines that carry it. Finding things is read-only; no UI code.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace Freshkit
{
    internal sealed class CopyItem
    {
        public CaptureChoice Choice;
        public string Name { get { return Choice.Name; } }
        /// Built-in backup profile for this app (closing and restoring follow its rules), or null.
        public BackupProfile BuiltIn;
        /// Settings folders found by name, for apps without a built-in profile: root and relative path.
        public readonly List<BackupRule> Found = new List<BackupRule>();
        public long Bytes; public int Files;
        public string SettingsNote = "";
        public readonly List<string> Processes = new List<string>();
        public bool? StartsWithWindows;
        public bool HasSettings { get { return BuiltIn != null || Found.Count > 0; } }
        public string ProfileId { get { return BuiltIn != null ? BuiltIn.Id : PcCopy.ProfileId(PcCopy.DisplayName(Name)); } }
    }

    internal static class PcCopy
    {
        /// Folders that hold many apps, never one app's settings.
        static readonly HashSet<string> Shared = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "Microsoft", "Packages", "Programs", "Temp", "Comms", "ConnectedDevicesPlatform", "CrashDumps", "D3DSCache", "NVIDIA", "NVIDIA Corporation",
            "Intel", "AMD", "Apple", "Google", "Mozilla", "Adobe", "Windows", "Publishers", "Package Cache", "PlaceholderTileLogoFolder", "Squirrel", "SquirrelTemp",
            "Application Data", "History", "Local", "Roaming", "Microsoft Corporation", "Steam", "Valve", "Electron", "npm", "pip", "Code" };
        /// Same as the engine's defaults for added settings rules (Runner.ps1).
        internal static readonly string[] Exclude = { "*.log", "*.tmp", "cache", "GPUCache", "Cookies*", "Login Data*", "hosts.yml" };
        public const long MaxBytes = 300L * 1024 * 1024;

        internal static string ProfileId(string name)
        {
            string slug = Regex.Replace((name ?? "").ToLowerInvariant(), "[^a-z0-9]+", "-").Trim('-');
            if (slug.Length > 40) slug = slug.Substring(0, 40).Trim('-');
            return "copy-" + (slug.Length == 0 ? "app" : slug);
        }

        /// The app name as Windows lists it, without version or architecture: the restore checks the uninstall list for it.
        internal static string DisplayName(string name)
        {
            string value = Regex.Replace(name ?? "", @"\s+v?\d+(\.\d+)+.*$", "");
            value = Regex.Replace(value, @"\s*\((x64|x86|64-bit|32-bit|User|Machine)\)\s*$", "", RegexOptions.IgnoreCase);
            return value.Replace("|", " ").Trim();
        }

        static string Clean(string value)
        {
            value = Regex.Replace(value ?? "", @"(,?\s+(Inc|LLC|Ltd|GmbH|Corp|Corporation|Co|Limited|Software|Technologies)\.?)+$", "", RegexOptions.IgnoreCase);
            return value.Trim().Trim('.', ',');
        }

        /// Folder names under %APPDATA% and %LOCALAPPDATA% that may hold this app's settings, most specific first.
        internal static List<string> Candidates(string name, string publisher, string installFolder)
        {
            var list = new List<string>();
            Action<string> add = delegate (string value)
            {
                value = (value ?? "").Trim();
                if (value.Length < 3 || value.IndexOfAny(Path.GetInvalidPathChars()) >= 0 || value.Contains("..") || value.Contains(":")) return;
                string leaf = value.Contains("\\") ? value.Substring(value.LastIndexOf('\\') + 1) : value;
                if (Shared.Contains(leaf) || leaf.Length < 3) return;
                if (!list.Exists(x => x.Equals(value, StringComparison.OrdinalIgnoreCase))) list.Add(value);
            };
            string display = DisplayName(name), owner = Clean(publisher), folder = StartupApps.FolderName(installFolder);
            if (owner.Length > 0) { add(owner + "\\" + display); if (folder.Length > 0) add(owner + "\\" + folder); }
            add(display);
            if (folder.Length > 0) add(folder);
            add(display.Replace(" ", ""));
            return list;
        }

        static bool Excluded(string relative)
        {
            string name = Path.GetFileName(relative);
            foreach (string pattern in Exclude)
            {
                string regex = "^" + Regex.Escape(pattern).Replace("\\*", ".*").Replace("\\?", ".") + "$";
                if (Regex.IsMatch(name, regex, RegexOptions.IgnoreCase)) return true;
            }
            return false;
        }

        /// Size of a settings folder as the backup engine would copy it. Stops counting past MaxBytes.
        internal static long Measure(string folder, out int files, out string reason)
        {
            files = 0; reason = null; long bytes = 0;
            var pending = new Stack<string>(); pending.Push(folder);
            while (pending.Count > 0)
            {
                string current = pending.Pop();
                if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0) { reason = "contains a link"; return -1; }
                foreach (string child in Directory.GetFileSystemEntries(current))
                {
                    if (Excluded(child.Substring(folder.Length))) continue;
                    if (Directory.Exists(child))
                    {
                        if (Path.GetFileName(child).Equals("User Data", StringComparison.OrdinalIgnoreCase)) { reason = "looks like a browser profile"; return -1; }
                        pending.Push(child); continue;
                    }
                    if ((File.GetAttributes(child) & FileAttributes.ReparsePoint) != 0) continue;
                    files++; bytes += new FileInfo(child).Length;
                    if (bytes > MaxBytes) { reason = "is larger than " + (MaxBytes / 1048576) + " MB"; return -1; }
                }
            }
            return bytes;
        }

        /// Finds settings folders for apps that have no built-in backup profile. Read-only.
        public static void FindSettings(CopyItem item, Dictionary<string, string> roots)
        {
            var record = item.Choice.Record;
            foreach (string root in new[] { "APPDATA", "LOCALAPPDATA" })
            {
                string basePath;
                if (!roots.TryGetValue(root, out basePath) || string.IsNullOrEmpty(basePath)) continue;
                foreach (string candidate in Candidates(item.Name, record == null ? null : record.Publisher, record == null ? null : record.InstallLocation))
                {
                    string full = Path.Combine(basePath, candidate);
                    if (!Directory.Exists(full)) continue;
                    // A program folder isn't settings (per-user installs live in %LOCALAPPDATA%).
                    if (record != null && !string.IsNullOrEmpty(record.InstallLocation) && SteamLibraries.ValidPath(record.InstallLocation) &&
                        (SteamLibraries.SamePath(full, record.InstallLocation) || record.InstallLocation.TrimEnd('\\').StartsWith(full.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase))) continue;
                    int files; string reason;
                    long bytes;
                    try { bytes = Measure(full, out files, out reason); }
                    catch (Exception ex) { files = 0; bytes = -1; reason = "couldn't be read (" + ex.Message + ")"; }
                    if (bytes < 0) { item.SettingsNote = "%" + root + "%\\" + candidate + " skipped: it " + reason + "."; continue; }
                    if (files == 0) continue;
                    item.Found.Add(new BackupRule { Root = root, Path = candidate });
                    item.Bytes += bytes; item.Files += files;
                    break; // one folder per root: the most specific name
                }
            }
        }

        /// A built-in profile that belongs to this app, matched by the same uninstall-name rule the restore uses.
        public static BackupProfile BuiltInFor(string name, List<BackupProfile> profiles, Dictionary<string, string> patterns)
        {
            foreach (var profile in profiles)
            {
                string pattern;
                if (!patterns.TryGetValue(profile.Id, out pattern) || string.IsNullOrEmpty(pattern)) continue;
                try { if (Regex.IsMatch(name ?? "", pattern)) return profile; }
                catch (ArgumentException) { }
            }
            return null;
        }

        /// "versionPattern" of every built-in profile, which matches the app's name in Windows' uninstall list.
        public static Dictionary<string, string> BuiltInPatterns()
        {
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (object p in J.A(Engine.Json.DeserializeObject(Engine.ReadResourceText("payload/Settings.Profiles.json")), "profiles"))
                result[J.S(p, "id")] = J.S(p, "versionPattern");
            return result;
        }

        /// ::CONFIG lines for the found folders, inserted into the recipe's settings section so backup and restore use them.
        public static string AddSettingsRules(string listText, IEnumerable<CopyItem> items)
        {
            var lines = new StringBuilder();
            foreach (var item in items)
            {
                if (item.BuiltIn != null || item.Found.Count == 0) continue;
                string processes = string.Join(",", item.Processes.FindAll(p => Regex.IsMatch(p, @"\A[A-Za-z0-9._-]+\z")).ToArray());
                foreach (var rule in item.Found)
                    lines.Append("::CONFIG " + item.ProfileId + "|" + DisplayName(item.Name) + "|" + rule.Root + "|" + rule.Path + (processes.Length > 0 ? "|" + processes : "") + "\r\n");
            }
            if (lines.Length == 0) return listText;
            int end = listText.IndexOf("::END_CONFIG", StringComparison.Ordinal);
            if (end < 0) return listText.TrimEnd('\r', '\n') + "\r\n::BEGIN_CONFIG\r\n" + lines + "::END_CONFIG\r\n";
            return listText.Insert(end, lines.ToString());
        }

        // ---------------------------------------------------------------- pinned versions
        static readonly Regex PinVersion = new Regex(@"\A[0-9A-Za-z][0-9A-Za-z.+_-]{0,63}\z");

        /// Package versions recorded in a recipe's ::BEGIN_PINS section (::PIN key|version).
        public static Dictionary<string, string> ReadPins(string listText)
        {
            var pins = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            Match section = Regex.Match(listText ?? "", @"(?ms)^::BEGIN_PINS\r?\n(?<body>.*?)^::END_PINS\r?$");
            if (!section.Success) return pins;
            foreach (Match m in Regex.Matches(section.Groups["body"].Value, @"(?m)^::PIN\s+([^|\r\n]+)\|([^|\r\n]+)\r?$"))
            {
                string key = m.Groups[1].Value.Trim(), version = m.Groups[2].Value.Trim();
                if (!PinVersion.IsMatch(version) || key.StartsWith("github:", StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Invalid pinned version: " + m.Value.Trim());
                pins[key] = version;
            }
            return pins;
        }

        /// Replaces the recipe's pins. GitHub apps are left out: Freshkit installs their latest release.
        public static string WritePins(string listText, Dictionary<string, string> pins)
        {
            string text = Regex.Replace(listText ?? "", @"(?ms)^::BEGIN_PINS\r?\n.*?^::END_PINS\r?\n?", "");
            var lines = new StringBuilder();
            foreach (var pin in pins)
                if (!pin.Key.StartsWith("github:", StringComparison.OrdinalIgnoreCase) && pin.Value != null && PinVersion.IsMatch(pin.Value) && pin.Value != "Unknown")
                    lines.Append("::PIN " + pin.Key + "|" + pin.Value + "\r\n");
            if (lines.Length == 0) return text;
            return text.TrimEnd('\r', '\n') + "\r\n::BEGIN_PINS\r\n" + lines + "::END_PINS\r\n";
        }
    }
}
