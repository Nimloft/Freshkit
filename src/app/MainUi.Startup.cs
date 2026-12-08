// Freshkit - Startup apps window (Windows tweaks > Quick select > Startup apps): switch startup entries on or off.
// Entries are only marked on/off (Task Manager's method), never deleted.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;

namespace Freshkit
{
    internal sealed partial class MainUi
    {
        List<StartupRule> pendingStartupRules; // session-only: from the PC copy the user restored

        void InitStartupApps()
        {
            Click("BtnStartupApps", delegate { OpenStartupApps(); });
        }

        void OpenStartupApps()
        {
            if (running) return;
            DockPanel panel;
            var dialog = ReinstallReviewWindow("Startup apps", out panel);
            var intro = new TextBlock { Text = "Checking which apps start with Windows…", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12) };
            DockPanel.SetDock(intro, Dock.Top); panel.Children.Add(intro);
            var footer = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
            DockPanel.SetDock(footer, Dock.Bottom); panel.Children.Add(footer);
            var apply = new Button { Content = "Apply changes", Style = StyleOf("Primary"), IsEnabled = false, Margin = new Thickness(0, 0, 8, 0) };
            var close = new Button { Content = "Close", Style = StyleOf("Secondary"), IsCancel = true };
            footer.Children.Add(apply); footer.Children.Add(close);
            var rows = new StackPanel();
            panel.Children.Add(new ScrollViewer { Content = rows, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            var switches = new List<KeyValuePair<CheckBox, StartupEntry>>();
            var errors = new List<string>();
            List<StartupEntry> entries = null;
            try { entries = StartupApps.Read(errors); }
            catch (Exception ex) { errors.Add(ex.Message); entries = new List<StartupEntry>(); }
            intro.Text = entries.Count == 0 ? "No startup entries were found." :
                "Switch off apps you don't need at sign-in. Freshkit only marks them off, the way Task Manager does, so you can switch them back on any time." +
                (entries.Exists(e => !e.UserScope) ? " Changing all-users entries asks for administrator permission." : "");
            if (errors.Count > 0) intro.Text += "\n" + string.Join("\n", errors.ToArray());
            foreach (var entry in entries)
            {
                bool wasOff = pendingStartupRules != null && pendingStartupRules.Exists(r => StartupApps.Matches(entry, r.App, null));
                var text = new TextBlock { TextWrapping = TextWrapping.Wrap };
                text.Inlines.Add(new System.Windows.Documents.Run(entry.Name) { FontWeight = FontWeights.SemiBold });
                text.Inlines.Add(new System.Windows.Documents.Run("  ·  " + entry.Location + (wasOff ? "  ·  didn't start with Windows on your old PC" : "")) { Foreground = Frozen("#9AA8BD") });
                var check = new CheckBox { Content = text, IsChecked = entry.Enabled, Style = StyleOf("Switch"), Margin = new Thickness(0, 0, 0, 10), ToolTip = entry.Command };
                check.Checked += delegate { apply.IsEnabled = true; };
                check.Unchecked += delegate { apply.IsEnabled = true; };
                rows.Children.Add(check);
                switches.Add(new KeyValuePair<CheckBox, StartupEntry>(check, entry));
            }
            var elevated = new List<StartupEntry>();
            apply.Click += delegate
            {
                int changed = 0;
                foreach (var pair in switches)
                {
                    bool on = pair.Key.IsChecked == true;
                    if (on == pair.Value.Enabled) continue;
                    if (!pair.Value.UserScope) { elevated.Add(new StartupEntry { Scope = pair.Value.Scope, Name = pair.Value.Name, Enabled = on }); continue; }
                    try { StartupApps.SetUser(pair.Value, on); changed++; Log("Startup " + (on ? "on" : "off") + ": " + pair.Value.Name); }
                    catch (Exception ex) { Log("Couldn't change " + pair.Value.Name + ": " + ex.Message); }
                }
                if (changed > 0) Log("Changed " + changed + " startup app" + (changed == 1 ? "" : "s") + ". They take effect at the next sign-in.");
                dialog.Close();
            };
            Host.ShowModal(dialog);
            if (elevated.Count > 0) ApplyElevatedStartup(elevated);
        }

        // ---------------------------------------------------------------- game library drive (Apps ⋯ menu)
        void InitGameLibrary()
        {
            Click("BtnGameLibrary", delegate { OpenGameLibrary(); });
        }

        void OpenGameLibrary()
        {
            if (running) return;
            DockPanel panel;
            var dialog = ReinstallReviewWindow("Game library drive", out panel);
            dialog.Height = 520;
            var intro = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 14),
                Text = "Keep games on one folder, such as D:\\Games, so they survive a Windows reinstall. Freshkit creates a subfolder for each launcher you tick and changes only launchers that are closed." };
            DockPanel.SetDock(intro, Dock.Top); panel.Children.Add(intro);
            var footer = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
            DockPanel.SetDock(footer, Dock.Bottom); panel.Children.Add(footer);
            var apply = new Button { Content = "Set up library", Style = StyleOf("Primary"), IsEnabled = false, Margin = new Thickness(0, 0, 8, 0) };
            var close = new Button { Content = "Close", Style = StyleOf("Secondary"), IsCancel = true };
            footer.Children.Add(apply); footer.Children.Add(close);
            var body = new StackPanel();
            panel.Children.Add(new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            var row = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            row.ColumnDefinitions.Add(new ColumnDefinition()); row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var path = new TextBox { Style = StyleOf("Input"), Tag = "Game library folder, such as D:\\Games" };
            var browse = new Button { Content = "Browse", Style = StyleOf("Secondary"), Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(12, 7, 12, 7) };
            Grid.SetColumn(browse, 1); row.Children.Add(path); row.Children.Add(browse); body.Children.Add(row);
            var status = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Frozen("#9AA8BD"), Margin = new Thickness(0, 0, 0, 14) };
            body.Children.Add(status);
            Func<string, CheckBox> option = delegate (string text) { var c = new CheckBox { Content = text, IsChecked = true, Style = StyleOf("Switch"), Margin = new Thickness(0, 0, 0, 10) }; body.Children.Add(c); return c; };
            var steam = option("Steam: add the folder as a Steam library" + (SteamLibraries.InstalledRoot() == null ? " (Steam isn't installed yet)" : ""));
            var epic = option("Epic Games: install new games there");
            var gog = option("GOG Galaxy: create a GOG Games folder");
            var emulators = option("Emulators: create ROMs and BIOS folders");
            Action check = delegate
            {
                string text = path.Text.Trim().Trim('"');
                string error = text.Length == 0 ? "Choose a folder." : GameLibrary.Check(text);
                if (error == null && ReinstallManifest.OnWindowsDrive(text)) error = "This folder is on the Windows drive, so a reinstall may wipe it. You can still use it.";
                status.Text = error ?? "Ready.";
                apply.IsEnabled = text.Length > 0 && GameLibrary.Check(text) == null;
            };
            path.TextChanged += delegate { check(); };
            browse.Click += delegate { string folder = Host.ChooseFolder(dialog, "Choose or create a folder for your games, such as D:\\Games."); if (folder != null) path.Text = folder; };
            check();
            List<string> report = null;
            apply.Click += delegate
            {
                try
                {
                    report = GameLibrary.Apply(path.Text.Trim().Trim('"'), steam.IsChecked == true, epic.IsChecked == true, gog.IsChecked == true, emulators.IsChecked == true,
                        delegate (string name) { var found = System.Diagnostics.Process.GetProcessesByName(name); bool any = found.Length > 0; foreach (var p in found) p.Dispose(); return any; });
                    dialog.Close();
                }
                catch (Exception ex) { status.Text = "Couldn't set up the library. " + ex.Message; }
            };
            Host.ShowModal(dialog);
            if (report == null) return;
            foreach (string line in report) Log(line);
            Info("Game library ready", string.Join("\n\n", report.ToArray()));
        }

        void ApplyElevatedStartup(List<StartupEntry> changes)
        {
            string work = null;
            try
            {
                work = Engine.ExtractWork();
                var list = changes.ConvertAll(c => (object)new Dictionary<string, object> { { "Scope", c.Scope }, { "Name", c.Name }, { "Enabled", c.Enabled } });
                string file = Path.Combine(work, "startup-changes.json");
                File.WriteAllText(file, Engine.Json.Serialize(list), new UTF8Encoding(false));
                string folder = work;
                RunScript("Changing startup apps", "Startup.ps1", "-Changes " + Engine.Q(file), delegate { Engine.Cleanup(folder); });
                work = null;
            }
            catch (Exception ex) { Info("Couldn't change startup apps", ex.Message); }
            finally { if (work != null) Engine.Cleanup(work); }
        }
    }
}
