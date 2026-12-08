using System;
using System.Collections.Generic;
using System.IO;
namespace Freshkit
{
    internal static class AuditTests
    {
        static int checks;
        static void Check(bool ok, string message) { if (!ok) throw new Exception(message); checks++; Console.WriteLine("PASS " + message); }
        static AuditSnapshot Facts()
        {
            return new AuditSnapshot { Registry = new InstalledSnapshot(new InstalledRecord[0], new Dictionary<string, string>()), WingetComplete = true, ChocoComplete = true, AppxComplete = true, DevicesComplete = true, RestartPending = false };
        }
        static AuditTarget Target()
        {
            return new AuditTarget { Recipe = new SetupRecipe { ListText = "::BEGIN_PACKAGES\n::PACKAGE tool|Tool\n::END_PACKAGES\n::BEGIN_GITHUB\n::GITHUB owner/tool|GitHub Tool\n::END_GITHUB\n::BEGIN_WINGET\n::WINGET Example.Tool|Example Tool|\n::END_WINGET\n", Apps = new List<string> { "tool", "github:owner/tool", "winget:Example.Tool" } } };
        }
        [STAThread] static void Main()
        {
            var target = Target(); var facts = Facts();
            facts.Choco["tool"] = "1.2"; facts.Winget["Example.Tool"] = "3.0";
            var report = SetupAudit.Evaluate(target, facts, null);
            Check(report.Rows.Find(x => x.Key == "tool").Status == "Verified" && report.Rows.Find(x => x.Key == "tool").Detail.Contains("1.2"), "Exact package presence retains installed version evidence");
            Check(report.Rows.Find(x => x.Key == "github:owner/tool").Status == "Missing", "Complete registry inventory can report an absent GitHub repository");
            facts.Registry = new InstalledSnapshot(new[] { new InstalledRecord { RegistryPath = "LocalMachine|Registry64|fixture", Name = "GitHub Tool", Version = "1.0", PackageId = "other" } }, new Dictionary<string, string>());
            Check(SetupAudit.Evaluate(target, facts, null).Rows.Find(x => x.Key == "github:owner/tool").Status == "Unknown", "A same-name GitHub app without repository identity is not verified or missing");
            facts.Registry = new InstalledSnapshot(new[] { new InstalledRecord { RegistryPath = "LocalMachine|Registry64|partial", Name = "Example Tool", Version = "2.0", PackageId = "unrelated" } }, new Dictionary<string, string>(), false);
            facts.Winget.Clear(); facts.WingetComplete = false;
            Check(SetupAudit.Evaluate(target, facts, null).Rows.Find(x => x.Key == "winget:Example.Tool").Status == "Unknown", "Partial registry inventory cannot establish uniqueness of a display-name match");
            facts.Registry = new InstalledSnapshot(new InstalledRecord[0], new Dictionary<string, string>(), false); facts.WingetComplete = false; facts.ChocoComplete = false; facts.Choco.Clear(); facts.Winget.Clear();
            Check(SetupAudit.Evaluate(target, facts, null).Rows.TrueForAll(x => x.Status == "Unknown"), "Incomplete app inventories cannot claim apps are absent");
            facts = Facts(); target = Target(); target.Recipe.Apps.Clear(); target.CheckDevices = true;
            facts.Devices.Add(new AuditDevice { Name = "Network controller", Id = "PCI fixture", Code = 28 }); facts.RestartPending = true;
            report = SetupAudit.Evaluate(target, facts, null);
            Check(report.Rows.Exists(x => x.Category == "Devices" && x.Status == "Attention" && x.Detail.Contains("28")), "Present device problem codes remain actionable");
            Check(report.Rows.Exists(x => x.Key == "restart" && x.Status == "Attention"), "Pending restart is not hidden behind installer success");
            facts.Devices.Clear(); facts.DevicesComplete = false;
            Check(SetupAudit.Evaluate(target, facts, null).Rows.Exists(x => x.Key == "devices" && x.Status == "Unknown"), "Failed device inventory is not reported as healthy");
            var definitions = Debloat.Load(); var toggle = new List<TweakToggle>(definitions.AllToggles)[0];
            target.CheckDevices = false; target.Recipe.Tweaks.Add(toggle.FeatureId); facts.Features[toggle.FeatureId] = "Not applied";
            Check(SetupAudit.Evaluate(target, facts, definitions).Rows.Find(x => x.Key == toggle.FeatureId).Status == "Different", "Recipe desired setting is compared with actual detection, not UI selection");
            facts.Features[toggle.FeatureId] = "Unknown";
            Check(SetupAudit.Evaluate(target, facts, definitions).Rows.Find(x => x.Key == toggle.FeatureId).Status == "Unknown", "Unverifiable tweak effects remain unknown");
            var removal = definitions.Apps.Find(x => x.RemovalMethod == "Appx"); target.Recipe.Remove.Add(removal.AppId); facts.Appx.Add(removal.AppIds[removal.AppIds.Count - 1]);
            Check(SetupAudit.Evaluate(target, facts, definitions).Rows.Find(x => x.Key == "remove:" + removal.AppId).Status == "Different", "Removal comparison detects exact reviewed Appx aliases");
            facts.Appx.Clear(); facts.AppxComplete = false;
            Check(SetupAudit.Evaluate(target, facts, definitions).Rows.Find(x => x.Key == "remove:" + removal.AppId).Status == "Unknown", "Incomplete removal inventory is not a successful removal");
            var aliasedRemoval = definitions.Apps.Find(x => x.RemovalMethod == "Appx" && x.AppIds.Count > 1);
            if (aliasedRemoval != null)
            {
                string alias = aliasedRemoval.AppIds[aliasedRemoval.AppIds.Count - 1].ToUpperInvariant();
                target.Recipe.Remove.Clear(); target.Recipe.Remove.Add(alias); facts.Appx.Add(alias);
                Check(SetupAudit.Evaluate(target, facts, definitions).Rows.Find(x => x.Key == "remove:" + alias).Status == "Different", "Recipe removal aliases retain case-insensitive exact package matching");
            }
            target.Recipe.HasWindowsSelections = false;
            Check(SetupAudit.Evaluate(target, facts, definitions).Rows.Count == 0, "Winget exports do not introduce Windows or backup comparison targets");
            var job = new JobSpec { Action = "Install", Apps = "tool", ListText = Target().Recipe.ListText, SkipDrivers = true, DebloatArgs = new List<string> { "-" + toggle.FeatureId, "-RemoveApps", "-Apps", removal.AppId, "-CreateRestorePoint" } };
            var frozen = AuditTarget.FromJob(job);
            job.Apps = "github:owner/tool";
            Check(frozen.Recipe.Apps.Count == 1 && frozen.Recipe.Apps[0] == "tool" && frozen.Recipe.Tweaks.Contains(toggle.FeatureId) && frozen.Recipe.Remove.Contains(removal.AppId), "Job verification captures the executed selection and parses actual tweak/removal switches");
            Check(!frozen.CheckDevices && !frozen.Recipe.Tweaks.Contains("CreateRestorePoint"), "Non-state setup switches are not mistaken for desired Windows settings");
            var original = new JobSpec { Action = "Install", Title = "Setup", Apps = "tool,winget:Example.Tool", ListText = Target().Recipe.ListText };
            var record = SetupProgress.Begin(original, null);
            original.Apps = "tool";
            var retry = new JobSpec { Action = "Install", Title = "Retrying setup", Apps = "tool", ListText = original.ListText };
            var retried = SetupProgress.Begin(retry, record);
            Check(retried.VerificationJob.Apps == "tool,winget:Example.Tool", "Retry verification retains an immutable original app target");
            var recovered = Engine.Json.Deserialize<SetupRecord>(Engine.Json.Serialize(retried));
            Check(recovered.VerificationJob.Apps == "tool,winget:Example.Tool", "Original verification target survives restart snapshot serialization");
            Check(SetupProgress.VerifyAfterExit(new JobSpec { Action = "Install", TrackAsInstall = true }, 1, false, false), "Terminal setup failure before engine report still requests post-setup verification");
            Check(!SetupProgress.VerifyAfterExit(new JobSpec { Action = "Install", TrackAsInstall = true }, 3010, false, false) && !SetupProgress.VerifyAfterExit(new JobSpec { Action = "Install", TrackAsInstall = true }, Proc.UacDeclined, false, false), "Awaiting restart and declined elevation must not trigger completion verification");
            Check(!SetupProgress.VerifyAfterExit(new JobSpec { Action = "Install", TrackAsInstall = true }, 0, false, true) && !SetupProgress.VerifyAfterExit(new JobSpec { Action = "Install", TrackAsInstall = true }, 0, true, false), "Report-owned completion and active engine runs avoid duplicate or premature verification");
            var truncated = AuditScan.ParseWinget(0, "Name        Id                Version\n-------------------------------------\nExample     Example.Tool…     1.0\n");
            Check(!truncated.Complete && truncated.Versions.Count == 0, "Truncated winget identities cannot establish absence or package presence");
            Check(!AuditScan.ParseWinget(-1, "").Complete && !AuditScan.ParseWinget(0, "localized or unexpected output").Complete, "Timeout and unrecognized inventory output remain incomplete");
            string table = string.Format("{0,-24}{1,-24}{2,-12}{3}\n", "Name", "Id", "Version", "Source") + new string('-', 75) + "\n" +
                string.Format("{0,-24}{1,-24}{2,-12}{3}\n", "New app", "Example.New", "1.0", "winget") +
                string.Format("{0,-24}{1,-24}{2,-12}{3}\n", "Custom app", "Example.Custom", "1.0", "private");
            var discovered = AuditScan.ParseWinget(0, table);
            Check(discovered.CatalogNames.Count == 1 && discovered.CatalogNames["Example.New"] == "New app", "Capture only proposes installable winget entries from the built-in sources");
            var catalogue = Target().Recipe;
            facts = Facts();
            facts.Registry = new InstalledSnapshot(new[] {
                new InstalledRecord { RegistryPath = "LocalMachine|Registry64|unlinked", Name = "GitHub Tool", PackageId = "unrelated" },
                new InstalledRecord { RegistryPath = "LocalMachine|Registry64|component", Name = "Hidden Component", SystemComponent = true },
                new InstalledRecord { RegistryPath = "LocalMachine|Registry64|winget", Name = "New app", PackageId = "Example.New" }
            }, new Dictionary<string, string>());
            facts.WingetCatalog["Example.New"] = discovered.CatalogNames["Example.New"];
            facts.Features[toggle.FeatureId] = "Applied";
            var captured = new SetupRecipe { ListText = catalogue.ListText };
            foreach (var option in PcCapture.Propose(catalogue, facts, definitions)) option.Apply(captured);
            captured = SetupRecipe.Parse(captured.Serialize(), catalogue.ListText);
            Check(captured.Apps.Count == 1 && captured.Apps[0] == "winget:Example.New" && captured.Tweaks.Contains(toggle.FeatureId), "Capture records confirmed apps, including out-of-catalog winget packages, and verified settings");
            Check(captured.ManualApps.Count == 1 && captured.ManualApps[0] == "GitHub Tool", "An unlinked GitHub namesake stays manual, and hidden components and matched apps stay out of the manual checklist");
            var capturedTarget = new AuditTarget { Recipe = captured, Stages = new List<SetupStage>() };
            var finish = SetupAudit.Evaluate(capturedTarget, facts, definitions);
            string finishReport = SetupReport.Html(null, null, finish, DateTime.UtcNow, "fixture", s => s);
            Check(finishReport.Contains("Finish setup checklist") && finishReport.Contains("publisher&#39;s site") && finishReport.Contains("GitHub Tool"), "Manual install steps are exported in the finish setup checklist");
            var duplicates = new SetupRecipe { ListText = "::BEGIN_PACKAGES\n::DISABLED innosetup|Inno Setup|\n::DISABLED git.install|Git for Windows|\n::END_PACKAGES\n::BEGIN_WINGET\n::WINGET Adobe.Acrobat.Reader.64-bit|Adobe Acrobat Reader|\n::WINGET 9PKTQ5699M62|iCloud|\n::END_WINGET\n" };
            var duplicateFacts = Facts();
            duplicateFacts.Choco["innosetup"] = "6.7.1";
            duplicateFacts.Choco["git.install"] = "2.50";
            duplicateFacts.WingetCatalog["JRSoftware.InnoSetup"] = "Inno Setup version 6.7.1";
            duplicateFacts.WingetCatalog["Git.Git"] = "Git";
            duplicateFacts.WingetCatalog["Adobe.Acrobat.Reader.64-bit"] = "Adobe Acrobat Reader";
            duplicateFacts.WingetCatalog["Adobe.Acrobat.Reader.32-bit"] = "Adobe Acrobat Reader DC";
            duplicateFacts.WingetCatalog["9PKTQ5699M62"] = "iCloud";
            duplicateFacts.Registry = new InstalledSnapshot(new[] {
                new InstalledRecord { RegistryPath = "LocalMachine|Registry64|inno", Name = "Inno Setup version 6.7.1", Publisher = "jrsoftware.org" },
                new InstalledRecord { RegistryPath = "LocalMachine|Registry64|outlook", Name = "iCloud Outlook", Publisher = "Apple Inc." },
                new InstalledRecord { RegistryPath = "LocalMachine|Registry32|reader", Name = "Adobe Acrobat Reader DC - English", Publisher = "Adobe Inc." },
                new InstalledRecord { RegistryPath = "LocalMachine|Registry64|unified", Name = "Adobe Acrobat (64-bit)", Publisher = "Adobe Inc." },
                new InstalledRecord { RegistryPath = "LocalMachine|Registry64|pro", Name = "Adobe Acrobat Pro", Publisher = "Adobe Inc." }
            }, new Dictionary<string, string>());
            var grouped = PcCapture.Propose(duplicates, duplicateFacts, null);
            Check(grouped.Find(row => row.Name == "iCloud").Grouped.Contains("iCloud Outlook") &&
                grouped.Find(row => row.Name == "Inno Setup").Grouped.Exists(entry => entry.Contains("winget:JRSoftware.InnoSetup")),
                "Capture exposes component names and alternate package IDs under the selected parent");
            foreach (var option in grouped) option.Apply(duplicates);
            Check(duplicates.Apps.Count == 4 && duplicates.Apps.Contains("innosetup") && duplicates.Apps.Contains("git.install") &&
                duplicates.Apps.Contains("winget:Adobe.Acrobat.Reader.64-bit") && duplicates.Apps.Contains("winget:9PKTQ5699M62"),
                "Capture keeps one catalog choice per confirmed package family even when package sources report different names");
            Check(grouped.Exists(row => row.Name == "Adobe Acrobat Reader" && row.Grouped.Contains("Adobe Acrobat (64-bit)")), "Adobe's unified Acrobat entry belongs to Reader");
            Check(duplicates.ManualApps.Count == 1 && duplicates.ManualApps[0] == "Adobe Acrobat Pro",
                "Confirmed product families cover their own registrations and leave separate editions available");
            duplicateFacts.WingetCatalog.Remove("9PKTQ5699M62");
            Check(PcCapture.Propose(duplicates, duplicateFacts, null).Exists(row => row.Name == "iCloud Outlook"),
                "Without a confirmed parent app, a component remains visible for manual review");
            // Language and version variants of catalog apps select the catalog row switched to the variant.
            var variants = new SetupRecipe { ListText = "::BEGIN_PACKAGES\n::END_PACKAGES\n::BEGIN_WINGET\n::DISABLED Mozilla.Firefox|Mozilla Firefox|\n::END_WINGET\n" };
            var variantFacts = Facts();
            variantFacts.WingetCatalog["Mozilla.Firefox.en-GB"] = "Mozilla Firefox (x64 en-GB)";
            variantFacts.Winget["Mozilla.Firefox.en-GB"] = "161.0.1";
            var variantRows = PcCapture.Propose(variants, variantFacts, null).FindAll(row => row.IsApp);
            Check(variantRows.Count == 1 && variantRows[0].Name == "Mozilla Firefox" && variantRows[0].PackageKey == "winget:Mozilla.Firefox.en-GB", "An installed Firefox language package is the catalog Firefox, not a second app");
            foreach (var row in variantRows) row.Apply(variants);
            var variantPackages = ListFile.Parse(variants.ListText).Packages;
            Check(variantPackages.Count == 1 && variantPackages[0].Id == "Mozilla.Firefox.en-GB" && variants.Apps.Count == 1 && variants.Apps[0] == "winget:Mozilla.Firefox.en-GB", "Using it switches the catalog row's language instead of adding a duplicate");
            var editions = new SetupRecipe { ListText = "::BEGIN_PACKAGES\n::END_PACKAGES\n::BEGIN_WINGET\n::DISABLED VB-Audio.Voicemeeter|Voicemeeter|\n::DISABLED Microsoft.VisualStudio.BuildTools|Visual Studio Build Tools 2026|--quiet\n::END_WINGET\n" };
            var editionFacts = Facts();
            editionFacts.WingetCatalog["VB-Audio.Voicemeeter.Potato"] = "Voicemeeter, The Virtual Mixing Console";
            editionFacts.WingetCatalog["Microsoft.VisualStudio.2022.BuildTools"] = "Visual Studio Build Tools 2022";
            var editionRows = PcCapture.Propose(editions, editionFacts, null).FindAll(row => row.IsApp);
            Check(editionRows.Count == 2 && editionRows.Exists(r => r.Name == "Voicemeeter") && editionRows.Exists(r => r.Name == "Visual Studio Build Tools 2022"), "Installed editions and versions are the catalog's row, named as the options dialog names them");
            foreach (var row in editionRows) row.Apply(editions);
            var editionPackages = ListFile.Parse(editions.ListText).Packages;
            Check(editionPackages.Count == 2 && editionPackages.Exists(p => p.Id == "VB-Audio.Voicemeeter.Potato" && p.Name == "Voicemeeter") &&
                editionPackages.Exists(p => p.Id == "Microsoft.VisualStudio.2022.BuildTools" && p.Name == "Visual Studio Build Tools 2022" && p.Parameters == "--quiet") && editions.Apps.Count == 2,
                "Switching keeps one row per app and its installer options");
            string folder = Path.Combine(Path.GetTempPath(), "Freshkit-audit-test-" + Guid.NewGuid().ToString("N"));
            string previous = Engine.SessionList;
            try
            {
                Directory.CreateDirectory(Path.Combine(folder, "Recipe")); File.WriteAllText(Path.Combine(folder, "Recipe", "settings.json"), "fixture");
                var own = new SetupRecipe { ListText = Target().Recipe.ListText + "::BEGIN_CONFIG\n::CONFIG git|Recipe Git|APPDATA|Recipe/settings.json\n::END_CONFIG\n", Backups = new List<string> { "git" } };
                Engine.SessionList = Target().Recipe.ListText + "::BEGIN_CONFIG\n::CONFIG git|Session Git|APPDATA|Missing/settings.json\n::END_CONFIG\n";
                var availability = AuditScan.CheckBackups(own, new Dictionary<string, string> { { "APPDATA", folder } }, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
                Check(availability["git"].Status == "Settings found" && Engine.SessionList.Contains("Session Git"), "Backup comparison uses the recipe's rules without changing the active session catalog");
                var unavailable = AuditScan.CheckBackups(own, new Dictionary<string, string> { { "APPDATA", Path.Combine(folder, "Missing") } }, new HashSet<string>());
                Check(unavailable["git"].Status == "Nothing to back up", "Recipe profiles with absent locations report no available settings");
            }
            finally { Engine.SessionList = previous; if (Directory.Exists(folder)) Directory.Delete(folder, true); }
            Console.WriteLine("PASS " + checks + " audit checks");
        }
    }
}
