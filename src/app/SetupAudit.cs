using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Freshkit
{
    internal sealed class AuditTarget
    {
        public SetupRecipe Recipe;
        public bool CheckDevices, Capture;
        public List<SetupStage> Stages;
        public List<AuditRow> ExtraChecklistItems;

        public static AuditTarget FromJob(JobSpec spec)
        {
            var recipe = new SetupRecipe { ListText = spec.ListText, HasWindowsSelections = true };
            if (spec.ManualApps != null) recipe.ManualApps.AddRange(spec.ManualApps);
            if ((spec.Action == "Install" || spec.Action == "Resume") && !string.IsNullOrEmpty(spec.Apps))
                recipe.Apps.AddRange(spec.Apps.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries));
            if (spec.DebloatArgs != null)
                for (int i = 0; i < spec.DebloatArgs.Count; i++)
                {
                    string arg = spec.DebloatArgs[i];
                    if (arg == "-Apps" && i + 1 < spec.DebloatArgs.Count) { recipe.Remove.AddRange(spec.DebloatArgs[++i].Split(',')); continue; }
                    if (arg == "-ForceRemoveEdge") { recipe.ForceEdge = true; continue; }
                    if (arg == "-CreateRestorePoint" || arg == "-RemoveApps") continue;
                    if (arg.StartsWith("-", StringComparison.Ordinal)) recipe.Tweaks.Add(arg.Substring(1));
                }
            return new AuditTarget { Recipe = recipe, CheckDevices = (spec.Action == "Install" && !spec.SkipDrivers) || spec.Action == "Drivers" || !string.IsNullOrEmpty(spec.DriverKit) };
        }
    }

    internal sealed class AuditDevice { public string Name, Id; public int Code; }
    internal sealed class AuditSnapshot
    {
        public DateTime CheckedUtc = DateTime.UtcNow;
        public InstalledSnapshot Registry;
        public bool WingetComplete, ChocoComplete, AppxComplete, DevicesComplete;
        public bool? RestartPending;
        public readonly Dictionary<string, string> Choco = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase), Winget = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase), Features = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public readonly HashSet<string> Appx = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string, string> WingetCatalog = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public readonly List<AuditDevice> Devices = new List<AuditDevice>();
        public readonly Dictionary<string, BackupAvailability> Backups = new Dictionary<string, BackupAvailability>(StringComparer.OrdinalIgnoreCase);
        public readonly List<string> Errors = new List<string>();
    }
    internal sealed class AuditRow
    {
        public string Category { get; set; }
        public string Key { get; set; }
        public string Name { get; set; }
        public string Status { get; set; }
        public string Detail { get; set; }
        public bool Issue { get { return Status != "Verified"; } }

        public string NextStep
        {
            get
            {
                if (!Issue) return "";
                string key = Key ?? "";
                if (Key == "restart") return "Check Windows Update for a restart request, then restart when ready and recheck.";
                if (Key == "default-apps") return "Choose your preferred browser and file associations in Default apps.";
                if (Key == "windows-update") return "Open Windows Update and check for outstanding updates.";
                if (Key == "steam") return "Exit Steam and reconnect the libraries in Freshkit, or open Steam's Settings → Storage and select Add drive.";
                if (key.StartsWith("restore:", StringComparison.Ordinal) || Key == "stage:Settings") return "Review the restore details, then use Retry failed on Progress.";
                if (key.StartsWith("manual:", StringComparison.Ordinal)) return "Find the installer on the publisher's site, install the app and open it once to finish setup.";
                if (Category == "Devices") return (Detail ?? "").IndexOf("problem code 28", StringComparison.Ordinal) >= 0
                    ? "Check Windows Update for optional drivers, or use the hardware manufacturer's support page for the device."
                    : "Open Device Manager and review the device's status.";
                if (Category == "Apps") return Status == "Missing" ? "Review the app's install result and retry failed items from Progress." : "Check Installed apps for this package, then run verification again.";
                if (Category == "Windows") return "Review the setting in Windows tweaks and recheck it.";
                if (key.StartsWith("stage:", StringComparison.Ordinal)) return "Review this stage on Progress and retry it if needed.";
                return "Recheck when the PC is ready.";
            }
        }
    }
    internal sealed class AuditReport
    {
        public DateTime CheckedUtc;
        public readonly List<AuditRow> Rows = new List<AuditRow>();
        /// Everything the check found wrong. Unknown is missing evidence, so it's counted separately.
        public int Attention { get { int n = 0; foreach (var row in Rows) if (row.Status != "Verified" && row.Status != "Unknown") n++; return n; } }
        public string Summary
        {
            get
            {
                int verified = 0, unknown = 0, attention = Attention;
                foreach (var row in Rows) if (row.Status == "Verified") verified++; else if (row.Status == "Unknown") unknown++;
                return verified + " verified · " + attention + (attention == 1 ? " needs" : " need") + " attention · " + unknown + " unknown";
            }
        }
    }

    internal sealed class CaptureChoice
    {
        public string Name, Detail;
        public Action<SetupRecipe> Apply;
        /// Copy this PC: what was found for an app (null for Windows settings).
        public bool IsApp;
        public string PackageKey, Version;
        public InstalledRecord Record;
        /// Copy this PC: one row standing for several runtime packages (no settings or startup entry of its own).
        public bool Bundle;
        public readonly List<string> Grouped = new List<string>();
    }

    internal static class PcCapture
    {
        internal static List<CaptureChoice> Propose(SetupRecipe catalog, AuditSnapshot facts, Debloat definitions)
        {
            var result = new List<CaptureChoice>();
            var matchedRecords = new Dictionary<InstalledRecord, CaptureChoice>();
            var catalogIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var capturedFamilies = new Dictionary<string, CaptureChoice>(StringComparer.OrdinalIgnoreCase);
            foreach (var package in ListFile.Parse(catalog.ListText).Packages)
            {
                string key = Data.KeyFor(package.Source, package.Id);
                if (package.IsWinget) catalogIds.Add(package.Id);
                var match = facts.Registry == null ? null : facts.Registry.Resolve(package.Source, package.Id, package.Name);
                bool exact = match != null && match.Confirmed && match.Reason != "Unique installed display name";
                bool listed = package.IsWinget ? facts.WingetCatalog.ContainsKey(package.Id) : package.Source == "choco" && facts.Choco.ContainsKey(package.Id);
                if (!exact && !listed) continue;
                string version;
                if (!(package.IsWinget ? facts.Winget : facts.Choco).TryGetValue(package.Id, out version)) version = null;
                if (package.IsGitHub) version = null;
                AddPackage(result, capturedFamilies, matchedRecords, match,
                    new CaptureChoice { Name = package.Name, Detail = key, Apply = recipe => recipe.Apps.Add(key), IsApp = true, PackageKey = key, Version = version });
            }
            var catalogPackages = ListFile.Parse(catalog.ListText).Packages;
            foreach (var entry in facts.WingetCatalog)
            {
                string id = entry.Key, name = CleanName(entry.Value);
                if (catalogIds.Contains(id)) continue;
                if (name.Length == 0) name = id;
                var match = facts.Registry == null ? null : facts.Registry.Resolve("winget", id, name);
                string wingetVersion;
                facts.Winget.TryGetValue(id, out wingetVersion);
                // A language or version variant of a catalog app (Firefox en-GB, Build Tools 2022) is that app's row switched to
                // the variant, never a second app: two entries for one app can't be told apart or switched later.
                var family = catalogPackages.Find(p => p.IsWinget &&
                    ((AppOptions.IsLocalizedFirefox(p.Id) && AppOptions.IsLocalizedFirefox(id)) || AppOptions.SameVersionFamily("winget", p.Id, id)));
                if (family != null)
                {
                    string baseKey = "winget:" + family.Id, variantKey = "winget:" + id, baseId = family.Id;
                    Action<SetupRecipe> apply = recipe => { recipe.SwitchWingetVariant(baseId, id); recipe.Apps.Remove(baseKey); if (!recipe.Apps.Contains(variantKey)) recipe.Apps.Add(variantKey); };
                    var existing = result.Find(c => c.PackageKey == baseKey);
                    if (existing != null)
                    {
                        // The catalog row matched too: winget's own ID says which variant is installed.
                        existing.Apply = apply; existing.Detail = variantKey; existing.PackageKey = variantKey;
                        if (wingetVersion != null) existing.Version = wingetVersion;
                        continue;
                    }
                    AddPackage(result, capturedFamilies, matchedRecords, match, new CaptureChoice { Name = VariantName(family, id), Detail = variantKey,
                        Apply = apply, IsApp = true, PackageKey = variantKey, Version = wingetVersion });
                    continue;
                }
                AddPackage(result, capturedFamilies, matchedRecords, match, new CaptureChoice { Name = name, Detail = "winget:" + id,
                    Apply = recipe => { recipe.AddWingetApp(id, name); recipe.Apps.Add("winget:" + id); }, IsApp = true, PackageKey = "winget:" + id, Version = wingetVersion });
            }
            if (facts.Registry != null)
            {
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var record in facts.Registry.VisibleRecords)
                {
                    string name = CleanName(record.Name);
                    if (name.Length == 0) continue;
                    CaptureChoice parent;
                    if (matchedRecords.TryGetValue(record, out parent) || capturedFamilies.TryGetValue(RegistrationFamily(record), out parent))
                    {
                        if (!string.Equals(name, parent.Name, StringComparison.OrdinalIgnoreCase)) AddGrouped(parent, name);
                        continue;
                    }
                    if (!seen.Add(name)) continue;
                    result.Add(new CaptureChoice { Name = name, Detail = "Manual install · no confirmed package match", Apply = recipe => recipe.ManualApps.Add(name), IsApp = true, Record = record, Version = record.Version });
                }
            }
            result.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
            if (definitions == null) return result;
            Func<string, bool> applied = id => { string state; return facts.Features.TryGetValue(id, out state) && state == "Applied"; };
            foreach (var toggle in definitions.AllToggles)
            {
                string id = toggle.FeatureId;
                if (applied(id)) result.Add(new CaptureChoice { Name = toggle.Label, Detail = "Verified Windows setting", Apply = recipe => { if (!recipe.Tweaks.Contains(id)) recipe.Tweaks.Add(id); } });
            }
            foreach (var choice in definitions.AllChoices)
            {
                var current = choice.Values.FindAll(ids => ids.Length > 0 && ids.All(applied));
                if (current.Count != 1) continue;
                string[] values = current[0];
                result.Add(new CaptureChoice { Name = choice.Label + " · " + choice.Options[choice.Values.IndexOf(values) + 1], Detail = "Verified Windows setting",
                    Apply = recipe => { foreach (string id in values) if (!recipe.Tweaks.Contains(id)) recipe.Tweaks.Add(id); } });
            }
            return result;
        }

        /// The name a catalog row takes when switched to a variant, as the options dialog names it.
        static string VariantName(PackageEntry family, string variantId)
        {
            var version = AppOptions.Versions("winget", family.Id).Find(v => string.Equals(v.PackageId, variantId, StringComparison.OrdinalIgnoreCase));
            if (version == null) return family.Name;
            return !string.IsNullOrEmpty(version.CatalogName) ? version.CatalogName : version.DisplayName;
        }

        static void AddPackage(List<CaptureChoice> result, Dictionary<string, CaptureChoice> families,
            Dictionary<InstalledRecord, CaptureChoice> records, InstalledMatch match, CaptureChoice choice)
        {
            string family = PackageFamily(choice.Detail);
            var record = match != null && match.Confirmed ? match.Record : null;
            CaptureChoice parent;
            if (families.TryGetValue(family, out parent) || (record != null && records.TryGetValue(record, out parent)))
                AddGrouped(parent, choice.Name + " · " + choice.Detail);
            else { parent = choice; result.Add(choice); if (record != null) choice.Record = record; }
            families[family] = parent;
            if (record != null) records[record] = parent;
        }

        static void AddGrouped(CaptureChoice parent, string label)
        {
            if (!parent.Grouped.Contains(label, StringComparer.OrdinalIgnoreCase)) parent.Grouped.Add(label);
        }

        static string PackageFamily(string key)
        {
            // Explicit package aliases keep similarly named apps and different editions separate.
            switch (key.ToLowerInvariant())
            {
                case "adobereader":
                case "winget:adobe.acrobat.reader.32-bit":
                case "winget:adobe.acrobat.reader.64-bit":
                case "winget:adobe.acrobat.reader.dc": return "Adobe Reader";
                case "icloud":
                case "winget:apple.icloud":
                case "winget:9pktq5699m62": return "iCloud";
                case "innosetup":
                case "winget:jrsoftware.innosetup": return "Inno Setup";
                case "git":
                case "git.install":
                case "winget:git.git": return "Git for Windows";
                default: return key;
            }
        }

        static string RegistrationFamily(InstalledRecord record)
        {
            string name = record.Name ?? "";
            string publisher = record.Publisher ?? "";
            if (Regex.IsMatch(name, @"^Adobe (?:(?:Acrobat )?Reader(?:\b|$)|Acrobat(?: \((?:64|32)-bit\))?$)", RegexOptions.IgnoreCase) &&
                publisher.StartsWith("Adobe", StringComparison.OrdinalIgnoreCase)) return "Adobe Reader";
            if (Regex.IsMatch(name, @"^iCloud(?: Outlook(?: Add-in)?| for Windows)?$", RegexOptions.IgnoreCase) &&
                publisher.StartsWith("Apple", StringComparison.OrdinalIgnoreCase)) return "iCloud";
            if (Regex.IsMatch(name, @"^Inno Setup(?: version)?(?:[ -]+(?:v?\d[\d.]*|\(x64\)|\(x86\)))*$", RegexOptions.IgnoreCase) &&
                (publisher.Equals("jrsoftware.org", StringComparison.OrdinalIgnoreCase) || publisher.Equals("Jordan Russell", StringComparison.OrdinalIgnoreCase))) return "Inno Setup";
            return "";
        }

        static string CleanName(string name)
        {
            string cleaned = Regex.Replace(name ?? "", @"[\x00-\x1f|]+", " ").Trim();
            return cleaned.Length <= 240 ? cleaned : cleaned.Substring(0, 240).TrimEnd();
        }
    }

    internal static class SetupAudit
    {
        static void Add(AuditReport report, string category, string key, string name, string status, string detail)
        { report.Rows.Add(new AuditRow { Category = category, Key = key, Name = name, Status = status, Detail = detail }); }

        public static AuditReport Evaluate(AuditTarget target, AuditSnapshot facts, Debloat definitions)
        {
            var report = new AuditReport { CheckedUtc = facts.CheckedUtc };
            var recipe = target.Recipe;
            var selected = new HashSet<string>(recipe.Apps, StringComparer.OrdinalIgnoreCase);
            bool browserSelected = false;
            foreach (var package in ListFile.Parse(recipe.ListText).Packages)
            {
                string key = Data.KeyFor(package.Source, package.Id);
                if (!selected.Contains(key)) continue;
                browserSelected |= string.Equals(package.Category, "Browsers", StringComparison.OrdinalIgnoreCase);
                string version;
                if (package.Source == "choco" && facts.Choco.TryGetValue(package.Id, out version))
                { Add(report, "Apps", key, package.Name, "Verified", "Chocolatey package registered · " + version + " · " + package.Id); continue; }
                if (package.Source == "winget" && facts.Winget.TryGetValue(package.Id, out version))
                { Add(report, "Apps", key, package.Name, "Verified", "winget package detected · " + version + " · " + package.Id); continue; }
                var match = facts.Registry == null ? null : facts.Registry.Resolve(package.Source, package.Id, package.Name);
                bool store = package.IsWinget && Data.IsStoreId(package.Id);
                if (match != null && match.Confirmed && (facts.Registry.Complete || match.Reason != "Unique installed display name") && (!store || match.Reason == "Exact package identity"))
                { Add(report, "Apps", key, package.Name, "Verified", match.Reason + " · " + match.Record.Version + " · " + package.Id); continue; }
                bool uncertain = match != null && (match.Record != null || match.Reason.StartsWith("Multiple", StringComparison.Ordinal));
                bool complete = facts.Registry != null && facts.Registry.Complete && (package.IsGitHub || (package.IsWinget ? facts.WingetComplete : facts.ChocoComplete));
                Add(report, "Apps", key, package.Name, uncertain || !complete || store ? "Unknown" : "Missing",
                    uncertain ? match.Reason + ". Confirm the app identity before taking action. " + package.Id : store ? "This Store product was not identified by its exact local package identity. Its presence is unknown. " + package.Id : !complete ? "Required installed-app inventory was incomplete. " + package.Id : "Not found in the completed local inventories. Review setup to install it. " + package.Id);
            }
            if (recipe.HasWindowsSelections)
            {
                var labels = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                if (definitions != null)
                {
                    foreach (var toggle in definitions.AllToggles) labels[toggle.FeatureId] = toggle.Label;
                    foreach (var choice in definitions.AllChoices)
                        for (int i = 0; i < choice.Values.Count; i++) foreach (string id in choice.Values[i]) labels[id] = choice.Label + ": " + choice.Options[i + 1];
                }
                foreach (string id in recipe.Tweaks)
                {
                    string state, label; labels.TryGetValue(id, out label);
                    if (!facts.Features.TryGetValue(id, out state)) state = "Unknown";
                    string status = state == "Applied" ? "Verified" : state == "Not applied" ? "Different" : "Unknown";
                    Add(report, "Windows", id, label ?? id, status, status == "Verified" ? "Current registry state matches this desired setting." : status == "Different" ? "Current state differs from the recipe. Review Windows tweaks to apply it." : "The complete effects of this setting could not be verified.");
                }
                foreach (string id in recipe.Remove)
                {
                    RemovalApp removal = definitions == null ? null : definitions.Apps.Find(x => x.AppId.Equals(id, StringComparison.OrdinalIgnoreCase) || x.AppIds.Exists(alias => alias.Equals(id, StringComparison.OrdinalIgnoreCase)));
                    bool complete = removal != null && (removal.RemovalMethod == "Appx" ? facts.AppxComplete : facts.WingetComplete);
                    bool present = false;
                    if (removal != null) foreach (string alias in removal.AppIds)
                        if (removal.RemovalMethod == "Appx" ? facts.Appx.Contains(alias) : facts.Winget.ContainsKey(alias)) present = true;
                    Add(report, "Windows", "remove:" + id, "Remove " + (removal == null ? id : removal.Name), present ? "Different" : complete ? "Verified" : "Unknown",
                        present ? "An exact matching app is still installed for this user." : complete ? "No matching app found in the completed current-user inventory." : "Removal definition or required app inventory is unavailable.");
                }
                if (recipe.ForceEdge) Add(report, "Windows", "force-edge", "Force Microsoft Edge removal", "Unknown", "Package inventory cannot prove all effects of forced Edge removal.");
                foreach (string id in recipe.Backups)
                {
                    BackupAvailability backup;
                    facts.Backups.TryGetValue(id, out backup);
                    string status = backup == null || backup.Status == "Unable to check" ? "Unknown" : backup.Status == "Settings found" ? "Verified" : "Attention";
                    Add(report, "Backup settings", "backup:" + id, id, status, backup == null ? "The recipe's backup profile could not be checked." : backup.Status + " · " + backup.Detail);
                }
            }
            if (target.CheckDevices)
            {
                foreach (var device in facts.Devices)
                    Add(report, "Devices", device.Id, device.Name, "Attention", "Windows device problem code " + device.Code + (device.Code == 28 ? " · driver not installed" : device.Code == 22 ? " · device disabled; this does not necessarily indicate an installer failure" : " · check Device Manager") + ". " + device.Id);
                if (!facts.DevicesComplete) Add(report, "Devices", "devices", "Device health", "Unknown", "Present-device inventory was incomplete. Open Device Manager to review hardware.");
                else if (facts.Devices.Count == 0) Add(report, "Devices", "devices", "Device health", "Verified", "No present devices report a Windows problem code. This does not prove the newest driver is installed.");
            }
            if (target.CheckDevices || target.Stages != null)
                Add(report, "Setup", "restart", "Pending restart", facts.RestartPending == false ? "Verified" : facts.RestartPending == true ? "Attention" : "Unknown", facts.RestartPending == true ? "Windows reports a pending restart. Restart when ready, then recheck." : facts.RestartPending == false ? "No standard servicing or file-rename restart signals found." : "Restart signals could not all be read.");
            if (target.Stages != null)
            {
                foreach (var stage in target.Stages)
                    if (stage.Status != "Done" && stage.Status != "Skipped") Add(report, "Setup", "stage:" + stage.Id, stage.Name, "Attention", stage.Status + " · " + stage.Detail);
                foreach (string app in recipe.ManualApps)
                    Add(report, "Manual install", "manual:" + app, app, "Unknown", "The capture recorded this app for manual installation.");
                if (target.CheckDevices)
                    Add(report, "Setup", "windows-update", "Check Windows Update", "Unknown", "The setup scan did not check for available Windows updates.");
                if (browserSelected)
                    Add(report, "Setup", "default-apps", "Choose a default browser", "Unknown", "Default apps are a personal choice.");
            }
            if (target.ExtraChecklistItems != null) report.Rows.AddRange(target.ExtraChecklistItems);
            foreach (string error in facts.Errors) Add(report, "Scan", "error:" + report.Rows.Count, "Incomplete check", "Unknown", error);
            return report;
        }
    }
}
