// Freshkit - readable setup review. Preparing a review never starts a job.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;

namespace Freshkit
{
    internal sealed partial class MainUi
    {
        HashSet<string> reviewedPendingTweaks;
        void InitReview()
        {
            InitPreflight();
            InitAudit();
            Click("BtnReviewClose", delegate { CloseReview(); });
            Click("BtnReviewCancel", delegate { CloseReview(); });
            Click("BtnReviewApps", delegate { CloseReview(); Navigate("NavApps"); Get<TextBox>("SearchBox").Focus(); });
            Click("BtnReviewTweaks", delegate { CloseReview(); Navigate("NavTweaks"); });
            Click("BtnReviewKit", delegate { CloseReview(); Navigate("NavDrivers"); });
            Click("BtnReviewDriverPreview", delegate { OpenDriverPreview(); });
            Click("BtnReviewBackup", delegate { ChooseReviewBackup(); });
            Get<CheckBox>("ReviewRestore").Checked += delegate
            {
                if (Get<CheckBox>("ReviewRestore").Tag == null) ChooseReviewBackup();
            };
            foreach (string name in new[] { "ReviewKit", "ReviewDrivers", "ReviewUpgrade" })
            {
                Get<CheckBox>(name).Checked += delegate { RefreshReviewKitOptions(); };
                Get<CheckBox>(name).Unchecked += delegate { RefreshReviewKitOptions(); };
            }
            Get<CheckBox>("ReviewTweaks").Checked += delegate { UpdateReviewStart(); };
            Get<CheckBox>("ReviewTweaks").Unchecked += delegate { UpdateReviewStart(); };
            Click("BtnReviewStart", delegate
            {
                if (running) return;
                if (!ReviewPreflightReady)
                {
                    Get<TextBlock>("ReviewValidation").Text = "Wait for readiness checks to finish, or Recheck if they have expired.";
                    if (!reviewPreflightBusy) RefreshReviewPreflight();
                    return;
                }
                JobSpec spec = BuildReviewedJob();
                if (spec == null) return;
                CloseReview();
                Navigate("NavProgress");
                if (spec.Action == null && spec.DriverKit == null && spec.WifiKit == null &&
                    spec.DebloatArgs == null && spec.OemRemovals == null && spec.StartupRules == null) FinishLocalSetup(spec);
                else RunJob(spec, null);
            });
        }

        void CloseReview()
        {
            reviewPreflightGeneration++; reviewPreflightBusy = false; reviewKitCheckGeneration++; reviewKitCheckBusy = false;
            Get<Grid>("ReviewSheet").Visibility = Visibility.Collapsed;
            UpdateModalSurfaces();
            Get<Button>("BtnInstall").Focus();
        }

        void UpdateModalSurfaces()
        {
            bool enabled = Get<Grid>("ReviewSheet").Visibility != Visibility.Visible && Get<Grid>("SearchSheet").Visibility != Visibility.Visible;
            Get<Border>("NavigationSurface").IsEnabled = enabled;
            Get<Grid>("ContentSurface").IsEnabled = enabled;
        }

        void ChooseReviewBackup()
        {
            var restore = Get<CheckBox>("ReviewRestore");
            string chosen = Host.OpenFile(Window, "Settings backup (*.zip)|*.zip", Engine.ExeDir);
            if (chosen != null)
            {
                bool alreadySelected = restore.IsChecked == true;
                restore.Tag = chosen;
                Get<TextBlock>("ReviewBackupPath").Text = chosen;
                restore.IsChecked = true;
                if (alreadySelected) ReviewRestoreChanged();
            }
            else if (restore.Tag == null) restore.IsChecked = false;
        }

        void OpenInstallPlan()
        {
            if (running) return;
            reviewInitializing = true;
            int n = 0, installed = 0;
            StringBuilder appText = new StringBuilder(), appIds = new StringBuilder(); // names in the list; package IDs and switches in its tooltip
            foreach (AppItem app in apps) if (app.IsSelected)
            {
                n++; if (app.Installed) installed++;
                if (appText.Length > 0) { appText.AppendLine(); appIds.AppendLine(); }
                appText.Append(app.Name);
                if (app.Edition != null) appText.Append(" · ").Append(app.Edition);
                appText.Append(" · ").Append(app.SourceLabel);
                if (app.Installed) appText.Append(" · Installed");
                appIds.Append(app.Name).Append(": ").Append(app.Subtitle);
            }
            int tweaks = debloat == null ? 0 : debloat.PendingFeatures().Count;
            int removals = (debloat == null ? 0 : debloat.SelectedApps().Count) + (oemApps == null ? 0 : SelectedOemApps().Count);
            bool edge = Get<CheckBox>("ForceEdgeSwitch").IsChecked == true;
            bool steam = pendingSteamLibraries != null && pendingSteamLibraries.Count > 0;
            bool manual = manualApps != null && manualApps.Count > 0;
            bool copy = pendingCopySettings || pendingCopyDrivers || pendingCopyStartup;
            if (n == 0 && tweaks + removals == 0 && !edge && !steam && !manual && !copy)
            {
                reviewInitializing = false;
                Info("Nothing selected", "Pick apps or Windows tweaks before reviewing setup."); return;
            }

            Get<TextBlock>("ReviewSummary").Text = n + " apps · " + tweaks + " tweaks · " + (removals + (edge ? 1 : 0)) + " removals";
            Get<TextBlock>("ReviewAppsTitle").Text = "Apps · " + n + " selected";
            Get<TextBlock>("ReviewAppsDetail").Text = (n > 0 ? appText.ToString() : "No apps selected.") +
                (steam ? "\n\nSteam libraries to reconnect:\n" + string.Join("\n", pendingSteamLibraries.ToArray()) : "") +
                (manualApps != null && manualApps.Count > 0 ? "\n\nManual install checklist:\n" + string.Join("\n", manualApps.ToArray()) : "");
            Get<TextBlock>("ReviewAppsDetail").ToolTip = n > 0 ? appIds.ToString() : null;
            Get<TextBlock>("ReviewInstalled").Text = installed > 0 ? installed + (installed == 1 ? " selected app was" : " selected apps were") + " detected as installed. Choose whether to update below." : "Installed status is based on Scan this PC; unmarked apps may already be installed.";
            Get<CheckBox>("ReviewUpgrade").IsChecked = true;
            RefreshReviewEstimate();
            Get<CheckBox>("ReviewDrivers").IsChecked = online || Engine.KitAppCount() == 0;
            Get<Border>("ReviewDriverCard").Visibility = n > 0 ? Visibility.Visible : Visibility.Collapsed;
            Get<CheckBox>("ReviewUpgrade").Visibility = n > 0 ? Visibility.Visible : Visibility.Collapsed;
            Get<TextBlock>("ReviewInstalled").Visibility = n > 0 ? Visibility.Visible : Visibility.Collapsed;
            Get<Expander>("ReviewAppList").IsExpanded = n <= 5;

            RefreshReviewTweaks();
            Get<CheckBox>("ReviewTweaks").IsChecked = Get<CheckBox>("ReviewTweaks").IsEnabled;
            Get<CheckBox>("ReviewRestorePoint").IsChecked = Get<CheckBox>("RestorePointSwitch").IsChecked;


            int kitDrivers = Engine.KitDriverCount(), kitWifi = Engine.KitWifiCount(), kitApps = Engine.KitAppCount();
            Get<TextBlock>("ReviewKitDetail").Text = kitDrivers + " driver files · " + kitWifi + " saved Wi-Fi networks" + (kitApps > 0 ? " · " + kitApps + " app installers (installed from the kit, online if that fails)" : "");
            Get<Border>("ReviewKitCard").Visibility = !string.IsNullOrEmpty(Engine.KitDir) ? Visibility.Visible : Visibility.Collapsed;
            Get<CheckBox>("ReviewKit").IsChecked = kitDrivers + kitWifi + kitApps > 0 && (!online || pendingCopyDrivers);

            bool canRestore = n > 0 || steam || copy;
            string zip = canRestore ? RestoreCandidate() : null;
            Get<Border>("ReviewRestoreCard").Visibility = canRestore ? Visibility.Visible : Visibility.Collapsed;
            Get<CheckBox>("ReviewRestore").Tag = zip;
            Get<CheckBox>("ReviewRestore").IsChecked = zip != null;
            Get<TextBlock>("ReviewBackupPath").Text = zip ?? "No backup selected. Choose a settings backup ZIP to restore after setup.";
            Get<CheckBox>("ReviewAllowMismatch").IsChecked = Get<CheckBox>("MismatchSwitch").IsChecked;
            Get<TextBlock>("ReviewValidation").Text = "";
            Get<ScrollViewer>("ReviewScroll").ScrollToTop();
            Get<Grid>("ReviewSheet").Visibility = Visibility.Visible;
            reviewInitializing = false;
            UpdateModalSurfaces();
            if (!string.IsNullOrEmpty(Engine.KitDir) && Window.IsVisible) CheckKitReadiness(true);
            else reviewKitFiles = null;
            if (Window.IsVisible) RefreshReviewPreflight();
            UpdateReviewStart();
            Get<Button>("BtnReviewCancel").Focus();
            Get<TextBlock>("ReviewDriversDetail").Text = DriverPreviewSummary;
            if (n > 0 && Window.IsVisible)
            {
                RefreshDriverPreview(delegate
                {
                    if (Get<Grid>("ReviewSheet").Visibility != Visibility.Visible) return;
                    Get<TextBlock>("ReviewDriversDetail").Text = DriverPreviewSummary;
                    UpdateReviewStart();
                });
                Get<TextBlock>("ReviewDriversDetail").Text = DriverPreviewSummary;
                UpdateReviewStart();
            }
        }

        void RefreshReviewTweaks()
        {
            var pendingFeatures = debloat == null ? new List<string>() : debloat.PendingFeatures();
            bool addedPending = false;
            if (reviewedPendingTweaks != null)
                foreach (string id in pendingFeatures) if (!reviewedPendingTweaks.Contains(id)) { addedPending = true; break; }
            reviewedPendingTweaks = new HashSet<string>(pendingFeatures, StringComparer.OrdinalIgnoreCase);
            int pending = pendingFeatures.Count;
            int selected = debloat == null ? 0 : debloat.SelectedFeatures().Count;
            int removals = (debloat == null ? 0 : debloat.SelectedApps().Count) + (oemApps == null ? 0 : SelectedOemApps().Count);
            bool edge = Get<CheckBox>("ForceEdgeSwitch").IsChecked == true;
            var details = new StringBuilder();
            if (debloat != null)
            {
                foreach (var toggle in debloat.AllToggles) if (toggle.IsSelected) details.AppendLine((toggle.StateText == "Applied" ? "Already applied · skip: " : "Apply: ") + toggle.Label);
                foreach (var choice in debloat.AllChoices) if (choice.SelectedIndex > 0) details.AppendLine((choice.AlreadyCurrent ? "Already current · skip: " : "Apply: ") + choice.Label + ": " + choice.Options[choice.SelectedIndex]);
                foreach (var app in debloat.Apps) if (app.IsSelected) details.AppendLine("Remove: " + app.Name);
            }
            if (edge) details.AppendLine("Remove: Microsoft Edge (force removal; some Windows features rely on it)");
            var oem = oemApps == null ? new List<OemApp>() : SelectedOemApps();
            foreach (var app in oem) details.AppendLine("Remove: " + app.Name + " (" + app.Maker + ")");
            bool hasChanges = pending + removals > 0 || edge;
            Get<TextBlock>("ReviewTweaksDetail").Text = selected + " selected · " + pending + " pending · " + (selected - pending) + " already current\n" + (details.Length > 0 ? details.ToString().TrimEnd() : "No Windows changes selected.");
            var option = Get<CheckBox>("ReviewTweaks");
            option.IsEnabled = hasChanges;
            if (!hasChanges || (addedPending && Get<Grid>("ReviewSheet").Visibility == Visibility.Visible)) option.IsChecked = false;
            if (addedPending && Get<Grid>("ReviewSheet").Visibility == Visibility.Visible)
                Get<TextBlock>("ReviewValidation").Text = "Detection found additional pending tweaks. Review the updated list and enable Windows tweaks again to include them.";
            Get<CheckBox>("ReviewRestorePoint").Visibility = hasChanges ? Visibility.Visible : Visibility.Collapsed;
            UpdateReviewStart();
        }
        void UpdateReviewStart()
        {
            bool hasApps = Selection(false) != null;
            bool hasKit = Get<CheckBox>("ReviewKit").IsChecked == true && Engine.KitDriverCount() + Engine.KitWifiCount() + Engine.KitAppCount() > 0;
            bool hasTweaks = Get<CheckBox>("ReviewTweaks").IsEnabled && Get<CheckBox>("ReviewTweaks").IsChecked == true;
            int count = 0; foreach (AppItem app in apps) if (app.IsSelected) count++;
            int tweaks = hasTweaks && debloat != null ? debloat.PendingFeatures().Count : 0;
            int removals = !hasTweaks ? 0 : (debloat == null ? 0 : debloat.SelectedApps().Count) + (oemApps == null ? 0 : SelectedOemApps().Count) + (Get<CheckBox>("ForceEdgeSwitch").IsChecked == true ? 1 : 0);
            Get<TextBlock>("ReviewSummary").Text = count + (count == 1 ? " app" : " apps") + " · " + tweaks + (tweaks == 1 ? " tweak" : " tweaks") + " · " + removals + (removals == 1 ? " removal" : " removals");
            bool hasRestore = pendingCopySettings && Get<CheckBox>("ReviewRestore").IsChecked == true && Get<CheckBox>("ReviewRestore").Tag != null;
            if (hasRestore) Get<TextBlock>("ReviewSummary").Text += " · settings restore";
            if (hasKit && pendingCopyDrivers) Get<TextBlock>("ReviewSummary").Text += " · saved drivers";
            if (pendingCopyStartup) Get<TextBlock>("ReviewSummary").Text += " · startup choices";
            bool checkingDrivers = hasApps && Get<CheckBox>("ReviewDrivers").IsChecked == true && DriverPreviewBusy;
            bool steam = pendingSteamLibraries != null && pendingSteamLibraries.Count > 0;
            bool manual = manualApps != null && manualApps.Count > 0;
            bool checkingKit = reviewKitCheckBusy && Get<CheckBox>("ReviewKit").IsChecked == true;
            Get<Button>("BtnReviewStart").IsEnabled = !running && !checkingDrivers && !checkingKit && ReviewPreflightReady && (hasApps || hasKit || hasTweaks || hasRestore || pendingCopyStartup || steam || manual);
            RenderReviewPreflight();
        }

        JobSpec BuildReviewedJob()
        {
            if (!ReviewPreflightReady)
            {
                Get<TextBlock>("ReviewValidation").Text = "Readiness checks are pending or expired. Select Recheck before starting.";
                return null;
            }
            string selection = Selection(false);
            if (selection != null && Get<CheckBox>("ReviewDrivers").IsChecked == true && DriverPreviewBusy)
            {
                Get<TextBlock>("ReviewValidation").Text = "Wait for the driver preview to finish, or turn off driver installation.";
                return null;
            }
            var spec = new JobSpec { Title = selection != null ? "Setting up this PC" : "Applying Windows tweaks" };
            if (manualApps != null && manualApps.Count > 0) spec.ManualApps = new List<string>(manualApps);
            if (pendingStartupRules != null && pendingStartupRules.Count > 0 && (selection != null || pendingCopyStartup)) spec.StartupRules = new List<StartupRule>(pendingStartupRules);
            if (pendingSteamLibraries != null && pendingSteamLibraries.Count > 0)
            {
                spec.SteamLibraries = new List<string>(pendingSteamLibraries);
                if (selection == null) spec.Title = "Restoring this setup";
            }
            if (selection != null)
            {
                spec.Action = "Install"; spec.Apps = selection; spec.TrackAsInstall = true;
                spec.SkipDrivers = Get<CheckBox>("ReviewDrivers").IsChecked != true;
                spec.Upgrade = Get<CheckBox>("ReviewUpgrade").IsChecked == true;
            }
            if (Get<CheckBox>("ReviewRestore").IsChecked == true)
            {
                string zip = Get<CheckBox>("ReviewRestore").Tag as string;
                if (string.IsNullOrEmpty(zip) || !File.Exists(zip))
                {
                    Get<TextBlock>("ReviewValidation").Text = "Choose an existing backup ZIP, or turn off settings restore."; return null;
                }
                spec.RestoreZip = zip;
                spec.AllowMismatch = Get<CheckBox>("ReviewAllowMismatch").IsChecked == true;
            }
            if (Get<CheckBox>("ReviewKit").IsChecked == true)
            {
                if (Engine.KitDriverCount() > 0) spec.DriverKit = Path.Combine(Engine.KitDir, "Drivers");
                if (Engine.KitWifiCount() > 0) spec.WifiKit = Path.Combine(Engine.KitDir, "WiFi");
                if (Engine.KitAppCount() > 0 && spec.Action != null) spec.AppKit = Engine.KitAppsDir;
            }
            if (selection == null && (spec.RestoreZip != null || spec.DriverKit != null || spec.StartupRules != null)) spec.Title = "Restoring this setup";
            if (Get<CheckBox>("ReviewTweaks").IsChecked == true && debloat != null)
                spec.DebloatArgs = debloat.BuildArguments(Get<CheckBox>("ReviewRestorePoint").IsChecked == true, Get<CheckBox>("ForceEdgeSwitch").IsChecked == true);
            if (Get<CheckBox>("ReviewTweaks").IsChecked == true && oemApps != null && SelectedOemApps().Count > 0)
            { spec.OemRemovals = OemApps.JobEntries(SelectedOemApps()); spec.OemRestorePoint = spec.DebloatArgs == null && Get<CheckBox>("ReviewRestorePoint").IsChecked == true; }
            if (spec.Action == null && spec.DebloatArgs == null && spec.OemRemovals == null && spec.DriverKit == null && spec.WifiKit == null && spec.SteamLibraries == null && spec.RestoreZip == null && spec.ManualApps == null && spec.StartupRules == null)
            {
                Get<TextBlock>("ReviewValidation").Text = "Enable a section or go back and select apps to set up."; return null;
            }
            return spec;
        }

        void FinishLocalSetup(JobSpec spec)
        {
            if (RunningSetup()) { Info("Setup is already in progress", "Finish the saved setup before starting another one."); return; }
            bool custom;
            spec.ListText = Engine.CurrentListText(out custom);
            sessionSummary = null;
            sessionSetup = SetupProgress.Begin(spec, null);
            if (File.Exists(SetupProgress.PathName)) SetupProgress.Save(sessionSetup);
            InvalidateAuditResults();
            Action finish = delegate { StartPostSetupVerification(sessionSetup); PollProgress(); };
            if (spec.RestoreZip != null) RestoreSetupSettings(spec, delegate { finish(); });
            else finish();
        }

        bool RunningSetup()
        {
            return running || jobRunning || restoreRunning || Runs.ReadActive() != null;
        }
    }
}
