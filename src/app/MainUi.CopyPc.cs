// Freshkit - Copy this PC: one window that finds every installed app (registry, winget, Microsoft Store, Chocolatey),
// their settings folders, startup state and Windows settings, then saves a PC copy to a folder the user chooses.
// Finding is read-only. Apps are only asked to close after the user confirms; nothing is written beside the EXE.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;

namespace Freshkit
{
    internal sealed class CopyPlan
    {
        public SetupRecipe Recipe;
        public readonly List<StartupRule> StartupOff = new List<StartupRule>();
        public readonly List<BackupProfile> CloseApps = new List<BackupProfile>();
        public string DriverMode; // null, "Network" or "All"
        public int AppCount, SettingsCount;
    }

    internal sealed partial class MainUi
    {
        void InitCopyPc()
        {
            Act("BtnCopyPc", delegate { CopyThisPc(); });
            Act("BtnRestoreCopy", delegate { RestoreFromReinstallFolder(); });
        }

        static string Size(long bytes)
        {
            return bytes < 1048576 ? Math.Max(1, bytes / 1024) + " KB" : (bytes / 1048576.0).ToString("0.#") + " MB";
        }

        /// The version to show: digits only (winget prints "> 8.12" for "newer than"), none for bundles or unknown versions.
        internal static string CopyVersion(CaptureChoice choice)
        {
            if (choice.Bundle) return null;
            var match = System.Text.RegularExpressions.Regex.Match(choice.Version ?? "", @"\d+(\.[0-9A-Za-z-]+)*");
            return match.Success ? match.Value : null;
        }

        /// Where an app will come from on the new PC, in words (the package ID is the row's tooltip).
        internal static string SourceText(CaptureChoice choice)
        {
            if (choice.Bundle) return choice.Detail;
            string key = choice.PackageKey ?? "";
            if (key.Length == 0) return "no package · goes on the setup checklist";
            if (key.StartsWith("github:", StringComparison.OrdinalIgnoreCase)) return "GitHub";
            if (key.StartsWith("winget:", StringComparison.OrdinalIgnoreCase))
                return System.Text.RegularExpressions.Regex.IsMatch(key, @"^winget:[0-9A-Z]{12}$") ? "Microsoft Store" : "winget";
            return "Chocolatey";
        }

        /// Executable paths of this user's running processes, by process name (paths that can't be read are skipped).
        static List<KeyValuePair<string, string>> RunningPaths()
        {
            var list = new List<KeyValuePair<string, string>>();
            int session = Process.GetCurrentProcess().SessionId;
            foreach (var p in Process.GetProcesses())
                using (p)
                {
                    try { if (p.SessionId == session) list.Add(new KeyValuePair<string, string>(p.ProcessName, p.MainModule.FileName)); }
                    catch (Exception) { }
                }
            return list;
        }

        void CopyThisPc()
        {
            if (RunningSetup()) return;
            var recipe = CaptureRecipe();
            recipe.Apps.Clear(); recipe.Tweaks.Clear(); recipe.Remove.Clear(); recipe.ManualApps.Clear(); recipe.ForceEdge = false; recipe.Backups.Clear();
            DockPanel panel;
            var dialog = ReinstallReviewWindow("Copy this PC", out panel);
            dialog.Width = 820; dialog.Height = 700;
            var top = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
            DockPanel.SetDock(top, Dock.Top); panel.Children.Add(top);
            var status = new TextBlock { Text = "Finding installed apps, their settings and Windows settings. Nothing is changed while Freshkit looks…", TextWrapping = TextWrapping.Wrap };
            top.Children.Add(status);
            var options = new WrapPanel { Margin = new Thickness(0, 12, 0, 0), Visibility = Visibility.Collapsed };
            top.Children.Add(options);
            Func<string, bool, string, CheckBox> option = delegate (string text, bool on, string tip)
            { var c = new CheckBox { Content = text, IsChecked = on, Style = StyleOf("Switch"), Margin = new Thickness(0, 0, 22, 8), ToolTip = tip }; options.Children.Add(c); return c; };
            var settings = option("Back up app settings", true, "Ticked apps that are open are asked to close first, so their settings are complete.");
            var netDrivers = option("Save network drivers", true, "So the new Windows can get online before anything is downloaded. Setup also finds current drivers for this hardware.");
            var allDrivers = option("Save all drivers", false, "Every third-party driver on this PC (can be several GB).");
            var pin = option("Pin exact versions", false, "Install the same app versions instead of the latest ones.");
            var footer = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
            DockPanel.SetDock(footer, Dock.Bottom); panel.Children.Add(footer);
            var copy = new Button { Content = "Copy to folder…", Style = StyleOf("Primary"), IsEnabled = false, Margin = new Thickness(0, 0, 8, 0) };
            var useHere = new Button { Content = "Use as my selection", Style = StyleOf("Secondary"), IsEnabled = false, Margin = new Thickness(0, 0, 8, 0),
                ToolTip = "Replace this session's selections with what was found, without saving a copy." };
            var cancel = new Button { Content = "Close", Style = StyleOf("Secondary"), IsCancel = true };
            footer.Children.Add(copy); footer.Children.Add(useHere); footer.Children.Add(cancel);
            var rows = new StackPanel();
            panel.Children.Add(new ScrollViewer { Content = rows, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            var picks = new List<KeyValuePair<CheckBox, CopyItem>>();
            var windowsPicks = new List<KeyValuePair<CheckBox, CaptureChoice>>();
            bool closed = false;
            CopyPlan plan = null;
            string destination = null;
            dialog.Closed += delegate { closed = true; };

            Func<bool, CopyPlan> build = delegate (bool forCopy)
            {
                var chosen = SetupRecipe.Parse(recipe.Serialize(), recipe.ListText);
                var result = new CopyPlan { Recipe = chosen };
                var items = new List<CopyItem>();
                var pins = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var pick in windowsPicks) if (pick.Key.IsChecked == true) pick.Value.Apply(chosen);
                foreach (var pick in picks)
                {
                    if (pick.Key.IsChecked != true) continue;
                    var item = pick.Value;
                    item.Choice.Apply(chosen); result.AppCount++;
                    if (!string.IsNullOrEmpty(item.Choice.PackageKey) && !string.IsNullOrEmpty(item.Choice.Version)) pins[item.Choice.PackageKey] = item.Choice.Version;
                    if (item.StartsWithWindows == false)
                        result.StartupOff.Add(new StartupRule { App = PcCopy.DisplayName(item.Name), Folder = StartupApps.FolderName(item.Choice.Record == null ? null : item.Choice.Record.InstallLocation) });
                    if (!forCopy || settings.IsChecked != true || !item.HasSettings) continue;
                    items.Add(item);
                    if (!chosen.Backups.Contains(item.ProfileId)) chosen.Backups.Add(item.ProfileId);
                    result.SettingsCount++;
                    if (item.Processes.Count > 0)
                        result.CloseApps.Add(new BackupProfile { Id = item.ProfileId, Name = PcCopy.DisplayName(item.Name), Processes = new List<string>(item.Processes) });
                }
                chosen.ListText = PcCopy.AddSettingsRules(chosen.ListText, items);
                if (pin.IsChecked == true) chosen.ListText = PcCopy.WritePins(chosen.ListText, pins);
                result.DriverMode = allDrivers.IsChecked == true ? "All" : netDrivers.IsChecked == true ? "Network" : null;
                ValidateRecipe(chosen);
                return result;
            };
            copy.Click += delegate
            {
                if (RunningSetup()) return;
                try
                {
                    var next = build(true);
                    destination = ChooseReinstallFolder(ReinstallFolderPrompt, dialog);
                    if (destination == null) return;
                    plan = next;
                    dialog.Close();
                }
                catch (Exception ex) { status.Text = "Couldn't use what was found. " + ex.Message; }
            };
            useHere.Click += delegate
            {
                if (RunningSetup()) return;
                try { var next = build(false); ApplyRecipe(next.Recipe); dialog.Close(); Navigate("NavApps"); }
                catch (Exception ex) { status.Text = "Couldn't use what was found. " + ex.Message; }
            };

            dialog.Loaded += delegate
            {
                new Thread(delegate ()
                {
                    try
                    {
                        var definitions = Debloat.Load();
                        var facts = AuditScan.Scan(new AuditTarget { Recipe = recipe, Capture = true }, definitions);
                        var proposed = PcCapture.Propose(recipe, facts, definitions);
                        var roots = BackupCatalog.Roots();
                        var builtIns = BackupCatalog.LoadBuiltIn();
                        var patterns = PcCopy.BuiltInPatterns();
                        var runningNames = BackupCatalog.RunningProcesses();
                        var runningPaths = RunningPaths();
                        var startupErrors = new List<string>();
                        var startup = StartupApps.Read(startupErrors);
                        var items = new List<CopyItem>();
                        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                        var setAside = new List<SetAside>();
                        var catalogKeys = ListFile.Parse(recipe.ListText).Packages.ConvertAll(p => Data.KeyFor(p.Source, p.Id));
                        foreach (var choice in CopyList.Tidy(proposed, catalogKeys, setAside))
                        {
                            var item = new CopyItem { Choice = choice };
                            string folder = choice.Record == null ? null : choice.Record.InstallLocation;
                            if (choice.Bundle) { items.Add(item); continue; }
                            try
                            {
                                item.BuiltIn = PcCopy.BuiltInFor(choice.Name, builtIns, patterns);
                                if (item.BuiltIn != null && !used.Add(item.BuiltIn.Id)) item.BuiltIn = null;
                                if (item.BuiltIn != null)
                                {
                                    var found = BackupCatalog.Discover(item.BuiltIn, roots, new HashSet<string>());
                                    item.Bytes = found.Bytes; item.Files = found.Files;
                                    item.SettingsNote = "Settings: " + found.Detail;
                                    foreach (string name in item.BuiltIn.Processes) if (runningNames.Contains(name) && !item.Processes.Contains(name)) item.Processes.Add(name);
                                }
                                else
                                {
                                    PcCopy.FindSettings(item, roots);
                                    if (item.Found.Count > 0 && !used.Add(item.ProfileId)) item.Found.Clear();
                                    if (item.Found.Count > 0 && SteamLibraries.ValidPath(folder))
                                        foreach (var running in runningPaths)
                                            if (running.Value.StartsWith(folder.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase) && !item.Processes.Contains(running.Key)) item.Processes.Add(running.Key);
                                }
                                item.StartsWithWindows = startupErrors.Count == 0 ? StartupApps.StartsWithWindows(startup, choice.Name, folder) : (bool?)null;
                            }
                            catch (Exception ex) { item.Found.Clear(); item.Processes.Clear(); item.SettingsNote = "Settings couldn't be checked: " + ex.Message; item.StartsWithWindows = null; }
                            items.Add(item);
                        }
                        if (Window.Dispatcher.HasShutdownStarted) return;
                        Ui(delegate
                        {
                            if (closed) return;
                            int withSettings = items.FindAll(i => i.HasSettings).Count;
                            status.Text = items.Count + " apps found, " + withSettings + " with settings to back up. Untick anything you don't want on the new PC, then choose Copy to folder." +
                                "\nApps without a package go on a checklist with a link to find the installer. Apps that don't start with Windows now won't on the new PC either. The backup ZIP isn't encrypted.";
                            if (facts.Registry == null || !facts.Registry.Complete) status.Text += "\nThe Windows app inventory was incomplete.";
                            foreach (string error in facts.Errors) status.Text += "\n" + error;
                            foreach (string error in startupErrors) status.Text += "\n" + error;
                            options.Visibility = Visibility.Visible;
                            rows.Children.Add(new TextBlock { Text = "APPS", FontSize = 11.5, FontWeight = FontWeights.SemiBold, Foreground = Frozen("#9AA8BD"), Margin = new Thickness(0, 4, 0, 10) });
                            foreach (var item in items)
                            {
                                // Every row is the same two lines: what it is, then what was found. Related entries live in the tooltip.
                                string tip = item.Choice.PackageKey ?? "";
                                if (item.Choice.Grouped.Count > 0) tip = (tip.Length > 0 ? tip + "\n\n" : "") + "Also covers:\n" + string.Join("\n", item.Choice.Grouped.ToArray());
                                var text = new TextBlock { TextWrapping = TextWrapping.Wrap, MaxWidth = 700, ToolTip = tip.Length > 0 ? tip : null };
                                string version = CopyVersion(item.Choice);
                                text.Inlines.Add(new System.Windows.Documents.Run(item.Name) { FontWeight = FontWeights.SemiBold });
                                text.Inlines.Add(new System.Windows.Documents.Run("  ·  " + SourceText(item.Choice) + (string.IsNullOrEmpty(version) ? "" : "  ·  v" + version)) { Foreground = Frozen("#9AA8BD") });
                                var facts2 = new List<string>();
                                if (item.BuiltIn != null) facts2.Add(item.SettingsNote);
                                else if (item.Found.Count > 0) facts2.Add("Settings: " + string.Join(", ", item.Found.ConvertAll(r => "%" + r.Root + "%\\" + r.Path).ToArray()) + " (" + Size(item.Bytes) + ")");
                                else if (item.SettingsNote.Length > 0) facts2.Add(item.SettingsNote);
                                if (item.StartsWithWindows == true) facts2.Add("starts with Windows");
                                if (item.Processes.Count > 0) facts2.Add("open now, closed before the backup");
                                if (item.Choice.Grouped.Count > 0) facts2.Add("covers " + item.Choice.Grouped.Count + " related " + (item.Choice.Grouped.Count == 1 ? "entry" : "entries"));
                                if (facts2.Count == 0) facts2.Add(item.Choice.Bundle ? "installs the versions your apps use" : "no settings found");
                                text.Inlines.Add(new System.Windows.Documents.Run("\n" + string.Join("  ·  ", facts2.ToArray())) { FontSize = 11.5, Foreground = Frozen("#7E8BA0") });
                                var check = new CheckBox { Content = text, IsChecked = true, Style = StyleOf("Switch"), Margin = new Thickness(0, 0, 0, 12) };
                                rows.Children.Add(check); picks.Add(new KeyValuePair<CheckBox, CopyItem>(check, item));
                            }
                            if (setAside.Count > 0)
                            {
                                var list = new StackPanel { Margin = new Thickness(0, 6, 0, 4) };
                                foreach (var group in setAside.GroupBy(s => s.Reason))
                                {
                                    list.Children.Add(new TextBlock { Text = group.Key, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 4, 0, 2), TextWrapping = TextWrapping.Wrap, MaxWidth = 700 });
                                    list.Children.Add(new TextBlock { Text = string.Join(", ", group.Select(s => s.Name).Distinct(StringComparer.OrdinalIgnoreCase).ToArray()), Foreground = Frozen("#9AA8BD"), TextWrapping = TextWrapping.Wrap, MaxWidth = 700 });
                                }
                                rows.Children.Add(new Expander { Header = "Not copied (" + setAside.Count + "): Windows parts, app dependencies and drivers", Foreground = Frozen("#BAC7DC"), Margin = new Thickness(0, 4, 0, 10), Content = list });
                            }
                            var settingsRows = proposed.FindAll(c => !c.IsApp);
                            if (settingsRows.Count > 0)
                                rows.Children.Add(new TextBlock { Text = "WINDOWS SETTINGS", FontSize = 11.5, FontWeight = FontWeights.SemiBold, Foreground = Frozen("#9AA8BD"), Margin = new Thickness(0, 14, 0, 10) });
                            foreach (var choice in settingsRows)
                            {
                                var check = new CheckBox { Content = new TextBlock { Text = choice.Name + "  ·  " + choice.Detail, TextWrapping = TextWrapping.Wrap }, IsChecked = true, Style = StyleOf("Switch"), Margin = new Thickness(0, 0, 0, 8) };
                                rows.Children.Add(check); windowsPicks.Add(new KeyValuePair<CheckBox, CaptureChoice>(check, choice));
                            }
                            copy.IsEnabled = proposed.Count > 0;
                            useHere.IsEnabled = copy.IsEnabled;
                        });
                    }
                    catch (Exception ex)
                    {
                        if (!Window.Dispatcher.HasShutdownStarted) Ui(delegate { if (!closed) status.Text = "Couldn't look at this PC. " + ex.Message; });
                    }
                }) { IsBackground = true }.Start();
            };
            Host.ShowModal(dialog);
            if (plan != null) ConfirmReinstallFolder(destination, plan);
        }
    }
}
