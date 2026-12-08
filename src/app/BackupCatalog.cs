using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Freshkit
{
    internal sealed class BackupRule { public string Root, Path; }
    internal sealed class BackupProfile
    {
        public string Id, Name, GitHubRepo;
        public List<BackupRule> Rules = new List<BackupRule>();
        // Locations earlier versions of a built-in profile used (older backups and session lists may still name them).
        public List<string> Known = new List<string>();
        public bool BuiltIn;
        public List<string> Processes = new List<string>(), Exclude = new List<string>();
    }
    internal sealed class BackupAvailability
    {
        public string Status, Error = "";
        public long Bytes;
        public int Files, RegistryValues;
        public bool Running;
        public string Size
        {
            get { if (Files == 0) return RegistryValues > 0 ? "registry" : "";
                return Bytes < 1024 ? Bytes + " B" : Bytes < 1048576 ? (Bytes / 1024.0).ToString("0.#") + " KB" : (Bytes / 1048576.0).ToString("0.#") + " MB"; }
        }
        public string Detail
        {
            get { if (Error.Length == 0 && Files == 0 && RegistryValues > 0) return RegistryValues + " registry value" + (RegistryValues == 1 ? "" : "s");
                return Error.Length > 0 ? Error : Files + " file" + (Files == 1 ? "" : "s") + ", about " +
                (Bytes < 1024 ? Bytes + " B" : Bytes < 1048576 ? (Bytes / 1024.0).ToString("0.#") + " KB" : (Bytes / 1048576.0).ToString("0.#") + " MB") +
                (RegistryValues > 0 ? " + " + RegistryValues + " registry values" : ""); }
        }
    }
    internal static class BackupCatalog
    {
        internal static List<BackupProfile> LoadBuiltIn()
        {
            var profiles = new List<BackupProfile>();
            foreach (object p in J.A(Engine.Json.DeserializeObject(Engine.ReadResourceText("payload/Settings.Profiles.json")), "profiles"))
            {
                var item = new BackupProfile { Id = J.S(p, "id"), Name = J.S(p, "name"), BuiltIn = true };
                // These built-in profiles are tied to repositories whose names are shared by unrelated apps.
                if (item.Id == "afterclip") item.GitHubRepo = "minimalhandle/Afterclip";
                if (item.Id == "sleekmeeter") item.GitHubRepo = "minimalhandle/Sleekmeeter";
                foreach (object r in J.A(p, "rules")) { item.Rules.Add(new BackupRule { Root = J.S(r, "root"), Path = J.S(r, "path") }); item.Known.Add(J.S(r, "root") + ":" + J.S(r, "path")); }
                foreach (object r in J.A(p, "legacyRules")) item.Known.Add(J.S(r, "root") + ":" + J.S(r, "path"));
                foreach (object s in J.A(p, "processes")) item.Processes.Add(Convert.ToString(s));
                foreach (object s in J.A(p, "exclude")) item.Exclude.Add(Convert.ToString(s));
                profiles.Add(item);
            }
            return profiles;
        }

        public static List<BackupProfile> Load(string session)
        {
            var profiles = LoadBuiltIn();
            foreach (ProfileEntry p in ListFile.Parse(session).Profiles)
            {
                BackupProfile item = profiles.Find(x => x.Id.Equals(p.Id, StringComparison.OrdinalIgnoreCase));
                // Session lines that only repeat a built-in profile's own (current or earlier) locations keep the built-in profile,
                // so lists saved before a profile was improved still get the improved one.
                if (item != null && item.BuiltIn && p.Locations.TrueForAll(l => item.Known.Exists(k => k.Equals(l, StringComparison.OrdinalIgnoreCase)))) continue;
                if (item == null) { item = new BackupProfile { Id = p.Id, Exclude = new List<string> { "*.log", "*.tmp", "cache", "GPUCache", "Cookies*", "Login Data*", "hosts.yml" } }; profiles.Add(item); }
                item.Name = p.Name; item.Rules.Clear(); item.BuiltIn = false;
                var unique = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (string location in p.Locations)
                {
                    int colon = location.IndexOf(':');
                    string root = location.Substring(0, colon), path = location.Substring(colon + 1);
                    if (!unique.Add(location)) throw new InvalidDataException("Duplicate settings rule: " + location);
                    if (root != "APPDATA" && root != "LOCALAPPDATA" && root != "USERPROFILE" && root != "DOCUMENTS" && root != "HKCU") throw new InvalidDataException("Unsupported settings root: " + root);
                    if (string.IsNullOrEmpty(path) || Path.IsPathRooted(path) || path.Contains(":") || Regex.IsMatch(path, @"(^|[\\/])\.\.?([\\/]|$)|[\x00-\x1f]")) throw new InvalidDataException("Invalid relative settings path: " + path);
                    if (root == "HKCU" && (!Regex.IsMatch(path, @"^Software\\[^\\]+", RegexOptions.IgnoreCase) || Regex.IsMatch(path, @"^Software\\(Classes|Policies|Microsoft\\Windows)(\\|$)", RegexOptions.IgnoreCase))) throw new InvalidDataException("Registry rules must target app-specific HKCU Software keys.");
                    item.Rules.Add(new BackupRule { Root = root, Path = path });
                }
            }
            // Explicit opt-outs; absence from a legacy/session list never disables built-ins.
            foreach (Match m in Regex.Matches(session, @"(?m)^::NOCONFIG\s+([^|\r\n]+)\|")) profiles.RemoveAll(p => p.Id.Equals(m.Groups[1].Value.Trim(), StringComparison.OrdinalIgnoreCase));
            foreach (Match m in Regex.Matches(session, @"(?m)^::CONFIG\s+([^|\r\n]+)\|[^\r\n]*$"))
            {
                string[] fields = m.Value.Split('|');
                var p = profiles.Find(x => x.Id.Equals(m.Groups[1].Value.Trim(), StringComparison.OrdinalIgnoreCase));
                if (p != null && fields.Length == 5) foreach (string process in fields[4].Split(','))
                    if (process.Trim().Length > 0)
                    {
                        string name = Regex.Replace(process.Trim(), @"\.exe$", "", RegexOptions.IgnoreCase);
                        if (!Regex.IsMatch(name, @"\A[A-Za-z0-9._-]+\z")) throw new InvalidDataException("Invalid process name: " + name);
                        p.Processes.Add(name);
                    }
            }
            return profiles;
        }

        internal static HashSet<string> InstalledProfiles(string list, List<BackupProfile> profiles)
        {
            string work = null, engine = null;
            try
            {
                work = Engine.ExtractWork(); engine = Engine.ExtractEngine();
                File.WriteAllText(Path.Combine(work, "lists.txt"), list, new System.Text.UTF8Encoding(false));
                string output;
                int code = Proc.Capture(Engine.PowerShellPath, Engine.RunnerArguments(work, engine, "SettingsInventory", null, null, true), out output, 15000);
                if (code != 0) throw new IOException("Installed settings profiles could not be checked.");
                var result = ReadInstalledProfiles(Engine.Json.DeserializeObject(output.Trim()));
                if (profiles.Exists(p => !string.IsNullOrEmpty(p.GitHubRepo)))
                {
                    var snapshot = InstalledSnapshot.Capture();
                    foreach (var profile in profiles)
                    {
                        if (string.IsNullOrEmpty(profile.GitHubRepo)) continue;
                        if (snapshot.Resolve("github", profile.GitHubRepo, profile.Name).Confirmed) result.Add(profile.Id);
                        else result.Remove(profile.Id);
                    }
                }
                return result;
            }
            finally { Engine.Cleanup(work); Engine.Cleanup(engine); }
        }

        internal static HashSet<string> ReadInstalledProfiles(object inventory)
        {
            var ids = J.Get(inventory, "Installed") as object[];
            if (ids == null) throw new InvalidDataException("Invalid settings inventory.");
            var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (object id in ids) if (id is string) result.Add((string)id);
            return result;
        }

        public static Dictionary<string, string> Roots()
        {
            return new Dictionary<string, string> {
                { "APPDATA", Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData) },
                { "LOCALAPPDATA", Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData) },
                { "USERPROFILE", Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) },
                { "DOCUMENTS", Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments) },
                // Built-in profiles only (G HUB); session CONFIG rules can't use it.
                { "PROGRAMDATA", Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData) } };
        }
        internal static Func<HashSet<string>> RunningHook;   // end-to-end tests: the app names they pretend are open
        public static HashSet<string> RunningProcesses()
        {
            if (RunningHook != null) return RunningHook();
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (Process p in Process.GetProcesses()) using (p) { try { names.Add(p.ProcessName); } catch { } }
            return names;
        }
        static bool Excluded(BackupProfile p, string relative)
        {
            foreach (string pattern in p.Exclude)
            {
                string regex = "^" + Regex.Escape(pattern).Replace("\\*", ".*").Replace("\\?", ".") + "$";
                if (Regex.IsMatch(Path.GetFileName(relative), regex, RegexOptions.IgnoreCase) || Regex.IsMatch(relative.Replace('\\', '/'), regex, RegexOptions.IgnoreCase)) return true;
            }
            return false;
        }
        static void PlainPath(string path)
        {
            for (string node = Path.GetFullPath(path); !string.IsNullOrEmpty(node); node = Path.GetDirectoryName(node))
                if ((File.Exists(node) || Directory.Exists(node)) && (File.GetAttributes(node) & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("A settings path contains a link. It will not be followed.");
        }
        internal static void CheckNewArchivePath(string path)
        {
            path = Path.GetFullPath(path);
            if (!string.Equals(Path.GetExtension(path), ".zip", StringComparison.OrdinalIgnoreCase))
                throw new IOException("Choose a .zip file for the backup.");
            PlainPath(path);
            if (File.Exists(path) || Directory.Exists(path)) throw new IOException("The backup destination already exists. Choose a new filename.");
            if (!Directory.Exists(Path.GetDirectoryName(path))) throw new IOException("The backup destination folder does not exist.");
        }
        public static BackupAvailability Discover(BackupProfile profile, Dictionary<string, string> roots, HashSet<string> running)
        {
            var result = new BackupAvailability();
            bool appRunning = profile.Processes.Exists(p => running.Contains(p));
            try
            {
                foreach (BackupRule rule in profile.Rules)
                {
                    if (rule.Root == "HKCU")
                    {
                        if (!Regex.IsMatch(rule.Path, @"^Software\\[^\\]+", RegexOptions.IgnoreCase) || Regex.IsMatch(rule.Path, @"^Software\\(Classes|Policies|Microsoft\\Windows)(\\|$)", RegexOptions.IgnoreCase)) throw new IOException("Invalid registry settings path.");
                        ScanRegistry(rule.Path, result); continue;
                    }
                    string root;
                    if (!roots.TryGetValue(rule.Root, out root) || string.IsNullOrEmpty(root)) throw new IOException("Settings root is unavailable: " + rule.Root);
                    string basePath = Path.GetFullPath(root).TrimEnd('\\') + "\\";
                    string target = Path.GetFullPath(Path.Combine(basePath, rule.Path));
                    if (Path.IsPathRooted(rule.Path) || !target.StartsWith(basePath, StringComparison.OrdinalIgnoreCase)) throw new IOException("Settings path escapes its root.");
                    PlainPath(target);
                    if (File.Exists(target)) { if (!Excluded(profile, Path.GetFileName(target))) { result.Files++; result.Bytes += new FileInfo(target).Length; } continue; }
                    if (!Directory.Exists(target)) continue;
                    var pending = new Stack<string>(); pending.Push(target);
                    while (pending.Count > 0) foreach (string child in Directory.GetFileSystemEntries(pending.Pop()))
                    {
                        PlainPath(child);
                        string relative = child.Substring(target.TrimEnd('\\').Length + 1);
                        if (Excluded(profile, relative)) continue;
                        if (Directory.Exists(child)) pending.Push(child);
                        else { result.Files++; result.Bytes += new FileInfo(child).Length; }
                    }
                }
                result.Running = appRunning;
                result.Status = appRunning ? "App running" : result.Files + result.RegistryValues > 0 ? "Settings found" : "Nothing to back up";
                if (appRunning) result.Error = "Close it completely (including its tray icon) before backing up.";
            }
            catch (Exception ex) { result.Status = "Unable to check"; result.Error = ex.Message; }
            return result;
        }
        static void ScanRegistry(string path, BackupAvailability result)
        {
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(path))
            {
                if (key == null) return;
                foreach (string name in key.GetValueNames()) if (!Regex.IsMatch(name, "password|token|secret|credential", RegexOptions.IgnoreCase)) result.RegistryValues++;
                foreach (string child in key.GetSubKeyNames()) ScanRegistry(path + "\\" + child, result);
            }
        }
    }
}
