// Freshkit - game library drive: one folder (such as D:\Games) for Steam, Epic, GOG and emulators.
// Only changes what the user ticked, and only while that launcher is closed. No UI code.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace Freshkit
{
    internal static class GameLibrary
    {
        public static string EpicSettingsPath
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"EpicGamesLauncher\Saved\Config\Windows\GameUserSettings.ini"); }
        }

        /// Null when the folder can hold games, otherwise the reason it can't.
        public static string Check(string root)
        {
            if (!SteamLibraries.ValidPath(root)) return "Choose a folder on a drive, such as D:\\Games.";
            string full = SteamLibraries.Normalize(root);
            if (full.Length <= 3) return "Choose or create a folder on the drive (such as D:\\Games) instead of the drive itself.";
            foreach (var special in new[] { Environment.SpecialFolder.Windows, Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86 })
            {
                string folder = Environment.GetFolderPath(special);
                if (folder.Length > 0 && (SteamLibraries.SamePath(full, folder) || full.StartsWith(folder.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase)))
                    return "Choose a folder outside Windows and Program Files.";
            }
            if (!Directory.Exists(Path.GetPathRoot(full))) return "That drive isn't available.";
            return null;
        }

        /// Sets key=value in an INI section, adding the section or key when missing. Other lines are kept as they are.
        internal static string SetIniValue(string ini, string section, string key, string value)
        {
            var lines = new List<string>(Regex.Split(ini ?? "", @"\r?\n"));
            if (lines.Count > 0 && lines[lines.Count - 1].Length == 0) lines.RemoveAt(lines.Count - 1);
            int start = lines.FindIndex(l => l.Trim().Equals("[" + section + "]", StringComparison.OrdinalIgnoreCase));
            if (start < 0) { lines.Add("[" + section + "]"); lines.Add(key + "=" + value); return string.Join("\r\n", lines.ToArray()) + "\r\n"; }
            int end = lines.FindIndex(start + 1, l => l.TrimStart().StartsWith("[", StringComparison.Ordinal));
            if (end < 0) end = lines.Count;
            for (int i = start + 1; i < end; i++)
                if (Regex.IsMatch(lines[i], "^\\s*" + Regex.Escape(key) + "\\s*=", RegexOptions.IgnoreCase)) { lines[i] = lines[i].Substring(0, lines[i].IndexOf('=')).Trim() + "=" + value; return string.Join("\r\n", lines.ToArray()) + "\r\n"; }
            lines.Insert(end, key + "=" + value);
            return string.Join("\r\n", lines.ToArray()) + "\r\n";
        }

        public static List<string> Apply(string root, bool steam, bool epic, bool gog, bool emulators, Func<string, bool> running)
        {
            var report = new List<string>();
            string error = Check(root);
            if (error != null) throw new InvalidOperationException(error);
            root = SteamLibraries.Normalize(root);
            Directory.CreateDirectory(root);
            if (steam)
            {
                string library = Path.Combine(root, "SteamLibrary");
                Directory.CreateDirectory(Path.Combine(library, "steamapps"));
                bool complete;
                string message = SteamLibraries.ApplyToInstalledSteam(new List<string> { library }, running, out complete);
                report.Add("Steam: " + (message ?? "nothing to change.") + (complete ? " Choose it as the default in Steam > Settings > Storage." : ""));
            }
            if (epic)
            {
                string folder = Path.Combine(root, "Epic Games"), ini = EpicSettingsPath;
                Directory.CreateDirectory(folder);
                if (running("EpicGamesLauncher")) report.Add("Epic Games: the launcher is running, so its default folder wasn't changed. Exit it from the tray and try again, or choose " + folder + " when you install a game.");
                else if (!File.Exists(ini)) report.Add("Epic Games: the launcher hasn't been set up on this PC yet. Choose " + folder + " when you install a game.");
                else
                {
                    string before; Encoding encoding;
                    using (var reader = new StreamReader(ini, new UTF8Encoding(false), true)) { before = reader.ReadToEnd(); encoding = reader.CurrentEncoding; }
                    File.Copy(ini, ini + ".freshkit-backup", true);
                    File.WriteAllText(ini, SetIniValue(before, "Launcher", "DefaultAppInstallLocation", folder), encoding);
                    report.Add("Epic Games: new games install to " + folder + ".");
                }
            }
            if (gog)
            {
                string folder = Path.Combine(root, "GOG Games");
                Directory.CreateDirectory(folder);
                report.Add("GOG Galaxy: created " + folder + ". Select it in GOG Galaxy > Settings > Installing, updating (Galaxy keeps this setting to itself).");
            }
            if (emulators)
            {
                foreach (string name in new[] { "ROMs", "BIOS" }) Directory.CreateDirectory(Path.Combine(root, "Emulators", name));
                report.Add("Emulators: created " + Path.Combine(root, "Emulators") + " with ROMs and BIOS folders. Point each emulator's game list at the ROMs folder.");
            }
            return report;
        }
    }
}
