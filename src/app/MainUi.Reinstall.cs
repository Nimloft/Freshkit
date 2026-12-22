// Freshkit - PC copy folder (Copy this PC / Restore a copy) and daily settings backups.
// The folder holds a recipe, a settings backup, saved drivers, startup choices and Steam libraries. Nothing here is read without the user choosing it.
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
        bool pendingCopySettings, pendingCopyDrivers, pendingCopyStartup; // the loaded PC copy has a settings backup / saved drivers / startup choices to restore
        List<string> pendingSteamLibraries; // session-only: from the reinstall folder the user chose
        const string DailyBackupTask = "Freshkit daily settings backup";
        const string ReinstallFolderPrompt = "Choose a folder for your PC copy. Use a drive that won't be wiped, such as a second drive or a USB stick.";

        void InitReinstallActions()
        {
            InitCopyPc();
            Act("BtnPrepareReinstall", delegate { CopyThisPc(); });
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
                string profiles = SelectedSettingsProfiles();
                if (profiles == null) return;
                var box = Get<TextBox>("DailyBackupFolder");
                string folder = box.Text.Trim().Trim('"');
                if (folder.Length == 0 || !Directory.Exists(folder))
                {
                    folder = ChooseReinstallFolder("Choose a folder for daily settings backups. A second drive or a synced folder keeps them safe if Windows is reinstalled.");
                    if (folder == null) return;
                    box.Text = folder;
                }
                string at = (string)time.SelectedItem, count = Convert.ToString(((ComboBoxItem)keep.SelectedItem).Tag);
                RunRunner("Turning on daily settings backup", "ScheduleBackup", Vals("ArchivePath", folder, "Profiles", profiles, "Time", at, "Keep", count), null, delegate { RefreshDailyBackup(); });
            });
            Act("BtnDailyBackupOff", delegate { RunRunner("Turning off daily settings backup", "UnscheduleBackup", null, null, delegate { RefreshDailyBackup(); }); });
            RefreshDailyBackup();
        }

        Window ReinstallReviewWindow(string title, out DockPanel panel)
        {
            var window = new Window { Title = title, Owner = Window, Width = 760, Height = 640, MinWidth = 540, MinHeight = 360,
                WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = Frozen("#171D27"), Foreground = Frozen("#EEF2FA"), FontFamily = Window.FontFamily };
            window.Resources.MergedDictionaries.Add(Window.Resources);
            panel = new DockPanel { Margin = new Thickness(24) };
            window.Content = panel;
            return window;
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
            return Host.ChooseFolder(owner ?? Window, description);
        }

        void ConfirmReinstallFolder(string folder, CopyPlan plan)
        {
            Action write = delegate { WriteReinstallFolder(folder, plan); };
            Action go = write;
            if (plan.CloseApps.Count > 0)
            {
                go = delegate
                {
                    Confirm("Close " + plan.CloseApps.Count + " app" + (plan.CloseApps.Count == 1 ? "" : "s") + " and copy?", CloseAppsText(plan.CloseApps), "Close and copy", write);
                };
            }
            if (File.Exists(Path.Combine(folder, ReinstallManifest.FileName)))
            {
                Action next = go;
                go = delegate { Confirm("Replace the PC copy in this folder?", "This folder already has a Freshkit PC copy. Its recipe and manifest are replaced; older settings backups and drivers stay in the folder.", "Replace", next); };
            }
            if (ReinstallManifest.OnWindowsDrive(folder))
            {
                Action next = go;
                Confirm("This folder is on the Windows drive", "Reinstalling Windows normally wipes this drive, and the copy with it. Choose a folder on another drive or a USB stick, or move the folder somewhere safe before you reinstall.", "Use it anyway", next);
            }
            else go();
        }

        void WriteReinstallFolder(string folder, CopyPlan plan)
        {
            if (running) return;
            var recipe = plan.Recipe;
            var manifest = new ReinstallManifest { CreatedUtc = DateTime.UtcNow.ToString("o"), StartupOff = new List<StartupRule>(plan.StartupOff) };
            Action save = delegate { File.WriteAllText(Path.Combine(folder, ReinstallManifest.FileName), manifest.Serialize(), new UTF8Encoding(false)); };
            try
            {
                File.WriteAllText(Path.Combine(folder, manifest.Recipe), recipe.Serialize(), new UTF8Encoding(false));
                try { manifest.SteamLibraries = SteamLibraries.CollectPortable(); }
                catch (Exception ex) { Log("Steam libraries couldn't be read: " + ex.Message); }
                save();
            }
            catch (Exception ex) { Info("Couldn't save the PC copy", ex.Message); return; }
            Log("Saved the recipe and manifest to " + folder + ".");

            var summary = new StringBuilder("Saved to " + folder + ".\n\n" + plan.AppCount + " apps and your Windows settings: " + manifest.Recipe + ".\n");
            Action finish = delegate
            {
                summary.Append(manifest.SteamLibraries.Count == 0 ? "No Steam libraries outside the Windows drive.\n" : "Steam libraries to reconnect: " + string.Join(", ", manifest.SteamLibraries.ToArray()) + ".\n");
                if (manifest.StartupOff.Count > 0) summary.Append(manifest.StartupOff.Count + " apps that didn't start with Windows will be kept that way.\n");
                Info("PC copy ready", summary + "\nAfter reinstalling Windows, open Freshkit, choose Restore a copy… and pick " + ReinstallManifest.FileName + " in this folder.");
            };
            Action drivers = delegate
            {
                if (plan.DriverMode == null) { summary.Append("Drivers: not saved. Setup finds current drivers for the new install.\n"); finish(); return; }
                string kit = Path.Combine(folder, ReinstallManifest.KitFolder);
                RunScript("Saving drivers", "KitExport.ps1", "-KitDir " + Engine.Q(kit) + " -Mode " + plan.DriverMode, delegate (int rc)
                {
                    bool saved = Directory.Exists(Path.Combine(kit, "Drivers")) && Directory.GetFiles(Path.Combine(kit, "Drivers"), "*.inf", SearchOption.AllDirectories).Length > 0;
                    if (saved)
                    {
                        manifest.DriverKit = ReinstallManifest.KitFolder;
                        try { save(); } catch (Exception ex) { Log("Couldn't update the manifest: " + ex.Message); }
                    }
                    summary.Append(saved ? "Drivers: " + (plan.DriverMode == "All" ? "all third-party drivers" : "network drivers") + " saved in " + ReinstallManifest.KitFolder + ".\n"
                        : "Drivers weren't saved" + (rc == Proc.UacDeclined ? " (administrator permission was declined)" : "") + ". Setup still finds current drivers for the new install.\n");
                    finish();
                });
            };
            if (recipe.Backups.Count == 0) { summary.Append("App settings: none selected.\n"); drivers(); return; }
            string zipName = "settings-backup-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".zip";
            string zip = Path.Combine(folder, zipName);
            var close = plan.CloseApps;
            List<Reopen> reopen = null;
            Action beforeRun = close.Count == 0 ? null : (Action)delegate { reopen = BackupAppClose.Request(close, Log); };
            var values = Vals("ArchivePath", zip, "Profiles", string.Join(",", recipe.Backups.ToArray()));
            if (close.Count > 0) values["ForceClose"] = BackupAppClose.Ids(close);
            RunRunner("Copying this PC", "Backup", values, null, delegate (int rc)
            {
                BackupAppClose.ReopenApps(reopen, Log);
                if (File.Exists(zip))
                {
                    manifest.SettingsBackup = zipName;
                    try { save(); }
                    catch (Exception ex) { Info("Couldn't update the PC copy's manifest", ex.Message); return; }
                    summary.Append("App settings: " + zipName + (skippedBackupProfiles.Count > 0 ? " (" + skippedBackupProfiles.Count + " still open and skipped; see the activity log)" : "") + ".\n");
                    Get<TextBox>("ArchiveBox").Text = zip;
                }
                else summary.Append("App settings weren't backed up (nothing found, or every app was still open). See the activity log.\n");
                drivers();
            }, recipe.ListText, ApplyBackupResult, beforeRun);
        }

        void RestoreFromReinstallFolder()
        {
            if (running) return;
            string manifestPath = Host.OpenFile(Window, "Freshkit PC copy (" + ReinstallManifest.FileName + ")|" + ReinstallManifest.FileName + "|JSON files (*.json)|*.json");
            if (manifestPath == null) return;
            string folder = Path.GetDirectoryName(manifestPath);
            try
            {
                if (!string.Equals(Path.GetFileName(manifestPath), ReinstallManifest.FileName, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Choose the " + ReinstallManifest.FileName + " file saved by Copy this PC.");
                if (new FileInfo(manifestPath).Length > 1024 * 1024) throw new InvalidDataException("The PC copy's manifest exceeds 1 MB.");
                var manifest = ReinstallManifest.Parse(File.ReadAllText(manifestPath));
                string recipePath = Path.Combine(folder, manifest.Recipe);
                if (!File.Exists(recipePath)) throw new InvalidDataException("The recipe " + manifest.Recipe + " is missing from this folder.");
                if (new FileInfo(recipePath).Length > 4 * 1024 * 1024) throw new InvalidDataException("The recipe exceeds 4 MB.");
                bool custom;
                var recipe = SetupRecipe.Parse(File.ReadAllText(recipePath), Engine.CurrentListText(out custom));
                var libraries = ReviewSteamLibraries(manifest.SteamLibraries);
                if (libraries == null) return;
                string zip = manifest.SettingsBackup.Length > 0 ? Path.Combine(folder, manifest.SettingsBackup) : null;
                string kit = manifest.DriverKit.Length > 0 ? Path.Combine(folder, manifest.DriverKit) : null;
                if (kit != null && !Directory.Exists(Path.Combine(kit, "Drivers"))) kit = null;
                var extra = new StringBuilder();
                extra.AppendLine("PC copy: " + folder);
                if (zip != null && File.Exists(zip)) extra.AppendLine("Settings restored after setup: " + manifest.SettingsBackup);
                else { extra.AppendLine(zip == null ? "No settings backup in this copy." : "Settings backup " + manifest.SettingsBackup + " is missing, so settings won't be restored."); zip = null; }
                extra.AppendLine(kit != null ? "Saved drivers installed first: " + manifest.DriverKit : "No saved drivers; setup finds current drivers.");
                if (manifest.StartupOff.Count > 0) extra.AppendLine(manifest.StartupOff.Count + " apps that didn't start with Windows are kept that way after setup.");
                extra.Append(libraries.Count == 0 ? "No Steam libraries selected." : "Steam libraries re-added after setup: " + string.Join(", ", libraries.ToArray()));
                PreviewRecipeWith(recipe, "Restore this PC copy?", extra.ToString(), delegate
                {
                    if (zip != null) Get<TextBox>("ArchiveBox").Text = zip;
                    pendingSteamLibraries = libraries.Count > 0 ? new List<string>(libraries) : null;
                    pendingStartupRules = manifest.StartupOff.Count > 0 ? new List<StartupRule>(manifest.StartupOff) : null;
                    if (kit != null) Engine.KitDir = kit;
                    pendingCopySettings = zip != null; pendingCopyDrivers = kit != null; pendingCopyStartup = pendingStartupRules != null;
                    UpdateCount(); // a copy with no apps can still be reviewed again after closing the review
                    Log("PC copy loaded. Review setup installs the apps" + (kit != null ? " and saved drivers" : "") + (zip != null ? ", restores your settings" : "") + (libraries.Count > 0 ? ", re-adds your Steam libraries" : "") + ".");
                    Navigate("NavApps");
                    OpenInstallPlan();
                });
            }
            catch (Exception ex) { Info("Couldn't open the PC copy", ex.Message); }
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
            if (Host.ShowModal(dialog) != true) return null;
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
