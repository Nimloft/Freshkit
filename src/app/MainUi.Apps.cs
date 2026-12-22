// Freshkit - Apps page: list, profiles, search & add, scan this PC, install plan.
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace Freshkit
{
    internal sealed partial class MainUi
    {
        readonly ObservableCollection<AppGroup> groups = new ObservableCollection<AppGroup>();
        readonly ObservableCollection<CategoryFilter> rail = new ObservableCollection<CategoryFilter>();
        string categoryFilter = "popular";
        // The view to return to when the search box is cleared ("All apps" is used while searching).
        string filterBeforeSearch;
        // Categories opened with "Show more", kept across list reloads.
        readonly HashSet<string> expandedGroups = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        readonly List<AppItem> apps = new List<AppItem>();
        readonly Dictionary<string, bool> picks = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        readonly HashSet<string> installedKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        readonly ObservableCollection<SearchResult> searchResults = new ObservableCollection<SearchResult>();
        readonly ObservableCollection<PickItem> pickItems = new ObservableCollection<PickItem>();
        List<SavedProfile> savedProfiles = new List<SavedProfile>();
        bool applyingProfile, batching, starterDismissed, online = true;
        Dictionary<string, List<string>> dependencies = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        int searchRequest;
        CancellationTokenSource searchCancellation;
        Action<List<PickItem>> pickOk;

        void InitApps()
        {
            Get<ItemsControl>("GroupList").ItemsSource = groups;
            Get<ItemsControl>("GroupList").AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler(OnGroupToggle));
            EventManager.RegisterClassHandler(typeof(MenuItem), MenuItem.ClickEvent, new RoutedEventHandler(OnMenuItem));

            Get<ItemsControl>("CategoryRail").ItemsSource = rail;
            Get<ComboBox>("CategoryRail").SelectionChanged += delegate
            {
                var category = Get<ComboBox>("CategoryRail").SelectedItem as CategoryFilter;
                if (category != null) category.IsChecked = true;
            };
            Get<TextBox>("SearchBox").TextChanged += delegate
            {
                // Typing searches the whole catalog rather than only the open category; clearing it goes back to that view.
                bool searching = Get<TextBox>("SearchBox").Text.Trim().Length > 0;
                if (searching && categoryFilter != "*") { string was = categoryFilter; PickCategory("*"); filterBeforeSearch = was; }
                else if (!searching && filterBeforeSearch != null) { string back = filterBeforeSearch; filterBeforeSearch = null; PickCategory(back); }
                ApplyFilter();
            };
            Click("BtnAppsMore", delegate { OpenAppsMenu((Button)Get<Button>("BtnAppsMore")); });
            Click("BtnAll", delegate { Batch(delegate { foreach (AppItem a in apps) if (a.Visibility == Visibility.Visible) a.IsSelected = true; }); });
            Click("BtnNone", delegate { Batch(delegate { foreach (AppItem a in apps) if (a.Visibility == Visibility.Visible) a.IsSelected = false; }); });
            Click("BtnEditList", delegate { EditList(); });
            Click("BtnReload", delegate { Confirm("Reset this session?", "Restores the built-in list and removes session profiles. No installed apps are changed.", "Reset", delegate { Engine.SessionList = null; picks.Clear(); LoadList(true); }); });
            Act("BtnInstall", delegate { OpenInstallPlan(); });
            Act("BtnAddApps", delegate { OpenSearch(); });
            Act("BtnScan", delegate { ScanThisPc(); });

            var box = Get<ComboBox>("ProfileBox");
            box.SelectionChanged += delegate { if (!applyingProfile) ApplyProfileIndex(box.SelectedIndex); };
            Click("BtnSaveProfile", delegate { PromptProfileName(null); });
            Click("BtnDeleteProfile", delegate
            {
                int i = box.SelectedIndex - 1;
                if (i < 0 || i >= savedProfiles.Count) { Info("No saved profile selected", "Pick one of your saved profiles first."); return; }
                string name = savedProfiles[i].Name;
                Confirm("Delete profile \"" + name + "\"?", "Only the saved selection is removed. Your apps and list stay as they are.", "Delete", delegate
                {
                    try { ListFile.DeleteProfile(name); LoadList(false); Log("Deleted profile " + name + "."); }
                    catch (Exception ex) { Info("Couldn't delete the profile", ex.Message); }
                });
            });

            // search sheet
            Get<ItemsControl>("SearchResults").ItemsSource = searchResults;
            Get<ItemsControl>("SearchResults").AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler(OnAddResult));
            Click("BtnSearchClose", delegate { CloseSearch(); });
            Click("BtnSheetSearch", delegate { DoSearch(); });
            Click("BtnSearchRetry", delegate { DoSearch(); });
            InitReview();
            Get<TextBox>("SheetQuery").KeyDown += delegate (object s, KeyEventArgs e) { if (e.Key == Key.Enter) DoSearch(); };

            // pick sheet
            Get<ItemsControl>("PickList").ItemsSource = pickItems;
            Click("BtnPickAll", delegate { foreach (PickItem p in pickItems) p.IsSelected = true; });
            Click("BtnPickNone", delegate { foreach (PickItem p in pickItems) p.IsSelected = false; });
            Click("PickCancel", delegate { Get<Grid>("PickSheet").Visibility = Visibility.Collapsed; pickOk = null; });
            Click("PickOk", delegate
            {
                Get<Grid>("PickSheet").Visibility = Visibility.Collapsed;
                var chosen = new List<PickItem>();
                foreach (PickItem p in pickItems) if (p.IsSelected) chosen.Add(p);
                var a = pickOk; pickOk = null;
                if (a != null) a(chosen);
            });
        }

        static void OnAppTooltip(object sender, ToolTipEventArgs e)
        {
            var control = sender as ButtonBase;
            if (control == null || (!(control is CheckBox) && !"app-card-options".Equals(control.Tag))) return;
            var item = control.DataContext as AppItem;
            if (item == null) return;
            string id = item.Id;
            ShowLatestVersion(item.Source, id, text => { if (item.Id == id) item.SetLatestVersionStatus(text); });
        }

        static void ShowLatestVersion(string source, string id, Action<string> show)
        {
            var dispatcher = System.Windows.Threading.Dispatcher.CurrentDispatcher;
            var result = LatestVersions.Get(source, id);
            if (result.IsCompleted) { show(LatestVersions.Label(result.Result)); return; }
            show(LatestVersions.Label(null));
            result.ContinueWith(task =>
            {
                if (!dispatcher.HasShutdownStarted)
                    dispatcher.BeginInvoke(new Action(() => show(LatestVersions.Label(task.Result))));
            });
        }

        void Batch(Action a) { bool outer = batching; batching = true; try { a(); } finally { batching = outer; } MarkCustom(); }

        /// Ticking an app also ticks the catalog apps it needs (::REQUIRES); unticking never cascades.
        void TickDependencies(AppItem item)
        {
            var selected = new List<string>(); var all = new List<string>();
            foreach (AppItem a in apps) { all.Add(a.Key); if (a.IsSelected) selected.Add(a.Key); }
            var missing = new HashSet<string>(AppDependencies.Missing(item.Key, selected, all, dependencies), StringComparer.OrdinalIgnoreCase);
            if (missing.Count == 0) return;
            var names = new List<string>();
            Batch(delegate { foreach (AppItem a in apps) if (missing.Contains(a.Key) && !a.IsSelected) { a.IsSelected = true; names.Add(a.Name); } });
            if (names.Count > 0) Log("Also ticked " + string.Join(", ", names.ToArray()) + " because " + item.Name + " needs " + (names.Count == 1 ? "it" : "them") + ".");
        }

        // ---------------------------------------------------------------- list
        void LoadList(bool announce)
        {
            ListFile lf; bool external;
            try { lf = ListFile.Parse(Engine.CurrentListText(out external)); }
            catch (Exception ex) { Info("The list couldn't be read", ex.Message); return; }

            foreach (AppItem a in apps) picks[a.Key] = a.IsSelected;
            apps.Clear();
            groups.Clear();
            var byCat = new Dictionary<string, AppGroup>(StringComparer.OrdinalIgnoreCase);
            var extraGroups = new List<string>();
            foreach (string c in Categories.Order) byCat[c] = new AppGroup { Name = c };
            foreach (PackageEntry p in lf.Packages)
            {
                // Apps outside a ::GROUP (added before categories were saved, or by a recipe) are filed by the same guess as search.
                string listed = AppDescriptions.For(Data.KeyFor(p.IsGitHub ? "github" : p.IsWinget ? "winget" : "choco", p.Id));
                string cat = p.Category ?? Categories.Guess(p.Id, p.IsWinget, p.Name, listed);
                var edition = AppOptions.Edition(p.Source, p.Id);
                var item = new AppItem
                {
                    Id = p.Id, Name = edition == null ? p.Name : edition.CatalogName, Edition = edition == null ? null : edition.Label,
                    Parameters = p.Parameters, DefaultOn = p.Enabled, Category = cat, IsWinget = p.IsWinget, IsGitHub = p.IsGitHub,
                    TileBrush = Categories.Tile(cat, 0x2E), TileForeground = Categories.Tile(cat, 0xFF)
                };
                bool pick;
                item.IsSelected = picks.TryGetValue(item.Key, out pick) ? pick : p.Enabled;
                item.Description = AppDescriptions.For(item.Key);
                if (edition != null && string.IsNullOrEmpty(item.Description))
                    item.Description = AppDescriptions.For(Data.KeyFor(item.Source, AppOptions.CanonicalVersionId(item.Source, item.Id)));
                item.Installed = installedKeys.Contains(item.Key);
                item.IsPopular = PopularApps.Contains(item.Key);
                AppGroup g;
                if (!byCat.TryGetValue(cat, out g)) { g = new AppGroup { Name = cat }; byCat[cat] = g; extraGroups.Add(cat); }
                item.Changed = delegate { g.Refresh(); UpdateCount(); if (item.IsSelected && !batching && !applyingProfile) TickDependencies(item); };
                g.Items.Add(item);
                apps.Add(item);
            }
            var order = new List<string>(Categories.Order); order.InsertRange(order.Count - 1, extraGroups);
            // Alphabetical within each category, whichever source (Chocolatey, winget, Store, GitHub) an app comes from.
            foreach (AppGroup g in byCat.Values)
            {
                var sorted = new List<AppItem>(g.Items);
                sorted.Sort(delegate (AppItem a, AppItem b) { return string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase); });
                g.Items.Clear(); foreach (AppItem a in sorted) g.Items.Add(a);
            }
            foreach (string c in order) if (byCat[c].Items.Count > 0) { byCat[c].Expanded = expandedGroups.Contains(c); groups.Add(byCat[c]); }
            BuildRail();

            settingsProfiles.Clear();
            var backupProfiles = BackupCatalog.Load(Engine.CurrentListText(out external));
            // Alphabetical by the app's name, so a long list is easy to scan.
            backupProfiles.Sort(delegate (BackupProfile a, BackupProfile b) { return string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase); });
            foreach (BackupProfile p in backupProfiles)
            {
                var paths = new List<string>(); foreach (BackupRule rule in p.Rules) paths.Add(rule.Root + ":" + rule.Path);
                settingsProfiles.Add(new ProfileItem { Id = p.Id, Name = p.Name, Tooltip = string.Join("\n", paths.ToArray()),
                    SkippedLastBackup = skippedBackupProfiles != null && skippedBackupProfiles.Contains(p.Id) });
            }
            if (Window.IsVisible && Get<FrameworkElement>("PageSettings").Visibility == Visibility.Visible) RefreshSettingsAvailability();

            savedProfiles = lf.Saved;
            dependencies = AppDependencies.Parse(Engine.CurrentListText(out external));
            BuildStarterBanner();
            UpdateStarterBanner();
            applyingProfile = true;
            var box = Get<ComboBox>("ProfileBox");
            object previous = box.SelectedItem;
            box.Items.Clear();
            box.Items.Add("Custom selection");
            foreach (SavedProfile s in savedProfiles) box.Items.Add(s.Name);
            box.SelectedIndex = previous != null && box.Items.Contains(previous) ? box.Items.IndexOf(previous) : 0;
            ApplyFilter();
            UpdateCount();
            applyingProfile = false;
            if (announce) Log(external ? "Loaded this session's list." : "Loaded the built-in list.");
        }

        void ApplyFilter()
        {
            string f = Get<TextBox>("SearchBox").Text.Trim();
            bool any = false;
            // Popular apps: each category shows its popular and ticked apps until "Show more" opens it.
            bool trim = categoryFilter == "popular" && f.Length == 0;
            foreach (AppGroup g in groups)
            {
                bool vis = false; int hidden = 0;
                foreach (AppItem a in g.Items)
                {
                    if (trim)
                    {
                        bool shown = g.Expanded || a.IsPopular || a.IsSelected;
                        if (!shown) hidden++;
                        a.Visibility = shown ? Visibility.Visible : Visibility.Collapsed;
                        continue;
                    }
                    bool m = f.Length == 0 || a.Name.IndexOf(f, StringComparison.OrdinalIgnoreCase) >= 0 || a.Id.IndexOf(f, StringComparison.OrdinalIgnoreCase) >= 0 || a.Category.IndexOf(f, StringComparison.OrdinalIgnoreCase) >= 0 || (a.Description ?? "").IndexOf(f, StringComparison.OrdinalIgnoreCase) >= 0;
                    if (categoryFilter == "selected") m &= a.IsSelected;
                    else if (categoryFilter != "*") m &= string.Equals(a.Category, categoryFilter, StringComparison.OrdinalIgnoreCase);
                    a.Visibility = m ? Visibility.Visible : Visibility.Collapsed;
                    vis |= m;
                }
                if (trim) vis = g.Items.Count > 0;
                g.SetTrim(trim, hidden);
                g.Visibility = vis ? Visibility.Visible : Visibility.Collapsed;
                any |= vis;
            }
            Get<StackPanel>("NoResults").Visibility = any ? Visibility.Collapsed : Visibility.Visible;
            Get<TextBlock>("NoResultsText").Text = categoryFilter == "selected" && f.Length == 0 ? "No apps are selected yet." : "No apps match your search.";
        }

        // ---------------------------------------------------------------- catalog filters and actions
        void BuildRail()
        {
            rail.Clear();
            rail.Add(NewFilter("popular", "Popular apps"));
            rail.Add(NewFilter("*", "All apps"));
            rail.Add(NewFilter("selected", "Selected"));
            foreach (AppGroup g in groups) rail.Add(NewFilter(g.Name, g.Name));
            bool found = false;
            foreach (CategoryFilter c in rail) if (c.Key == categoryFilter) found = true;
            if (!found) categoryFilter = "popular";
            foreach (CategoryFilter c in rail) if (c.Key == categoryFilter)
            {
                c.IsChecked = true;
                Get<ComboBox>("CategoryRail").SelectedItem = c;
            }
            UpdateRailCounts();
        }

        CategoryFilter NewFilter(string key, string name)
        {
            var f = new CategoryFilter { Key = key, Name = name };
            f.Picked = delegate
            {
                filterBeforeSearch = null;
                if (categoryFilter == key) return;
                categoryFilter = key;
                Get<ComboBox>("CategoryRail").SelectedItem = f;
                foreach (CategoryFilter other in rail) if (other != f) other.IsChecked = false;
                ApplyFilter();
                Get<ScrollViewer>("AppScroll").ScrollToTop();
            };
            return f;
        }

        void PickCategory(string key)
        {
            foreach (CategoryFilter c in rail) if (c.Key == key) { c.IsChecked = true; return; }
        }

        void UpdateRailCounts()
        {
            int all = 0;
            foreach (AppItem a in apps) if (a.IsSelected) all++;
            foreach (CategoryFilter c in rail)
            {
                if (c.Key == "*") { c.Count = all + "/" + apps.Count; continue; }
                if (c.Key == "selected") { c.Count = all.ToString(); continue; }
                if (c.Key == "popular") { int popular = 0; foreach (AppItem a in apps) if (a.IsPopular) popular++; c.Count = popular.ToString(); continue; }
                int n = 0, of = 0;
                foreach (AppItem a in apps) if (string.Equals(a.Category, c.Key, StringComparison.OrdinalIgnoreCase)) { of++; if (a.IsSelected) n++; }
                c.Count = n + "/" + of;
            }
        }

        void OpenAppsMenu(Button anchor)
        {
            var menu = new ContextMenu { PlacementTarget = anchor, Placement = PlacementMode.Bottom };
            Action<string, string> add = delegate (string header, string button)
            {
                var item = new MenuItem { Header = header };
                item.Click += delegate { Get<Button>(button).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); };
                menu.Items.Add(item);
            };
            add("Save selection as session profile...", "BtnSaveProfile");
            add("Delete selected profile", "BtnDeleteProfile");
            var export = new MenuItem { Header = "Export setup recipe…", IsEnabled = !running };
            export.Click += delegate { ExportRecipe(); }; menu.Items.Add(export);
            var import = new MenuItem { Header = "Import setup recipe…", IsEnabled = !running };
            import.Click += delegate { ImportRecipe(); }; menu.Items.Add(import);
            var importLink = new MenuItem { Header = "Import setup recipe from link…", IsEnabled = !running };
            importLink.Click += delegate { ImportRecipeFromLink(); }; menu.Items.Add(importLink);
            var compare = new MenuItem { Header = "Compare recipe with this PC…", IsEnabled = !running };
            compare.Click += delegate { CompareRecipeFile(); }; menu.Items.Add(compare);
            menu.Items.Add(new Separator { Background = (Brush)Window.FindResource("Line"), Margin = new Thickness(6, 4, 6, 4) });
            add("Mark the apps installed on this PC", "BtnScan");
            add("Game library drive…", "BtnGameLibrary");
            menu.Items.Add(new Separator { Background = (Brush)Window.FindResource("Line"), Margin = new Thickness(6, 4, 6, 4) });
            var portable = new MenuItem { Header = "Export for winget / Chocolatey…", IsEnabled = !running };
            portable.Click += delegate { ExportPortable(); }; menu.Items.Insert(menu.Items.IndexOf(compare) + 1, portable);
            add("Select every app shown", "BtnAll");
            add("Edit list...", "BtnEditList");
            add("Reset to built-in list", "BtnReload");
            menu.IsOpen = true;
        }

        void OnGroupToggle(object sender, RoutedEventArgs e)
        {
            var b = e.OriginalSource as Button;
            if (b != null && "app-card-options".Equals(b.Tag))
            {
                var app = b.DataContext as AppItem;
                if (app != null) { e.Handled = true; OpenAppOptions(app); }
                return;
            }
            if (b != null && "group-more".Equals(b.Tag))
            {
                var more = b.DataContext as AppGroup;
                if (more == null) return;
                more.Expanded = !more.Expanded;
                if (more.Expanded) expandedGroups.Add(more.Name); else expandedGroups.Remove(more.Name);
                ApplyFilter();
                return;
            }
            if (b == null || !"group-toggle".Equals(b.Tag)) return;
            var g = b.DataContext as AppGroup;
            if (g == null) return;
            bool all = true;
            foreach (AppItem a in g.Items) if (!a.IsSelected) all = false;
            Batch(delegate { foreach (AppItem a in g.Items) a.IsSelected = !all; });
        }

        void OnMenuItem(object sender, RoutedEventArgs e)
        {
            var mi = sender as MenuItem;
            if (mi == null) return;
            var item = mi.DataContext as AppItem;
            if (item == null) return;
            if ("app-options".Equals(mi.Tag)) { e.Handled = true; OpenAppOptions(item); return; }
            if (!"remove-app".Equals(mi.Tag)) return;
            Confirm("Remove " + item.Name + " from this session?", "The app stays installed. Reopening Freshkit restores the built-in list.", "Remove", delegate
            {
                try { ListFile.RemovePackage(item.Source, item.Id); picks.Remove(item.Key); LoadList(false); Log("Removed " + item.Name + " from the list."); }
                catch (Exception ex) { Info("Couldn't update the session list", ex.Message); }
            });
        }

        void UpdateCount()
        {
            int n = 0, detected = 0;
            foreach (AppItem a in apps) if (a.IsSelected) { n++; if (a.Installed) detected++; }
            Get<TextBlock>("SelCount").Text = n + (n == 1 ? " app selected" : " apps selected") + (detected > 0 ? " · " + detected + " already installed" : "");
            UpdateRailCounts();
            int tweaks = debloat == null ? 0 : debloat.PendingFeatures().Count, removals = (debloat == null ? 0 : debloat.SelectedApps().Count) + (oemApps == null ? 0 : SelectedOemApps().Count);
            var extra = new List<string>();
            if (tweaks > 0) extra.Add(tweaks + " Windows tweak" + (tweaks == 1 ? "" : "s"));
            if (debloat != null && debloat.SelectedFeatures().Count > tweaks) extra.Add((debloat.SelectedFeatures().Count - tweaks) + " selected settings already current");
            if (removals > 0) extra.Add(removals + " preinstalled app" + (removals == 1 ? "" : "s") + " to remove");
            if (Engine.KitDriverCount() > 0 && !online) extra.Add("offline kit drivers");
            Get<TextBlock>("SelExtra").Text = extra.Count > 0 ? string.Join(" · ", extra.ToArray()) : "";
            Get<TextBlock>("SelExtra").Visibility = extra.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            bool edge = Get<CheckBox>("ForceEdgeSwitch").IsChecked == true;
            Get<TextBlock>("InstallText").Text = "Review setup";
            if (!running) Get<Button>("BtnInstall").IsEnabled = n > 0 || tweaks + removals > 0 || edge || (manualApps != null && manualApps.Count > 0) ||
                pendingCopySettings || pendingCopyDrivers || pendingCopyStartup || (pendingSteamLibraries != null && pendingSteamLibraries.Count > 0);
            MarkCustom();
        }

        void MarkCustom()
        {
            if (applyingProfile) return;
            var box = Get<ComboBox>("ProfileBox");
            if (box.SelectedIndex != 0) { applyingProfile = true; box.SelectedIndex = 0; applyingProfile = false; }
        }

        string Selection(bool require)
        {
            var ids = new List<string>();
            foreach (AppItem a in apps) if (a.IsSelected) ids.Add(a.Key);
            if (ids.Count == 0) { if (require) Info("Nothing selected", "Pick at least one app first."); return null; }
            return string.Join(",", ids.ToArray());
        }

        string AllKeys()
        {
            var ids = new List<string>();
            foreach (AppItem a in apps) ids.Add(a.Key);
            return string.Join(",", ids.ToArray());
        }

        void EditList() { Host.ShowModal(BuildListEditor()); }

        Window BuildListEditor()
        {
            bool custom;
            var editor = new Window { Title = "Edit session list", Width = 820, Height = 620, WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = Frozen("#171D27"), Foreground = Frozen("#EEF2FA") };
            if (Window.IsVisible || new System.Windows.Interop.WindowInteropHelper(Window).Handle != IntPtr.Zero) editor.Owner = Window;
            editor.Resources.MergedDictionaries.Add(Window.Resources);
            var panel = new DockPanel { Margin = new Thickness(16) };
            var footer = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
            DockPanel.SetDock(footer, Dock.Bottom); panel.Children.Add(footer);
            var apply = new Button { Name = "ListApply", Content = "Apply to this session", Style = StyleOf("Primary"), Padding = new Thickness(16, 8, 16, 8) };
            var cancel = new Button { Content = "Cancel", Style = StyleOf("Secondary"), IsCancel = true, Padding = new Thickness(16, 8, 16, 8), Margin = new Thickness(0, 0, 8, 0) };
            footer.Children.Add(cancel); footer.Children.Add(apply);
            var problem = new TextBlock { Name = "ListProblem", Foreground = (System.Windows.Media.Brush)Window.FindResource("Bad"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 0), Visibility = Visibility.Collapsed };
            DockPanel.SetDock(problem, Dock.Bottom); panel.Children.Add(problem);
            var note = Note("Changes last until Freshkit closes. Built-in backup profiles remain available unless explicitly disabled with NOCONFIG.");
            DockPanel.SetDock(note, Dock.Top); panel.Children.Add(note);
            var text = new TextBox { Name = "ListText", Text = Engine.CurrentListText(out custom), AcceptsReturn = true, AcceptsTab = true, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, FontFamily = new System.Windows.Media.FontFamily("Consolas"), Background = Frozen("#101319"), Foreground = Frozen("#EEF2FA"), Padding = new Thickness(10) };
            panel.Children.Add(text); editor.Content = panel;
            cancel.Click += delegate { editor.Close(); };
            apply.Click += delegate
            {
                try { ListFile.Parse(text.Text); BackupCatalog.Load(text.Text); Engine.SessionList = text.Text; editor.Close(); LoadList(true); }
                catch (Exception ex) { problem.Text = "Check the list: " + ex.Message; problem.Visibility = Visibility.Visible; }
            };
            return editor;
        }

        // ---------------------------------------------------------------- profiles
        void ApplyProfileIndex(int index)
        {
            if (index <= 0) return;
            applyingProfile = true;
            try
            {
                SavedProfile p = savedProfiles[index - 1];
                var set = new HashSet<string>(p.Apps, StringComparer.OrdinalIgnoreCase);
                foreach (AppItem a in apps) a.IsSelected = set.Contains(a.Key);
                if (debloat != null) { if (p.HasTweaks) debloat.ApplyFeatures(p.Tweaks); if (p.HasRemove) debloat.ApplyApps(p.Remove); RefreshTweakCounts(); }
                int missing = 0;
                foreach (string k in p.Apps) { bool found = false; foreach (AppItem a in apps) if (string.Equals(a.Key, k, StringComparison.OrdinalIgnoreCase)) found = true; if (!found) missing++; }
                Log("Applied profile " + p.Name + ": " + p.Apps.Count + " apps" + (p.HasTweaks || p.HasRemove ? ", " + p.Tweaks.Count + " tweaks, " + p.Remove.Count + " app removals" : " (Windows tweaks unchanged)") + (missing > 0 ? " (" + missing + " apps no longer in the list)" : "") + ".");
            }
            finally { UpdateCount(); applyingProfile = false; }
        }

        void PromptProfileName(Action after)
        {
            var box = new TextBox { Style = StyleOf("Input"), Tag = "Profile name, e.g. Gaming PC" };
            int sel = Get<ComboBox>("ProfileBox").SelectedIndex;
            if (sel >= 1 && sel - 1 < savedProfiles.Count) box.Text = savedProfiles[sel - 1].Name;
            int nTweaks = debloat == null ? 0 : debloat.SelectedFeatures().Count, nRemove = debloat == null ? 0 : debloat.SelectedApps().Count, nApps = 0;
            foreach (AppItem a in apps) if (a.IsSelected) nApps++;
            ShowDialog("Save session profile", "Remembers " + nApps + " apps, " + nTweaks + " tweaks and " + nRemove + " app removals until Freshkit closes. Reopening restores the built-in list.", "Save", "Cancel", delegate
            {
                string name = box.Text.Trim();
                if (name.Length == 0) { Info("Name needed", "Give the profile a name."); return; }
                var p = new SavedProfile { Name = name };
                foreach (AppItem a in apps) if (a.IsSelected) p.Apps.Add(a.Key);
                if (debloat != null) { p.Tweaks = debloat.SelectedFeatures(); p.Remove = debloat.SelectedApps(); }
                try
                {
                    ListFile.SaveProfile(p);
                    LoadList(false);
                    var cb = Get<ComboBox>("ProfileBox");
                    applyingProfile = true;
                    for (int i = 1; i < cb.Items.Count; i++) if (string.Equals(cb.Items[i] as string, p.Name, StringComparison.OrdinalIgnoreCase)) cb.SelectedIndex = i;
                    applyingProfile = false;
                    Log("Saved profile " + p.Name + ".");
                    if (after != null) after();
                }
                catch (Exception ex) { Info("Couldn't save the session profile", ex.Message); }
            }, box);
            box.Focus();
        }

        // ---------------------------------------------------------------- search & add
        void OpenSearch()
        {
            Get<Grid>("SearchSheet").Visibility = Visibility.Visible;
            UpdateModalSurfaces();
            if (searchResults.Count == 0) SetSearchState("Search for an app", "Enter a name or package ID above. Add results to your selection for this session.", false, false);
            Get<TextBlock>("SheetStatus").Text = "Search all sources. Adding an app selects it for setup; it does not install it.";
            Get<TextBox>("SheetQuery").Focus();
        }

        void CloseSearch()
        {
            if (searchCancellation != null) searchCancellation.Cancel();
            searchRequest++;
            searchResults.Clear();
            Get<Button>("BtnSheetSearch").IsEnabled = true;
            Get<ProgressBar>("SearchBusy").Visibility = Visibility.Collapsed;
            Get<Grid>("SearchSheet").Visibility = Visibility.Collapsed;
            UpdateModalSurfaces();
            Get<Button>("BtnAddApps").Focus();
        }

        void SetSearchState(string title, string detail, bool busy, bool retry)
        {
            Get<StackPanel>("SearchState").Visibility = Visibility.Visible;
            Get<TextBlock>("SearchStateTitle").Text = title;
            Get<TextBlock>("SearchStateDetail").Text = detail;
            Get<ProgressBar>("SearchBusy").Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
            Get<Button>("BtnSearchRetry").Visibility = retry ? Visibility.Visible : Visibility.Collapsed;
            Get<TextBlock>("SearchStateGlyph").Text = retry ? "\uE783" : "\uE721";
        }

        static string SourceName(string source)
        {
            return source == "all" ? "Chocolatey, winget, the Microsoft Store and GitHub" : new SearchResult { Source = source }.SourceLabel;
        }

        int BeginSearch(string query, string source)
        {
            if (searchCancellation != null) searchCancellation.Cancel();
            searchCancellation = new CancellationTokenSource();
            int request = ++searchRequest;
            searchResults.Clear();
            Get<Button>("BtnSheetSearch").IsEnabled = true;
            SetSearchState("Searching " + SourceName(source), "Looking for \"" + query + "\"…", true, false);
            Get<TextBlock>("SheetStatus").Text = "Searching for \"" + query + "\". Press Enter to search again.";
            return request;
        }

        void CompleteSearch(int request, string query, string source, List<SearchResult> results, string error, string notes)
        {
            if (request != searchRequest || Get<Grid>("SearchSheet").Visibility != Visibility.Visible) return;
            Get<Button>("BtnSheetSearch").IsEnabled = true;
            Get<ProgressBar>("SearchBusy").Visibility = Visibility.Collapsed;
            if (error != null)
            {
                SetSearchState("Couldn't search " + SourceName(source), error, false, true);
                Get<TextBlock>("SheetStatus").Text = "Check your connection and try again.";
                return;
            }
            var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            searchResults.Clear();
            foreach (AppItem a in apps) known.Add(a.Key);
            foreach (SearchResult r in results) { r.Added = known.Contains(r.Key); searchResults.Add(r); }
            if (results.Count == 0) SetSearchState(string.IsNullOrEmpty(notes) ? "No apps found" : "Search incomplete", string.IsNullOrEmpty(notes) ? "No results for \"" + query + "\". Try a shorter name, a package ID or a GitHub owner/repo." : notes, false, !string.IsNullOrEmpty(notes));
            else Get<StackPanel>("SearchState").Visibility = Visibility.Collapsed;
            Get<TextBlock>("SheetStatus").Text = results.Count + " app" + (results.Count == 1 ? "" : "s") + " for \"" + query + "\", each from the source with its newest release. " +
                (string.IsNullOrEmpty(notes) ? "Added apps are selected on the Apps page." : notes);
        }

        void DoSearch()
        {
            string q = Get<TextBox>("SheetQuery").Text.Trim();
            if (q.Length < 2)
            {
                if (searchCancellation != null) searchCancellation.Cancel();
                searchRequest++; searchResults.Clear();
                Get<Button>("BtnSheetSearch").IsEnabled = true;
                SetSearchState("Keep typing", "Enter at least two characters to search for an app.", false, false);
                Get<TextBlock>("SheetStatus").Text = "Search by app name or package ID.";
                return;
            }
            const string source = "all";
            int request = BeginSearch(q, source);
            var cancellation = searchCancellation;
            new Thread(delegate ()
            {
                try
                {
                    Sources.SearchAll(q, cancellation.Token, delegate(List<SearchResult> results, string notes, bool final)
                    {
                        Ui(delegate { PublishSearch(request, q, results, notes, final); });
                    });
                }
                catch (OperationCanceledException) { }
                catch (Exception ex) { Ui(delegate { CompleteSearch(request, q, source, null, ex.Message, ""); }); }
            }) { IsBackground = true }.Start();
        }

        void PublishSearch(int request, string query, List<SearchResult> results, string notes, bool final)
        {
            if (request != searchRequest || Get<Grid>("SearchSheet").Visibility != Visibility.Visible) return;
            CompleteSearch(request, query, "all", results, null, notes);
            if (!final)
            {
                if (results.Count == 0) SetSearchState("Searching all sources", "Waiting for the remaining sources…", true, false);
                Get<TextBlock>("SheetStatus").Text = results.Count + " results so far. Searching remaining sources… " + notes;
            }
        }

        void OnAddResult(object sender, RoutedEventArgs e)
        {
            var b = e.OriginalSource as Button;
            if (b != null && "link-installed".Equals(b.Tag))
            {
                var candidate = b.DataContext as SearchResult;
                if (candidate == null || candidate.InstalledMatch == null || candidate.InstalledMatch.Record == null) return;
                var record = candidate.InstalledMatch.Record;
                Confirm("Link this installed app?", "Confirm that " + record.Name + " v" + record.Version + " (publisher: " + (record.Publisher ?? "unknown") + ") is the app from github.com/" + candidate.Id + ". Freshkit will remember this association on this PC and use it for update checks.", "Link app", delegate
                {
                    try { InstalledSnapshot.Link(record, candidate.Id); DoSearch(); }
                    catch (Exception ex) { Info("Couldn't link the app", ex.Message); }
                });
                return;
            }
            if (b != null && "open-homepage".Equals(b.Tag))
            {
                var site = b.DataContext as SearchResult;
                Uri url;
                if (site != null && Uri.TryCreate(site.Homepage, UriKind.Absolute, out url) && url.Scheme == Uri.UriSchemeHttps)
                    try { Host.Open(url.AbsoluteUri); }
                    catch (Exception ex) { Get<TextBlock>("SheetStatus").Text = "Couldn't open the website: " + ex.Message; }
                return;
            }
            if (b == null || !"add-result".Equals(b.Tag)) return;
            var r = b.DataContext as SearchResult;
            if (r == null || r.Added) return;
            try
            {
                AppDescriptions.Remember(r.Key, r.Summary);
                ListFile.AddPackage(r.Source, r.Id, r.Name, Categories.Guess(r.Id, r.Source == "winget" || r.Source == "store", r.Name, r.Summary));
                r.Added = true;
                picks[r.Key] = true;
                LoadList(false);
                Log("Added " + r.Name + " to this session's list.");
            }
            catch (Exception ex) { Get<TextBlock>("SheetStatus").Text = "Couldn't add it: " + ex.Message; }
        }

        // ---------------------------------------------------------------- pick sheet
        void ShowPick(string title, string text, IEnumerable<PickItem> items, string ok, Action<List<PickItem>> onOk)
        {
            pickItems.Clear();
            foreach (PickItem p in items) pickItems.Add(p);
            Get<TextBlock>("PickTitle").Text = title;
            Get<TextBlock>("PickText").Text = text;
            Get<Button>("PickOk").Content = ok;
            pickOk = onOk;
            Get<Grid>("PickSheet").Visibility = Visibility.Visible;
        }

        // ---------------------------------------------------------------- copy this PC
        bool scanBusy, scanShowDialog;

        void ScanThisPc() { ScanInstalled(true); }

        /// Read-only inventory. The quiet scan on start only marks installed apps; Scan this PC also offers the copy dialog.
        void ScanInstalled(bool interactive)
        {
            if (interactive) { scanShowDialog = true; SetStatus("Scanning installed apps (Chocolatey, winget, Windows)...", DotBusy); }
            Get<TextBlock>("ScanSummary").Text = interactive ? "Scanning this PC..." : "Checking installed apps...";
            if (scanBusy) return;
            scanBusy = true;
            new Thread(delegate ()
            {
                Dictionary<string, string> choco = null; List<InstalledApp> winget = null; List<string> programs = null; string error = null;
                try { choco = Sources.ChocoInstalled(); } catch (Exception ex) { error = "Chocolatey: " + ex.Message; choco = new Dictionary<string, string>(); }
                try { winget = Sources.WingetInstalled(); } catch (Exception ex) { error = "winget: " + ex.Message; winget = new List<InstalledApp>(); }
                try { programs = Sources.RegistryProgramNames(); } catch { programs = new List<string>(); }
                var snapshot = InstalledSnapshot.Capture();
                Ui(delegate { ScanDone(choco, winget, programs, error, snapshot); });
            }) { IsBackground = true }.Start();
        }

        void ScanDone(Dictionary<string, string> choco, List<InstalledApp> winget, List<string> programs, string error, InstalledSnapshot snapshot)
        {
            scanBusy = false;
            bool interactive = scanShowDialog; scanShowDialog = false;
            var normalized = new HashSet<string>();
            foreach (string p in programs) normalized.Add(Data.Norm(p));
            foreach (InstalledApp w in winget) normalized.Add(Data.Norm(w.Name));
            var wingetIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (InstalledApp w in winget) wingetIds.Add(w.Id);

            installedKeys.Clear();
            foreach (string id in wingetIds) installedKeys.Add(Data.KeyFor("winget", id));
            foreach (string id in choco.Keys) installedKeys.Add(Data.KeyFor("choco", id));
            int hit = 0;
            foreach (AppItem a in apps)
            {
                bool inst = a.IsGitHub ? snapshot.Resolve("github", a.Id, a.Name).Confirmed : a.IsWinget ? wingetIds.Contains(a.Id) : choco.ContainsKey(a.Id);
                if (!inst && a.Edition != null) inst = snapshot.Resolve(a.Source, a.Id, "").Confirmed;
                if (!inst && !a.IsGitHub && a.Edition == null && !"Runtimes".Equals(a.Category)) inst = Sources.NameMatches(a.Name, a.Id, normalized);
                a.Installed = inst;
                if (inst) { installedKeys.Add(a.Key); hit++; }
            }
            Get<TextBlock>("ScanSummary").Text = hit + " of " + apps.Count + " listed apps are installed here";
            UpdateCount();
            if (!interactive) { if (error != null) Log("Installed-app check incomplete: " + error); return; }

            // winget packages on this PC that aren't in the list yet
            var listNames = new HashSet<string>();
            foreach (AppItem a in apps) { listNames.Add(Data.Norm(a.Name)); if (a.IsWinget) listNames.Add(a.Id.ToLowerInvariant()); }
            var others = new List<PickItem>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (InstalledApp w in winget)
            {
                if (w.Id.Length == 0 || !seen.Add(w.Id) || listNames.Contains(w.Id.ToLowerInvariant())) continue;
                string n = Data.Norm(w.Name);
                bool known = false;
                foreach (AppItem a in apps) { string an = Data.Norm(a.Name); if (n.Length >= 4 && (n == an || (an.Length >= 5 && n.StartsWith(an)) || (n.Length >= 5 && an.StartsWith(n)))) { known = true; break; } }
                if (known) continue;
                bool systemish = System.Text.RegularExpressions.Regex.IsMatch(w.Id, @"^(Microsoft\.(VCRedist|DotNet|WindowsAppRuntime|EdgeWebView2|AppInstaller|UI\.Xaml|VCLibs|Edge$|Teams|OneDrive)|Nvidia\.|AMD\.|Intel\.|Realtek\.|Dell\.|HP\.|Lenovo\.|ASUS\.)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                others.Add(new PickItem { Name = w.Name, Detail = w.Id + (w.Version.Length > 0 ? "  ·  v" + w.Version : "") + (systemish ? "  ·  system/driver component" : ""), Tag = w, IsSelected = !systemish });
            }
            others.Sort((x, y) => string.Compare(x.Name, y.Name, StringComparison.OrdinalIgnoreCase));
            SetStatus("Scan complete: " + hit + " of " + apps.Count + " listed apps installed, " + others.Count + " other winget apps found.", DotOk);
            if (error != null) Log("Scan note: " + error);

            var selectInstalled = Switch("Select only the apps that are installed on this PC (" + hit + ")", true);
            var reviewOthers = Switch("Review the " + others.Count + " other apps found and add them to the list", others.Count > 0);
            reviewOthers.IsEnabled = others.Count > 0;
            ShowDialog("Copy this PC",
                hit + " of your " + apps.Count + " listed apps are installed here (marked \"installed\"). Turn that into a profile you can install on the next PC.",
                "Continue", "Close", delegate
                {
                    if (selectInstalled.IsChecked == true) Batch(delegate { foreach (AppItem a in apps) a.IsSelected = a.Installed; });
                    if (reviewOthers.IsChecked == true && others.Count > 0)
                        ShowPick("Add apps found on this PC", "These winget apps are installed here but aren't in your list. The ticked ones are added (as winget apps) and selected.", others, "Add to list", delegate (List<PickItem> chosen)
                        {
                            int added = 0;
                            foreach (PickItem p in chosen)
                            {
                                var w = (InstalledApp)p.Tag;
                                if (!System.Text.RegularExpressions.Regex.IsMatch(w.Id, @"\A[A-Za-z0-9][A-Za-z0-9.+_-]*\z")) continue;
                                try { if (ListFile.AddPackage("winget", w.Id, w.Name, Categories.Guess(w.Id, true, w.Name, null))) added++; picks["winget:" + w.Id] = true; installedKeys.Add("winget:" + w.Id); }
                                catch (Exception ex) { Log("Couldn't add " + w.Id + ": " + ex.Message); break; }
                            }
                            LoadList(false);
                            Log("Added " + added + " apps from this PC to the list.");
                            OfferProfileSave();
                        });
                    else OfferProfileSave();
                }, selectInstalled, reviewOthers);
        }

        void OfferProfileSave()
        {
            Confirm("Save this selection as a session profile?", "You can reuse it while Freshkit stays open. Closing Freshkit discards session profiles.", "Save profile", delegate { PromptProfileName(null); });
        }

        // ---------------------------------------------------------------- install plan
        string RestoreCandidate()
        {
            try
            {
                string typed = Get<TextBox>("ArchiveBox").Text.Trim().Trim('"');
                if (typed.Length > 0 && File.Exists(typed)) return typed;
                FileInfo newest = null;
                foreach (FileInfo f in new DirectoryInfo(Engine.ExeDir).GetFiles("settings-backup-*.zip"))
                    if (!f.Name.Contains("preview") && (newest == null || f.LastWriteTimeUtc > newest.LastWriteTimeUtc)) newest = f;
                return newest == null ? null : newest.FullName;
            }
            catch { return null; }
        }

    }
}
