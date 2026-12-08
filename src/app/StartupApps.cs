// Freshkit - apps that start with Windows: Run keys and Startup folders, with the on/off state Task Manager keeps
// in Explorer\StartupApproved. Reading never changes anything; SetUser only writes the current user's approval values.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Freshkit
{
    internal sealed class StartupEntry
    {
        public string Scope = "", Name = "", Command = "";
        public bool Enabled = true;
        /// HKCU and the user's Startup folder can be changed without administrator rights.
        public bool UserScope { get { return Scope == "HKCU" || Scope == "UserFolder"; } }
        public string Location
        {
            get
            {
                switch (Scope)
                {
                    case "HKCU": return "Your Run key";
                    case "HKLM": return "All users' Run key";
                    case "HKLM32": return "All users' Run key (32-bit)";
                    case "UserFolder": return "Your Startup folder";
                    case "CommonFolder": return "All users' Startup folder";
                    default: return Scope;
                }
            }
        }
        public string Key { get { return Scope + "|" + Name; } }
    }

    /// One app the user didn't have starting with Windows. Its new startup entries are switched off after setup.
    internal sealed class StartupRule { public string App = "", Folder = ""; }

    internal static class StartupApps
    {
        const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string Run32 = @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Run";
        const string Approved = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\";

        static string ApprovedKey(string scope)
        {
            return Approved + (scope == "HKLM32" ? "Run32" : scope.EndsWith("Folder", StringComparison.Ordinal) ? "StartupFolder" : "Run");
        }

        /// Explorer's StartupApproved value: the first byte is even (02, 06) when enabled and odd (03, 07) when switched off.
        internal static bool IsEnabled(byte[] approval)
        {
            return approval == null || approval.Length == 0 || (approval[0] & 1) == 0;
        }

        internal static byte[] Approval(bool enabled, DateTime utc)
        {
            var data = new byte[12];
            data[0] = (byte)(enabled ? 2 : 3);
            if (!enabled) Array.Copy(BitConverter.GetBytes(utc.ToFileTimeUtc()), 0, data, 4, 8);
            return data;
        }

        public static List<StartupEntry> Read(List<string> errors)
        {
            var list = new List<StartupEntry>();
            ReadRun(list, Registry.CurrentUser, Run, "HKCU", errors);
            ReadRun(list, Registry.LocalMachine, Run, "HKLM", errors);
            ReadRun(list, Registry.LocalMachine, Run32, "HKLM32", errors);
            ReadFolder(list, Environment.GetFolderPath(Environment.SpecialFolder.Startup), "UserFolder", Registry.CurrentUser, errors);
            ReadFolder(list, Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup), "CommonFolder", Registry.LocalMachine, errors);
            list.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
            return list;
        }

        static byte[] ReadApproval(RegistryKey hive, string scope, string name)
        {
            using (var key = hive.OpenSubKey(ApprovedKey(scope))) return key == null ? null : key.GetValue(name) as byte[];
        }

        static void ReadRun(List<StartupEntry> list, RegistryKey hive, string path, string scope, List<string> errors)
        {
            try
            {
                using (var key = hive.OpenSubKey(path))
                {
                    if (key == null) return;
                    foreach (string name in key.GetValueNames())
                    {
                        if (name.Length == 0) continue;
                        list.Add(new StartupEntry { Scope = scope, Name = name, Command = Convert.ToString(key.GetValue(name, "", RegistryValueOptions.DoNotExpandEnvironmentNames)),
                            Enabled = IsEnabled(ReadApproval(hive, scope, name)) });
                    }
                }
            }
            catch (Exception ex) { if (errors != null) errors.Add(scope + " startup entries: " + ex.Message); }
        }

        static void ReadFolder(List<StartupEntry> list, string folder, string scope, RegistryKey hive, List<string> errors)
        {
            try
            {
                if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) return;
                foreach (string file in Directory.GetFiles(folder))
                {
                    string name = Path.GetFileName(file);
                    if (name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)) continue;
                    list.Add(new StartupEntry { Scope = scope, Name = name, Command = file, Enabled = IsEnabled(ReadApproval(hive, scope, name)) });
                }
            }
            catch (Exception ex) { if (errors != null) errors.Add(scope + " startup folder: " + ex.Message); }
        }

        /// Switches a current-user entry on or off the way Task Manager does (the entry itself is kept).
        public static void SetUser(StartupEntry entry, bool enabled)
        {
            if (!entry.UserScope) throw new InvalidOperationException("All-users entries need administrator rights.");
            using (var key = Registry.CurrentUser.CreateSubKey(ApprovedKey(entry.Scope)))
                key.SetValue(entry.Name, Approval(enabled, DateTime.UtcNow), RegistryValueKind.Binary);
            entry.Enabled = enabled;
        }

        /// Lower-case letters and digits only, without a trailing version, edition or architecture.
        internal static string Token(string name)
        {
            string value = Regex.Replace(name ?? "", @"\s+v?\d+(\.\d+)+.*$", "");
            value = Regex.Replace(value.ToLowerInvariant(), @"\([^)]*\)|\.lnk$|\.exe$", " ");
            value = Regex.Replace(value, @"\b(x64|x86|64-bit|32-bit|version)\b", " ");
            return Regex.Replace(value, "[^a-z0-9]", "");
        }

        /// True when a startup entry belongs to the app: its name matches the app's name, or its command runs from the app's folder.
        /// The same rule runs in Startup.ps1 after setup.
        internal static bool Matches(StartupEntry entry, string appName, string installFolder)
        {
            string app = Token(appName), name = Token(entry.Name);
            if (app.Length >= 4 && name.Length >= 4 && (name.Contains(app) || app.Contains(name))) return true;
            string folder = (installFolder ?? "").Trim().Trim('"').TrimEnd('\\');
            if (folder.Length > 3 && SteamLibraries.ValidPath(folder))
            {
                string command = Environment.ExpandEnvironmentVariables(entry.Command ?? "").Replace('/', '\\');
                if (command.IndexOf(folder + "\\", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            }
            return false;
        }

        /// Startup state of an app on this PC: true (an enabled entry), false (entries exist but are off, or none),
        /// using only entries that match the app.
        internal static bool StartsWithWindows(List<StartupEntry> entries, string appName, string installFolder)
        {
            return entries.Exists(e => e.Enabled && Matches(e, appName, installFolder));
        }

        /// The folder leaf name kept in a PC copy: install paths change between PCs, folder names usually don't.
        internal static string FolderName(string installFolder)
        {
            try { string trimmed = (installFolder ?? "").Trim().Trim('"').TrimEnd('\\'); return trimmed.Length > 3 ? Path.GetFileName(trimmed) : ""; }
            catch (ArgumentException) { return ""; }
        }
    }
}
