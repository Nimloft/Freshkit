// Freshkit - Prepare for reinstall / Restore from reinstall folder (Profile ⋯ menu).
// The folder holds a recipe, a settings backup and Steam libraries. Nothing here is read without the user choosing the folder.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;

namespace Freshkit
{
    internal sealed partial class MainUi
    {
        List<string> pendingSteamLibraries; // session-only: from the reinstall folder the user chose
        const string DailyBackupTask = "Freshkit daily settings backup";
        const string ReinstallFolderPrompt = "Choose a folder for your reinstall kit. Use a drive that won't be wiped, such as a second drive or a USB stick.";

        void InitReinstallActions()
        {
            Act("BtnPrepareReinstall", delegate { PrepareForReinstall(); });
            Act("BtnCapturePc", delegate { CaptureCurrentPc(); });
            Act("BtnRestoreReinstall", delegate { RestoreFromReinstallFolder(); });
        }

        void InitReinstallAndDailyBackup()
        {
            InitReinstallActions();
            var time = Get<ComboBox>("DailyBackupTime");
            foreach (string t in new[] { "00:00", "03:00", "06:00", "09:00", "12:00", "15:00", "18:00", "21:00" }) time.Items.Add(t);
            time.SelectedIndex = 1;
            var keep = Get<ComboBox>("DailyBackupKeep");
            foreach (int n in new[] { 3, 7, 14, 30 }) keep.Items.Add(new ComboBoxItem { Content = "Keep " + n + " backups", Tag = n });
            keep.SelectedIndex = 1;
            Click("BtnDailyBackupBrowse", delegate
            {
                string folder = ChooseReinstallFolder("Choose a folder for daily settings backups. A second drive or a synced folder keeps them safe if Windows is reinstalled.");
                if (folder != null) Get<TextBox>("DailyBackupFolder").Text = folder;
            });
            Act("BtnDailyBackupOn", delegate
            {
                var box = Get<TextBox>("DailyBackupFolder");
                string folder = box.Text.Trim().Trim('"');
                if (folder.Length == 0 || !Directory.Exists(folder))
                {
                    folder = ChooseReinstallFolder("Choose a folder for daily settings backups. A second drive or a synced folder keeps them safe if Windows is reinstalled.");
                    if (folder == null) return;
                    box.Text = folder;
                }
                var ids = new List<string>();
                foreach (ProfileItem p in settingsProfiles) if (p.IsSelected) ids.Add(p.Id);
                string profiles = ids.Count == 0 || ids.Count == settingsProfiles.Count ? "ALL" : string.Join(",", ids.ToArray());
                string at = (string)time.SelectedItem, count = Convert.ToString(((ComboBoxItem)keep.SelectedItem).Tag);
                RunRunner("Turning on daily settings backup", "ScheduleBackup", Vals("ArchivePath", folder, "Profiles", profiles, "Time", at, "Keep", count), null, delegate { RefreshDailyBackup(); });
            });
            Act("BtnDailyBackupOff", delegate { RunRunner("Turning off daily settings backup", "UnscheduleBackup", null, null, delegate { RefreshDailyBackup(); }); });
            RefreshDailyBackup();
        }

        Window ReinstallReviewWindow(string title, out DockPanel panel)
        {
            var window = new Window { Title = title, Owner = Window, Width = 760, Height = 640, MinWidth = 540, MinHeight = 360,
                WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = Frozen("#13161C"), Foreground = Frozen("#E8EAED"), FontFamily = Window.FontFamily };
            panel = new DockPanel { Margin = new Thickness(24) };
            window.Content = panel;
            return window;
        }

        void CaptureCurrentPc()
        {
            if (RunningSetup()) return;
            var recipe = CaptureRecipe();
            recipe.Apps.Clear(); recipe.Tweaks.Clear(); recipe.Remove.Clear(); recipe.ManualApps.Clear(); recipe.ForceEdge = false;
            DockPanel panel;
            var dialog = ReinstallReviewWindow("Capture my current PC", out panel);
            var status = new TextBlock { Text = "Checking installed apps and Windows settings…", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12) };
            DockPanel.SetDock(status, Dock.Top); panel.Children.Add(status);
            var footer = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
            DockPanel.SetDock(footer, Dock.Bottom); panel.Children.Add(footer);
            var apply = new Button { Content = "Apply to session", Style = StyleOf("Primary"), IsEnabled = false, Margin = new Thickness(0, 0, 8, 0) };
            var prepare = new Button { Content = "Prepare reinstall folder…", Style = StyleOf("Secondary"), IsEnabled = false, Margin = new Thickness(0, 0, 8, 0) };
            var cancel = new Button { Content = "Close", Style = StyleOf("Secondary"), IsCancel = true };
            footer.Children.Add(apply); footer.Children.Add(prepare); footer.Children.Add(cancel);
            var rows = new StackPanel();
            panel.Children.Add(new ScrollViewer { Content = rows, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            var picks = new List<KeyValuePair<CheckBox, CaptureChoice>>();
            bool closed = false;
            SetupRecipe toPrepare = null;
            string destination = null;
            dialog.Closed += delegate { closed = true; };
            Action<bool> confirmSelection = save =>
            {
                if (RunningSetup()) return;
                try
                {
                    var chosen = SetupRecipe.Parse(recipe.Serialize(), recipe.ListText);
                    foreach (var pick in picks) if (pick.Key.IsChecked == true) pick.Value.Apply(chosen);
                    ValidateRecipe(chosen);
                    if (save)
                    {
                        destination = ChooseReinstallFolder(ReinstallFolderPrompt, dialog);
                        if (destination == null) return;
                        toPrepare = chosen;
                    }
                    else ApplyRecipe(chosen);
                    dialog.DialogResult = true;
                    if (!save) Navigate("NavApps");
                }
                catch (Exception ex) { status.Text = "Couldn't use the capture. " + ex.Message; }
            };
            apply.Click += delegate { confirmSelection(false); };
            prepare.Click += delegate { confirmSelection(true); };
            dialog.Loaded += delegate
            {
                new Thread(delegate ()
                {
                    try
                    {
                        var definitions = Debloat.Load();
                        var facts = AuditScan.Scan(new AuditTarget { Recipe = recipe, Capture = true }, definitions);
                        var proposed = PcCapture.Propose(recipe, facts, definitions);
                        if (Window.Dispatcher.HasShutdownStarted) return;
                        Ui(delegate
                        {
                            if (closed) return;
                            status.Text = proposed.Count == 0 ? "No entries were identified." :
                                "Review what to keep. Apply to session replaces your selections. Prepare reinstall folder saves this capture directly.";
                            if (facts.Registry == null || !facts.Registry.Complete) status.Text += "\nThe Windows app inventory was incomplete.";
                            foreach (string error in facts.Errors) status.Text += "\n" + error;
                            foreach (var item in proposed)
                            {
                                var check = new CheckBox { Content = new TextBlock { Text = item.Name + " · " + item.Detail, TextWrapping = TextWrapping.Wrap },
                                    IsChecked = true, Style = StyleOf("Switch"), Margin = new Thickness(0, 0, 0, 8) };
                                var row = new StackPanel { Margin = new Thickness(0, 0, 0, 6) };
                                row.Children.Add(check);
                                if (item.Grouped.Count > 0)
                                {
                                    var details = new TextBlock { Text = string.Join("\n", item.Grouped.ToArray()), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 5, 0, 4) };
                                    row.Children.Add(new Expander { Header = "Grouped entries (" + item.Grouped.Count + ")", Content = details,
                                        Foreground = Frozen("#A7B0BF"), Margin = new Thickness(47, -4, 0, 6) });
                                }
                                rows.Children.Add(row); picks.Add(new KeyValuePair<CheckBox, CaptureChoice>(check, item));
                            }
                            apply.IsEnabled = proposed.Count > 0;
                            prepare.IsEnabled = apply.IsEnabled;
                        });
                    }
                    catch (Exception ex)
                    {
                        if (!Window.Dispatcher.HasShutdownStarted) Ui(delegate { if (!closed) status.Text = "Couldn't capture this PC. " + ex.Message; });
                    }
                }) { IsBackground = true }.Start();
            };
            dialog.ShowDialog();
            if (toPrepare != null) ConfirmReinstallFolder(destination, toPrepare);
        }

        void RefreshDailyBackup()
        {
            new System.Threading.Thread(delegate ()
            {
                string output;
                string cmd = "$t=Get-ScheduledTask -TaskPath '\\' -TaskName '" + DailyBackupTask + "' -ErrorAction SilentlyContinue; if($t){$i=$t|Get-ScheduledTaskInfo -ErrorAction SilentlyContinue;'ON|'+$(if($i -and $i.NextRunTime){$i.NextRunTime.ToString('ddd d MMM HH:mm')}else{''})+'|'+$(if($i -and $i.LastRunTime -and $i.LastRunTime.Year -gt 2000){$i.LastRunTime.ToString('ddd d MMM HH:mm')+'|'+$i.LastTaskResult}else{'|'})+'|'+@($t.Actions)[0].Arguments}else{'OFF'}";
                try { Proc.Capture(Engine.PowerShellPath, "-NoProfile -NonInteractive -Command \"" + cmd.Replace("\"", "\\\"") + "\"", out output, 30000); }
                catch { output = ""; }
                Ui(delegate
                {
                    string line = "";
                    foreach (string l in output.Split('\n')) if (l.StartsWith("ON|") || l.StartsWith("OFF")) line = l.Trim();
                    var status = Get<TextBlock>("DailyBackupStatus");
                    if (!line.StartsWith("ON|")) { status.Text = "Off. Turn it on to save a settings backup every day without opening Freshkit. Apps that are open at that time are skipped."; return; }
                    string[] p = line.Split(new[] { '|' }, 5);
                    var folder = System.Text.RegularExpressions.Regex.Match(p.Length > 4 ? p[4] : "", "-ArchivePath \"([^\"]+)\"");
                    var keepMatch = System.Text.RegularExpressions.Regex.Match(p.Length > 4 ? p[4] : "", @"-Keep (\d+)");
                    if (folder.Success && Get<TextBox>("DailyBackupFolder").Text.Trim().Length == 0) Get<TextBox>("DailyBackupFolder").Text = folder.Groups[1].Value;
                    string last = p.Length > 3 && p[2].Length > 0 ? " Last run " + p[2] + (p[3] == "0" ? " (OK)." : " (didn't finish; see %LOCALAPPDATA%\\Freshkit\\logs).") : "";
                    status.Text = "On" + (folder.Success ? ": " + folder.Groups[1].Value : "") + (keepMatch.Success ? ", keeping " + keepMatch.Groups[1].Value : "") + "." + (p[1].Length > 0 ? " Next run " + p[1] + "." : "") + last + " Runs while you're signed in and catches up if the PC was off.";
                });
            }) { IsBackground = true }.Start();
        }

        string ChooseReinstallFolder(string description, Window owner = null)
        {
            using (var dialog = new System.Windows.Forms.FolderBrowserDialog { Description = description, ShowNewFolderButton = true })
            {
                if (dialog.ShowDialog(new WindowHandle(new System.Windows.Interop.WindowInteropHelper(owner ?? Window).Handle)) != System.Windows.Forms.DialogResult.OK) return null;
                return dialog.SelectedPath;
            }
        }

        void PrepareForReinstall()
        {
            if (running) return;
            string folder = ChooseReinstallFolder(ReinstallFolderPrompt);
            if (folder != null) ConfirmReinstallFolder(folder, CaptureRecipe());
        }

        void ConfirmReinstallFolder(string folder, SetupRecipe recipe)
        {
            Action go = delegate { WriteReinstallFolder(folder, recipe); };
            if (File.Exists(Path.Combine(folder, ReinstallManifest.FileName)))
            {
                Action next = go;
                go = delegate { Confirm("Replace the reinstall kit in this folder?", "This folder already has a Freshkit reinstall kit. Its recipe and manifest are replaced; older settings backups stay in the folder.", "Replace", next); };
            }
            if (ReinstallManifest.OnWindowsDrive(folder))
                Confirm("This folder is on the Windows drive", "Reinstalling Windows normally wipes this drive, and the kit with it. Choose a folder on another drive, or copy the folder somewhere safe before you reinstall.", "Use it anyway", go);
            else go();
        }

        void WriteReinstallFolder(string folder, SetupRecipe recipe)
        {
            if (running) return;
            var manifest = new ReinstallManifest { CreatedUtc = DateTime.UtcNow.ToString("o") };
            try
            {
                File.WriteAllText(Path.Combine(folder, manifest.Recipe), recipe.Serialize(), new UTF8Encoding(false));
                try { manifest.SteamLibraries = SteamLibraries.CollectPortable(); }
                catch (Exception ex) { Log("Steam libraries couldn't be read: " + ex.Message); }
                File.WriteAllText(Path.Combine(folder, ReinstallManifest.FileName), manifest.Serialize(), new UTF8Encoding(false));
            }
            catch (Exception ex) { Info("Couldn't prepare the reinstall folder", ex.Message); return; }

            string profiles = recipe.Backups.Count == 0 ? "ALL" : string.Join(",", recipe.Backups.ToArray());
            string zipName = "settings-backup-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".zip";
            string zip = Path.Combine(folder, zipName);
            Log("Saved recipe and reinstall manifest to " + folder + ". No drivers are copied: setup installs current drivers instead.");
            RunRunner("Preparing for reinstall", "Backup", Vals("ArchivePath", zip, "Profiles", profiles), null, delegate (int rc)
            {
                string backupText;
                if (File.Exists(zip))
                {
                    manifest.SettingsBackup = zipName;
                    try { File.WriteAllText(Path.Combine(folder, ReinstallManifest.FileName), manifest.Serialize(), new UTF8Encoding(false)); }
                    catch (Exception ex) { Info("Couldn't update the reinstall manifest", ex.Message); return; }
                    backupText = "App settings: " + zipName + ".";
                    if (skippedBackupProfiles.Count > 0) backupText += " " + skippedBackupProfiles.Count + " skipped. See Needs attention on Settings backup.";
                    else if (rc != 0) backupText += " See the activity log for details.";
                }
                else backupText = "App settings weren't backed up (nothing found, or every app was running). See the activity log; you can run Prepare for reinstall again after closing apps.";
                Get<TextBox>("ArchiveBox").Text = File.Exists(zip) ? zip : Get<TextBox>("ArchiveBox").Text;
                string steamText = manifest.SteamLibraries.Count == 0 ? "No Steam libraries outside the Windows drive." : "Steam libraries to re-add: " + string.Join(", ", manifest.SteamLibraries.ToArray()) + ".";
                Info("Reinstall folder ready", "Saved to " + folder + ".\n\nRecipe: " + manifest.Recipe + " (apps, Windows tweaks, removals and backup choices).\n" + backupText + "\n" + steamText +
                    "\n\nAfter reinstalling Windows, open Freshkit and choose Profile ⋯ → Restore from reinstall folder…");
            }, recipe.ListText, ApplyBackupResult);
        }

        void RestoreFromReinstallFolder()
        {
            if (running) return;
            string folder = ChooseReinstallFolder("Choose the folder you saved with Prepare for reinstall.");
            if (folder == null) return;
            try
            {
                string manifestPath = Path.Combine(folder, ReinstallManifest.FileName);
                if (!File.Exists(manifestPath)) throw new InvalidDataException("This folder has no " + ReinstallManifest.FileName + ". Choose the folder made by Prepare for reinstall.");
                if (new FileInfo(manifestPath).Length > 1024 * 1024) throw new InvalidDataException("The reinstall manifest exceeds 1 MB.");
                var manifest = ReinstallManifest.Parse(File.ReadAllText(manifestPath));
                string recipePath = Path.Combine(folder, manifest.Recipe);
                if (!File.Exists(recipePath)) throw new InvalidDataException("The recipe " + manifest.Recipe + " is missing from this folder.");
                if (new FileInfo(recipePath).Length > 4 * 1024 * 1024) throw new InvalidDataException("The recipe exceeds 4 MB.");
                bool custom;
                var recipe = SetupRecipe.Parse(File.ReadAllText(recipePath), Engine.CurrentListText(out custom));
                var libraries = ReviewSteamLibraries(manifest.SteamLibraries);
                if (libraries == null) return;
                string zip = manifest.SettingsBackup.Length > 0 ? Path.Combine(folder, manifest.SettingsBackup) : null;
                var extra = new StringBuilder();
                extra.AppendLine("Reinstall folder: " + folder);
                if (zip != null && File.Exists(zip)) extra.AppendLine("Settings restored after setup: " + manifest.SettingsBackup);
                else { extra.AppendLine(zip == null ? "No settings backup in this kit." : "Settings backup " + manifest.SettingsBackup + " is missing, so settings won't be restored."); zip = null; }
                extra.Append(libraries.Count == 0 ? "No Steam libraries selected." : "Steam libraries re-added after setup: " + string.Join(", ", libraries.ToArray()));
                PreviewRecipeWith(recipe, "Restore from reinstall folder?", extra.ToString(), delegate
                {
                    if (zip != null) Get<TextBox>("ArchiveBox").Text = zip;
                    pendingSteamLibraries = libraries.Count > 0 ? new List<string>(libraries) : null;
                    Log("Reinstall folder loaded. Review setup installs the apps" + (zip != null ? ", restores your settings" : "") + (libraries.Count > 0 ? " and re-adds your Steam libraries" : "") + ".");
                    Navigate("NavApps");
                    OpenInstallPlan();
                });
            }
            catch (Exception ex) { Info("Couldn't open the reinstall folder", ex.Message); }
        }

        List<string> ReviewSteamLibraries(List<string> saved)
        {
            var resolved = saved.FindAll(SteamLibraries.Exists);
            var missing = saved.FindAll(path => !resolved.Contains(path));
            if (missing.Count == 0) return resolved;
            DockPanel panel;
            var dialog = ReinstallReviewWindow("Locate moved Steam libraries", out panel);
            var intro = new TextBlock { Text = "Choose the new folder for each moved library. It must contain its steamapps folder. Unresolved entries are skipped.", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12) };
            DockPanel.SetDock(intro, Dock.Top); panel.Children.Add(intro);
            var next = new Button { Content = "Continue to recipe", Style = StyleOf("Primary"), HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
            DockPanel.SetDock(next, Dock.Bottom); panel.Children.Add(next);
            var rows = new StackPanel();
            panel.Children.Add(new ScrollViewer { Content = rows, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            var mappings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string path in missing)
            {
                var label = new TextBlock { Text = path + " · folder missing", TextWrapping = TextWrapping.Wrap };
                rows.Children.Add(label);
                var browse = new Button { Content = "Locate folder…", Style = StyleOf("Secondary"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 6, 0, 14) };
                rows.Children.Add(browse);
                browse.Click += delegate
                {
                    string folder = ChooseReinstallFolder("Locate the Steam library previously at " + path, dialog);
                    if (folder == null) return;
                    if (!SteamLibraries.Exists(folder))
                    {
                        string current;
                        label.Text = path + (mappings.TryGetValue(path, out current) ? "\nCurrent replacement: " + current : "") + "\nChoose a folder that contains steamapps.";
                        return;
                    }
                    mappings[path] = folder; label.Text = path + "\nNew folder: " + folder;
                };
            }
            next.Click += delegate { dialog.DialogResult = true; };
            if (dialog.ShowDialog() != true) return null;
            foreach (string folder in mappings.Values)
                if (!resolved.Exists(p => SteamLibraries.SamePath(p, folder))) resolved.Add(folder);
            return resolved;
        }

        void ApplyPendingSteamLibraries(SetupRecord record)
        {
            var job = record.Recipe;
            if (job == null || job.SteamLibraries == null || job.SteamLibraries.Count == 0) return;
            var libraries = job.SteamLibraries;
            bool complete;
            string message = SteamLibraries.ApplyToInstalledSteam(libraries, delegate (string name) { var found = Process.GetProcessesByName(name); bool any = found.Length > 0; foreach (var p in found) p.Dispose(); return any; }, out complete);
            record.SteamResult = new AuditRow { Category = "Setup", Key = "steam", Name = "Reconnect Steam libraries", Status = complete ? "Verified" : "Attention", Detail = message };
            if (complete)
            {
                job.SteamLibraries = null;
                if (record.VerificationJob != null) record.VerificationJob.SteamLibraries = null;
                pendingSteamLibraries = null;
            }
            if (File.Exists(SetupProgress.PathName)) { try { SetupProgress.Save(record); } catch { } }
            if (message != null) Log(message);
        }
    }
}
