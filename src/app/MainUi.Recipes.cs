using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Controls;

namespace Freshkit
{
    internal sealed partial class MainUi
    {
        List<string> manualApps = new List<string>();
        SetupRecipe CaptureRecipe()
        {
            bool custom;
            var recipe = new SetupRecipe { ListText = Engine.CurrentListText(out custom),
                RestorePoint = Get<CheckBox>("RestorePointSwitch").IsChecked == true, ForceEdge = Get<CheckBox>("ForceEdgeSwitch").IsChecked == true };
            if (manualApps != null) recipe.ManualApps.AddRange(manualApps);
            foreach (var app in apps) if (app.IsSelected) recipe.Apps.Add(app.Key);
            if (debloat != null) { recipe.Tweaks = debloat.SelectedFeatures(); recipe.Remove = debloat.SelectedApps(); }
            foreach (var profile in settingsProfiles) if (profile.IsSelected) recipe.Backups.Add(profile.Id);
            return recipe;
        }

        void ValidateRecipe(SetupRecipe recipe)
        {
            // Revalidate even if a caller constructed the object directly.
            SetupRecipe.Parse(recipe.Serialize(), recipe.ListText);
            if (!recipe.HasWindowsSelections) return;
            if (debloat == null && (recipe.Tweaks.Count > 0 || recipe.Remove.Count > 0)) throw new InvalidDataException("Windows tweak definitions are unavailable on this PC.");
            var features = new HashSet<string>(StringComparer.OrdinalIgnoreCase); var removals = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (debloat != null)
            {
                foreach (var t in debloat.AllToggles) features.Add(t.FeatureId);
                var selected = new HashSet<string>(recipe.Tweaks, StringComparer.OrdinalIgnoreCase);
                foreach (var c in debloat.AllChoices)
                {
                    int matchingOptions = 0;
                    foreach (var values in c.Values)
                    {
                        int matches = 0; foreach (string f in values) { features.Add(f); if (selected.Contains(f)) matches++; }
                        if (matches > 0) { if (matches != values.Length) throw new InvalidDataException("Incomplete Windows option: " + c.Label); matchingOptions++; }
                    }
                    if (matchingOptions > 1) throw new InvalidDataException("Conflicting Windows options: " + c.Label);
                }
                foreach (var a in debloat.Apps) { removals.Add(a.AppId); foreach (string id in a.AppIds) removals.Add(id); }
            }
            foreach (string id in recipe.Tweaks) if (!features.Contains(id)) throw new InvalidDataException("Windows tweak unavailable on this PC: " + id);
            foreach (string id in recipe.Remove) if (!removals.Contains(id)) throw new InvalidDataException("Windows app removal unavailable on this PC: " + id);
        }

        void ApplyRecipe(SetupRecipe recipe)
        {
            if (running) throw new InvalidOperationException("Wait for the current job to finish before importing a recipe.");
            // Older recipes carry an older catalog: keep apps added to Freshkit since then available (unticked).
            int addedApps;
            recipe.ListText = CatalogMerge.AddMissing(recipe.ListText, Engine.ReadResourceText(Engine.ListFileName), out addedApps);
            ValidateRecipe(recipe);
            pendingSteamLibraries = null; pendingStartupRules = null; pendingCopySettings = pendingCopyDrivers = pendingCopyStartup = false; // a PC copy sets these again after applying its recipe
            var backupSelections = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in settingsProfiles) if (p.IsSelected) backupSelections.Add(p.Id);
            Engine.SessionList = recipe.ListText;
            LoadList(false);
            var selected = new HashSet<string>(recipe.Apps, StringComparer.OrdinalIgnoreCase);
            Batch(delegate { foreach (var a in apps) a.IsSelected = selected.Contains(a.Key); });
            if (recipe.HasWindowsSelections)
            {
                manualApps = new List<string>(recipe.ManualApps);
                if (debloat != null) { debloat.ApplyFeatures(recipe.Tweaks); debloat.ApplyApps(recipe.Remove); RefreshTweakCounts(); }
                Get<CheckBox>("RestorePointSwitch").IsChecked = recipe.RestorePoint;
                Get<CheckBox>("ForceEdgeSwitch").IsChecked = recipe.ForceEdge;
                backupSelections = new HashSet<string>(recipe.Backups, StringComparer.OrdinalIgnoreCase);
            }
            foreach (var p in settingsProfiles) p.IsSelected = backupSelections.Contains(p.Id);
            UpdateCount();
            Log("Applied setup recipe to this session." + (addedApps > 0 ? " Added " + addedApps + " built-in app" + (addedApps == 1 ? "" : "s") + " the recipe's list didn't have, unticked." : "") + " Review setup to start it.");
        }

        void ExportRecipe()
        {
            if (running) return;
            string chosen = Host.SaveFile(Window, "Freshkit recipe (*.freshkit.json)|*.freshkit.json", "setup.freshkit.json");
            if (chosen == null) return;
            try { File.WriteAllText(chosen,CaptureRecipe().Serialize(), new UTF8Encoding(false)); Log("Setup recipe exported."); }
            catch (Exception ex) { Info("Couldn't export recipe", ex.Message); }
        }

        void ImportRecipe()
        {
            if (running) return;
            string chosen = Host.OpenFile(Window, "Freshkit recipe or winget export (*.json)|*.json");
            if (chosen == null) return;
            try
            {
                if (new FileInfo(chosen).Length > 4 * 1024 * 1024) throw new InvalidDataException("The recipe exceeds 4 MB.");
                bool custom; var recipe = SetupRecipe.Parse(File.ReadAllText(chosen),Engine.CurrentListText(out custom));
                PreviewRecipe(recipe);
            }
            catch (Exception ex) { Info("Couldn't import recipe", ex.Message); }
        }

        void ImportRecipeFromLink()
        {
            if (running) return;
            var box = new TextBox { Style = StyleOf("Input"), Tag = "https://gist.github.com/…" };
            ShowDialog("Import setup recipe from link", "Paste an https link to a Freshkit recipe or winget export, such as a GitHub gist or a file on GitHub. Freshkit downloads it (up to 4 MB) and shows what it contains before anything changes.", "Download", "Cancel", delegate
            {
                Uri uri;
                try { uri = RecipeLink.Normalize(box.Text); }
                catch (Exception ex) { Info("Check the link", ex.Message); return; }
                SetStatus("Downloading recipe from " + uri.Host + "...", DotBusy);
                new Thread(delegate ()
                {
                    string text = null, error = null;
                    try { text = RecipeLink.Download(uri); } catch (Exception ex) { error = ex.Message; }
                    Ui(delegate
                    {
                        SetStatus("Ready", DotOk);
                        if (running) return;
                        if (error != null) { Info("Couldn't download the recipe", error); return; }
                        try { bool custom; PreviewRecipeWith(SetupRecipe.Parse(text, Engine.CurrentListText(out custom)), null, "From " + uri.Host + uri.AbsolutePath, null); }
                        catch (Exception ex) { Info("Couldn't import recipe", ex.Message); }
                    });
                }) { IsBackground = true }.Start();
            }, box);
        }

        void PreviewRecipe(SetupRecipe recipe) { PreviewRecipeWith(recipe, null, null, null); }

        void PreviewRecipeWith(SetupRecipe recipe, string title, string extra, Action applied)
        {
                ValidateRecipe(recipe);
                var preview = new StringBuilder();
                if (!string.IsNullOrEmpty(extra)) preview.AppendLine(extra).AppendLine();
                var selected = new HashSet<string>(recipe.Apps, StringComparer.OrdinalIgnoreCase);
                foreach (var p in ListFile.Parse(recipe.ListText).Packages)
                {
                    string key = Data.KeyFor(p.IsGitHub ? "github" : p.IsWinget ? "winget" : "choco", p.Id);
                    if (selected.Contains(key)) preview.AppendLine(p.Name + "  ·  " + key + (string.IsNullOrEmpty(p.Parameters) ? "" : "\n  Installer arguments: " + p.Parameters));
                }
                if (recipe.HasWindowsSelections)
                {
                    preview.AppendLine("\nWindows tweaks: " + string.Join(", ", recipe.Tweaks.ToArray()));
                    preview.AppendLine("App removals: " + string.Join(", ", recipe.Remove.ToArray()));
                    preview.AppendLine("Backup selections: " + string.Join(", ", recipe.Backups.ToArray()));
                    preview.AppendLine("Restore point: " + recipe.RestorePoint + "; force Edge removal: " + recipe.ForceEdge);
                }
                if (recipe.ManualApps.Count > 0) preview.AppendLine("\nManual install checklist:\n" + string.Join("\n", recipe.ManualApps.ToArray()));
                var pins = PcCopy.ReadPins(recipe.ListText);
                if (pins.Count > 0)
                {
                    preview.AppendLine("\nPinned versions (installed exactly, not upgraded):");
                    foreach (var pin in pins) preview.AppendLine(pin.Key + "  ·  " + pin.Value);
                }
                var details = new TextBox { Text = preview.ToString(), IsReadOnly = true, TextWrapping = System.Windows.TextWrapping.Wrap, VerticalContentAlignment = System.Windows.VerticalAlignment.Top, Height = 180, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new System.Windows.Thickness(0, 10, 0, 0), Style = StyleOf("Input") };
                Confirm(title ?? "Import setup recipe?", recipe.Apps.Count + " selected app" + (recipe.Apps.Count == 1 ? ". " : "s. ") + (recipe.HasWindowsSelections ? "Replaces this session's list, app selection, Windows tweaks, removals and backup selections. Built-in apps missing from the recipe's list are added unticked." : "Imports app selections from winget's built-in sources; version pins are ignored and the current release will be used. Windows and backup selections stay as they are.") + " Review the source IDs and installer arguments below. Apply changes the selections; Review setup starts installation.", "Apply to session", delegate
                {
                    try { ApplyRecipe(recipe); if (applied != null) applied(); } catch (Exception ex) { Info("Couldn't apply recipe", ex.Message); }
                }, details);
        }
    }
}
