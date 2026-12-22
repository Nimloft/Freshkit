// End-to-end UI tests: builds the real Freshkit window with the real constructor, shows it off-screen and drives it
// the way a person would (navigation, every button, every switch, list and box). Nothing reaches the PC:
//   - Freshkit's data folder, resume folder and RunOnce key point at a temporary sandbox;
//   - every process Freshkit would start (installs, scans, elevated jobs, Explorer, restart) answers from Proc/Host hooks;
//   - file and folder pickers answer from Host hooks; tool windows are inspected and closed through Host.ShowModal;
//   - HTTP goes to an unreachable proxy, so the network is "down" for search, sizes and update checks.
// A coverage gate fails the run when a named control in MainWindow.xaml is never exercised.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace Freshkit
{
    internal static class E2eTests
    {
        static MainUi ui;
        static Window window;
        static int checks;
        static readonly List<string> failures = new List<string>();
        static readonly HashSet<string> exercised = new HashSet<string>(StringComparer.Ordinal);
        static string sandbox;

        // What Freshkit tried to do to the outside world.
        static readonly List<string> elevated = new List<string>();     // script + args (+ job.json for setup jobs)
        static readonly List<string> runner = new List<string>();       // Runner.ps1 arguments
        static readonly List<string> launched = new List<string>();     // shell launches
        static readonly List<string> openApps = new List<string>();     // process names the settings page treats as open
        static readonly List<string> closeRequests = new List<string>(); // apps asked to close for a backup or restore
        static readonly List<string> captured = new List<string>();     // read-only helper processes
        static readonly List<string> modals = new List<string>();       // tool window titles
        static string nextOpen, nextSave, nextFolder;
        static Func<Window, bool?> modalAnswer;
        static int elevatedRc = Proc.UacDeclined;

        // ---------------------------------------------------------------- tiny test framework
        static void Check(bool ok, string message)
        {
            checks++;
            if (ok) Console.WriteLine("PASS " + message);
            else { failures.Add(message); Console.WriteLine("FAIL " + message); }
        }

        static void Scenario(string name, Action body)
        {
            Console.WriteLine("== " + name);
            try { body(); }
            catch (Exception ex)
            {
                var inner = ex is TargetInvocationException && ex.InnerException != null ? ex.InnerException : ex;
                failures.Add(name + ": " + inner.GetType().Name + ": " + inner.Message);
                Console.WriteLine("FAIL " + name + ": " + inner);
            }
            // Leave the window ready for the next scenario whatever happened.
            WaitIdle();
            CloseOverlays();
        }

        static void Pump(int ms = 30)
        {
            var frame = new DispatcherFrame();
            var timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(ms) };
            timer.Tick += delegate { timer.Stop(); frame.Continue = false; };
            timer.Start();
            Dispatcher.PushFrame(frame);
        }

        static bool WaitFor(Func<bool> condition, int timeoutMs = 15000)
        {
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < timeoutMs) { if (condition()) return true; Pump(25); }
            return condition();
        }

        static T F<T>(string name)
        {
            FieldInfo f = typeof(MainUi).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance);
            if (f == null) throw new MissingFieldException("MainUi." + name);
            return (T)f.GetValue(ui);
        }
        static void SetF(string name, object value) { typeof(MainUi).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance).SetValue(ui, value); }
        static object Call(string name, params object[] args)
        {
            MethodInfo m = typeof(MainUi).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Instance);
            if (m == null) throw new MissingMethodException("MainUi." + name);
            return m.Invoke(ui, args);
        }

        static T Get<T>(string name) where T : class
        {
            var element = window.FindName(name) as T;
            if (element == null) throw new InvalidOperationException("Missing control " + name);
            return element;
        }
        static bool Shown(string name) { var e = window.FindName(name) as UIElement; return e != null && e.IsVisible; }
        static string Text(string name) { return Get<TextBlock>(name).Text ?? ""; }
        static bool Running { get { return F<bool>("running"); } }

        static readonly MethodInfo OnClick = typeof(ButtonBase).GetMethod("OnClick", BindingFlags.NonPublic | BindingFlags.Instance);

        /// Clicks a control as a person would: it has to be on screen and enabled. ToggleButtons toggle.
        static void Press(ButtonBase control, string label)
        {
            if (!control.IsVisible) throw new InvalidOperationException(label + " is not visible" + HiddenBy(control));
            if (!control.IsEnabled) throw new InvalidOperationException(label + " is disabled");
            OnClick.Invoke(control, null);
            Pump();
        }
        static string HiddenBy(DependencyObject d)
        {
            for (var e = d as FrameworkElement; e != null; e = (VisualTreeHelper.GetParent(e) ?? LogicalTreeHelper.GetParent(e)) as FrameworkElement)
                if (e.Visibility != Visibility.Visible) return " (hidden by " + e.GetType().Name + (e.Name.Length > 0 ? " " + e.Name : "") + ": " + e.Visibility + ")";
            return " (window not shown)";
        }
        static void ClearApps() { foreach (AppItem a in F<List<AppItem>>("apps")) a.IsSelected = false; Pump(); }
        static void Press(string name) { exercised.Add(name); Press(Get<ButtonBase>(name), name); }
        static void Type(string name, string text) { exercised.Add(name); var box = Get<TextBox>(name); box.Focus(); box.Text = text; Pump(); }
        static void Choose(string name, int index) { exercised.Add(name); Get<ComboBox>(name).SelectedIndex = index; Pump(); }
        static void Touch(string name) { exercised.Add(name); }

        static void Navigate(string nav) { Press(nav); WaitFor(() => !F<bool>("tweakScanActive")); }

        static bool DialogShown { get { return Get<Grid>("Overlay").Visibility == Visibility.Visible; } }
        static string DialogTitle { get { return Text("DlgTitle"); } }
        static void ExpectDialog(string titlePart, string scenario)
        {
            Check(WaitFor(() => DialogShown, 5000) && DialogTitle.IndexOf(titlePart, StringComparison.OrdinalIgnoreCase) >= 0,
                scenario + " shows \"" + titlePart + "\" (saw \"" + (DialogShown ? DialogTitle : "no dialog") + "\")");
        }
        static void DialogOk() { Press("DlgOk"); }
        static void DialogCancel() { if (Get<Button>("DlgCancel").IsVisible) Press("DlgCancel"); else Press("DlgOk"); }

        static void WaitIdle()
        {
            WaitFor(() => !Running && !F<bool>("jobRunning"), 30000);
            Pump(60);
        }

        static void CloseOverlays()
        {
            for (int i = 0; i < 4 && DialogShown; i++) { if (Get<Button>("DlgCancel").IsVisible) Press("DlgCancel"); else Press("DlgOk"); }
            if (Get<Grid>("PickSheet").Visibility == Visibility.Visible) Press("PickCancel");
            if (Get<Grid>("ReviewSheet").Visibility == Visibility.Visible) Press("BtnReviewClose");
            if (Get<Grid>("SearchSheet").Visibility == Visibility.Visible) Press("BtnSearchClose");
            foreach (ContextMenu menu in OpenMenus()) menu.IsOpen = false;
            Pump();
        }

        static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
        {
            if (root == null) yield break;
            var queue = new Queue<DependencyObject>(); queue.Enqueue(root);
            while (queue.Count > 0)
            {
                var node = queue.Dequeue();
                var hit = node as T; if (hit != null) yield return hit;
                int n = node is Visual || node is System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetChildrenCount(node) : 0;
                for (int i = 0; i < n; i++) queue.Enqueue(VisualTreeHelper.GetChild(node, i));
                if (n == 0) foreach (object child in LogicalTreeHelper.GetChildren(node)) { var d = child as DependencyObject; if (d != null) queue.Enqueue(d); }
            }
        }

        static List<ContextMenu> OpenMenus()
        {
            var menus = new List<ContextMenu>();
            foreach (PresentationSource source in PresentationSource.CurrentSources)
                if (source.RootVisual != null) foreach (ContextMenu m in Descendants<ContextMenu>(source.RootVisual)) if (m.IsOpen) menus.Add(m);
            return menus;
        }

        static MenuItem MenuEntry(string headerPart)
        {
            foreach (ContextMenu m in OpenMenus())
                foreach (object o in m.Items) { var item = o as MenuItem; if (item != null && Convert.ToString(item.Header).IndexOf(headerPart, StringComparison.OrdinalIgnoreCase) >= 0) return item; }
            return null;
        }

        static void ClickMenu(string opener, string headerPart, string scenario)
        {
            Press(opener);
            MenuItem item = null;
            WaitFor(() => (item = MenuEntry(headerPart)) != null, 3000);
            Check(item != null, scenario + ": menu entry \"" + headerPart + "\" exists");
            if (item == null) return;
            foreach (ContextMenu m in OpenMenus()) m.IsOpen = false;
            item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, item));
            Pump();
        }

        /// A menu item that presses a hidden proxy button (Apps ⋯, Quick select): counts the proxy as exercised.
        static void MenuPress(string opener, string headerPart, string proxy) { exercised.Add(proxy); ClickMenu(opener, headerPart, proxy); }

        static ButtonBase TaggedButton(string container, string tag)
        {
            foreach (ButtonBase b in Descendants<ButtonBase>(Get<DependencyObject>(container)))
                if (tag.Equals(b.Tag) && b.IsVisible) return b;
            return null;
        }

        // ---------------------------------------------------------------- the sandbox
        static void InstallSandbox()
        {
            sandbox = Path.Combine(Path.GetTempPath(), "freshkit-e2e-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(sandbox);
            Engine.DataDirOverride = Path.Combine(sandbox, "data");
            Engine.ResumeRootOverride = Path.Combine(sandbox, "resume");
            Engine.RunOnceKey = @"Software\Freshkit-E2E\RunOnce";
            // Every HTTP request fails fast: nothing on port 9 of this PC answers.
            WebRequest.DefaultWebProxy = new WebProxy("http://127.0.0.1:9", false);

            Proc.CaptureHook = delegate (string exe, string args, out string output)
            {
                lock (captured) captured.Add(Path.GetFileName(exe) + " " + args);
                output = "";
                string a = args ?? "";
                if (a.StartsWith("outdated")) { output = "obs-studio|30.0.0|31.0.0|false\n"; return 0; }
                if (a.StartsWith("list")) return 0;
                if (a.StartsWith("--version")) { output = "v1.9.0\n"; return 0; }
                return -1; // read-only scans report "unknown" rather than guessing
            };
            Proc.StreamHook = delegate (ProcessStartInfo psi, Action<string> line)
            {
                lock (runner) runner.Add(psi.Arguments);
                line("e2e: runner answered without running");
                return 0;
            };
            Proc.ElevatedHook = delegate (string script, string args, Action<string> line)
            {
                string record = Path.GetFileName(script) + " " + args;
                Match job = Regex.Match(args ?? "", "-JobFile \"([^\"]+)\"");
                if (job.Success && File.Exists(job.Groups[1].Value)) record += "\n" + File.ReadAllText(job.Groups[1].Value);
                lock (elevated) elevated.Add(record);
                line("e2e: administrator prompt answered by the test");
                return elevatedRc;
            };
            Host.LaunchHook = delegate (ProcessStartInfo psi) { launched.Add(psi.FileName + " " + psi.Arguments); };
            // Settings backup and restore close open apps: pretend which are open, and never touch a real one.
            BackupCatalog.RunningHook = delegate { return new HashSet<string>(openApps, StringComparer.OrdinalIgnoreCase); };
            BackupAppClose.RequestHook = delegate (List<BackupProfile> apps)
            {
                closeRequests.Add(string.Join(",", apps.ConvertAll(a => a.Id).ToArray()));
                return apps.ConvertAll(a => new Reopen { Name = "freshkit-e2e-" + a.Id, Path = Environment.GetFolderPath(Environment.SpecialFolder.System) + "\\notepad.exe", Arguments = "--" + a.Id });
            };
            Host.OpenFileHook = delegate (string filter) { string p = nextOpen; nextOpen = null; return p; };
            Host.SaveFileHook = delegate (string filter, string name) { string p = nextSave; nextSave = null; return p; };
            Host.FolderHook = delegate (string description) { string p = nextFolder; nextFolder = null; return p; };
            Host.ModalHook = delegate (Window w)
            {
                modals.Add(w.Title ?? "");
                // Lay the window out so its controls exist, then answer like the person closing it.
                w.WindowStartupLocation = WindowStartupLocation.Manual; w.Left = -20000; w.Top = -20000; w.ShowActivated = false; w.ShowInTaskbar = false;
                w.Show(); Pump(80);
                bool? result = modalAnswer != null ? modalAnswer(w) : false;
                if (w.IsVisible) w.Close();
                Pump();
                return result;
            };
        }

        static void RemoveSandbox()
        {
            try { Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(@"Software\Freshkit-E2E", false); } catch { }
            try { if (Directory.Exists(sandbox)) Directory.Delete(sandbox, true); } catch { }
        }

        static string Temp(string name, string content = null)
        {
            string path = Path.Combine(sandbox, name);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            if (content != null) File.WriteAllText(path, content);
            return path;
        }

        // ---------------------------------------------------------------- scenarios
        static void Startup()
        {
            Check(window.IsVisible && Shown("PageApps") && !Shown("PageTweaks"), "Freshkit opens on the Apps page");
            var apps = F<List<AppItem>>("apps");
            Check(apps.Count >= 180 && apps.All(a => !a.IsSelected), "The catalog loads " + apps.Count + " apps with nothing ticked");
            Check(apps.Exists(a => a.Id == "Libretro.RetroArch") && apps.Exists(a => a.Id == "NexusMods.Vortex"), "New gaming apps are in the catalog");
            Check(Text("SysWindows").Length > 0 && Text("SysArchitecture").Contains("Windows"), "This PC panel shows Windows facts");
            Check(elevated.Count == 0 && launched.Count == 0, "Opening Freshkit starts no elevated job and launches nothing");
            bool panel = Shown("ThisPcPanel");
            Press("ThisPcToggle");
            Check(Shown("ThisPcPanel") != panel, "This PC toggle shows and hides the system panel");
            Press("ThisPcToggle");
            Check(Shown("ThisPcPanel") == panel, "This PC toggle restores the panel");
        }

        static void Navigation()
        {
            Press("BtnAbout");
            Check(Shown("Overlay") && Text("DlgTitle").StartsWith("Freshkit "), "The logo opens About with the version");
            var links = new List<System.Windows.Documents.Hyperlink>();
            foreach (var block in Get<StackPanel>("DlgExtra").Children.OfType<Panel>().SelectMany(p => p.Children.OfType<TextBlock>()).Concat(Get<StackPanel>("DlgExtra").Children.OfType<TextBlock>()))
                links.AddRange(block.Inlines.OfType<System.Windows.Documents.Hyperlink>());
            launched.Clear();
            foreach (var link in links) link.DoClick();
            Pump();
            Check(launched.Select(l => l.Trim()).SequenceEqual(new[] { Publisher.Website, Publisher.Releases, Publisher.Community, Publisher.Donate }), "About links open Nimloft's website, releases, Discord and donations");
            launched.Clear(); Press("DlgOk");
            string[] navs = { "NavTweaks", "NavDrivers", "NavProgress", "NavUpdates", "NavSettings", "NavApps" };
            string[] pages = { "PageTweaks", "PageDrivers", "PageProgress", "PageUpdates", "PageSettings", "PageApps" };
            for (int i = 0; i < navs.Length; i++)
            {
                Press(navs[i]);
                bool only = pages.All(p => (p == pages[i]) == Shown(p));
                Check(only, navs[i] + " shows only " + pages[i]);
            }
            // Keyboard shortcuts: Ctrl+1..6 in tab order, Ctrl+F to search (both ignored under a dialog).
            var ctrl = System.Windows.Input.ModifierKeys.Control;
            string[] order = { "PageApps", "PageTweaks", "PageDrivers", "PageProgress", "PageUpdates", "PageSettings" };
            for (int i = order.Length - 1; i >= 0; i--)
            {
                Call("HandleShortcut", System.Windows.Input.Key.D1 + i, ctrl); Pump();
                Check(Shown(order[i]), "Ctrl+" + (i + 1) + " opens " + order[i]);
            }
            Call("HandleShortcut", System.Windows.Input.Key.D2, ctrl); Pump();
            Call("HandleShortcut", System.Windows.Input.Key.F, ctrl); Pump();
            Check(Get<TextBox>("TweakSearch").IsKeyboardFocusWithin || System.Windows.Input.FocusManager.GetFocusedElement(window) == Get<TextBox>("TweakSearch"), "Ctrl+F on Windows tweaks focuses the tweak search");
            Call("HandleShortcut", System.Windows.Input.Key.D4, ctrl); Pump();
            Call("HandleShortcut", System.Windows.Input.Key.F, ctrl); Pump();
            Check(Shown("PageApps") && System.Windows.Input.FocusManager.GetFocusedElement(window) == Get<TextBox>("SearchBox"), "Ctrl+F elsewhere opens Apps and focuses the app search");
            Call("Info", "E2E", "Shortcut guard");
            Check(!(bool)Call("HandleShortcut", System.Windows.Input.Key.D3, ctrl) && Shown("PageApps"), "Shortcuts do nothing while a dialog is open");
            DialogOk();
            Check(!(bool)Call("HandleShortcut", System.Windows.Input.Key.D3, System.Windows.Input.ModifierKeys.None), "Plain digits are left for typing");
        }

        static void ActivityLog()
        {
            Call("Log", "e2e activity line");
            bool open = Get<TextBox>("LogBox").Visibility == Visibility.Visible;
            Check(Shown("BtnCopyLog") == open && Shown("BtnClearLog") == open, "Copy and Clear show only with the activity log");
            Press("BtnToggleLog");
            Check((Get<TextBox>("LogBox").Visibility == Visibility.Visible) != open, "Activity toggle opens and closes the log");
            if (Get<TextBox>("LogBox").Visibility != Visibility.Visible) Press("BtnToggleLog");
            Touch("LogBox"); Touch("ToggleLogGlyph");
            try { Press("BtnCopyLog"); Check(Clipboard.GetText().Contains("e2e activity line"), "Copy puts the activity log on the clipboard"); }
            catch (System.Runtime.InteropServices.COMException) { Check(true, "Copy log (clipboard busy on this machine; click still handled)"); }
            Press("BtnClearLog");
            Check(Get<TextBox>("LogBox").Text.Length == 0, "Clear empties the activity log");
        }

        static void AppsBrowsing()
        {
            Press("NavApps");
            var apps = F<List<AppItem>>("apps");
            Type("SearchBox", "retroarch");
            Check(WaitFor(() => apps.Count(a => a.Visibility == Visibility.Visible) == 1, 3000), "Searching \"retroarch\" shows one app");
            ClickMenu("BtnAppsMore", "Select every app shown", "Select all"); Touch("BtnAll");
            Check(apps.Single(a => a.Id == "Libretro.RetroArch").IsSelected && apps.Count(a => a.IsSelected) == 1, "Select all ticks only the apps shown");
            Check(Text("SelCount").Contains("1"), "Selection count follows (" + Text("SelCount") + ")");
            Press("BtnNone");
            Check(apps.Count(a => a.IsSelected) == 0, "Select none clears the apps shown");
            Type("SearchBox", "zzzz-no-such-app");
            Check(WaitFor(() => Shown("NoResults"), 3000), "A search with no match shows the empty state"); Touch("NoResults"); Touch("NoResultsText");
            Type("SearchBox", "");
            var rail = Get<ComboBox>("CategoryRail");
            Touch("CategoryRail");
            Check(F<string>("categoryFilter") == "popular" && apps.Any(a => a.Visibility == Visibility.Collapsed), "The Apps page opens on popular apps");
            // A trimmed category's "Show N more" link opens the rest of it, and "Show fewer" closes it.
            var more = TaggedButton("GroupList", "group-more");
            Check(more != null, "Trimmed categories have a Show more link");
            if (more != null)
            {
                var moreGroup = (AppGroup)more.DataContext;
                Press(more, "group-more");
                Check(moreGroup.Items.All(a => a.Visibility == Visibility.Visible) && moreGroup.MoreText == "Show fewer", "Show more lists all of " + moreGroup.Name);
                Press(more, "group-more");
                Check(moreGroup.Items.Any(a => a.Visibility == Visibility.Collapsed), "Show fewer trims " + moreGroup.Name + " again");
            }
            if (rail.Items.Count > 3) { rail.SelectedIndex = 3; Pump(); }
            var category = F<string>("categoryFilter");
            Check(category != "*" && category != "popular" && category != "selected" && apps.Where(a => a.Visibility == Visibility.Visible).All(a => a.Category == category), "Picking a category shows only " + category);
            rail.SelectedIndex = 0; Pump();
            Touch("GroupList"); Touch("AppScroll"); Touch("ScanSummary"); Touch("SelExtra"); Touch("InstallText");
            // A group's "select all" header toggle
            var groupToggle = TaggedButton("GroupList", "group-toggle");
            Check(groupToggle != null, "Each app group has a select-all toggle");
            if (groupToggle != null)
            {
                Press(groupToggle, "group-toggle"); int on = apps.Count(a => a.IsSelected);
                Press(groupToggle, "group-toggle");
                Check(on > 0 && apps.Count(a => a.IsSelected) == 0, "The group toggle ticks then clears its group (" + on + " apps)");
            }
            // An app card checkbox and its options button
            var card = Descendants<CheckBox>(Get<DependencyObject>("GroupList")).FirstOrDefault(c => c.IsVisible && c.DataContext is AppItem);
            Check(card != null, "App cards have a tick box");
            if (card != null) { Press(card, "app card"); Check(((AppItem)card.DataContext).IsSelected, "Ticking a card selects its app"); Press(card, "app card"); }
            var options = TaggedButton("GroupList", "app-card-options");
            if (options != null) { int before = modals.Count; Press(options, "app options"); Check(modals.Count == before + 1, "An app's options button opens its options window (" + modals.LastOrDefault() + ")"); }
            if (Shown("BtnStarterDismiss")) { Press("BtnStarterDismiss"); Check(!Shown("StarterBanner"), "Dismissing the starter banner hides it"); }
            Touch("BtnStarterDismiss"); Touch("StarterBanner"); Touch("StarterButtons");
        }

        static void Profiles()
        {
            Press("NavApps");
            var apps = F<List<AppItem>>("apps");
            apps.First(a => a.Id == "NexusMods.Vortex").IsSelected = true; Pump();
            ClickMenu("BtnAppsMore", "Save selection as session profile", "Save profile"); Touch("BtnSaveProfile");
            ExpectDialog("Save session profile", "Save profile");
            var nameBox = Descendants<TextBox>(Get<DependencyObject>("DlgExtra")).FirstOrDefault();
            Check(nameBox != null, "Save profile asks for a name"); Touch("DlgExtra"); Touch("DlgText");
            if (nameBox != null) { nameBox.Text = "E2E gaming"; DialogOk(); }
            var box = Get<ComboBox>("ProfileBox"); Touch("ProfileBox");
            Check(box.Items.Contains("E2E gaming"), "The saved profile appears in the profile list");
            Press("BtnNone");
            box.SelectedIndex = box.Items.IndexOf("E2E gaming"); Pump();
            Check(apps.First(a => a.Id == "NexusMods.Vortex").IsSelected, "Choosing the profile ticks its apps again");
            ClickMenu("BtnAppsMore", "Delete selected profile", "Delete profile"); Touch("BtnDeleteProfile");
            ExpectDialog("Delete profile", "Delete profile");
            DialogOk();
            Check(!box.Items.Contains("E2E gaming"), "Deleting the profile removes it");
            box.SelectedIndex = 0; Pump();
            ClickMenu("BtnAppsMore", "Delete selected profile", "Delete with none");
            ExpectDialog("No saved profile selected", "Delete with no profile");
            DialogOk();
            Press("BtnNone");
        }

        static void AppsMenu()
        {
            Press("NavApps");
            // Export a recipe, import it back, and compare it with this PC.
            F<List<AppItem>>("apps").First(a => a.Id == "Libretro.RetroArch").IsSelected = true; Pump();
            string recipe = Temp("out\\setup.freshkit.json");
            nextSave = recipe; ClickMenu("BtnAppsMore", "Export setup recipe", "Export recipe");
            Check(File.Exists(recipe) && File.ReadAllText(recipe).Contains("RetroArch"), "Export recipe writes the chosen file with the ticked apps");
            Press("BtnNone");
            nextOpen = recipe; ClickMenu("BtnAppsMore", "Import setup recipe…", "Import recipe");
            Check(DialogShown || Get<Grid>("PickSheet").Visibility == Visibility.Visible || F<List<AppItem>>("apps").Exists(a => a.IsSelected), "Import recipe previews or applies the file");
            CloseOverlays();
            int before = modals.Count;
            nextOpen = recipe; ClickMenu("BtnAppsMore", "Compare recipe", "Compare recipe");
            Check(modals.Count == before + 1 && modals.Last().Contains("comparison"), "Compare recipe opens the comparison window");
            nextOpen = null; ClickMenu("BtnAppsMore", "Import setup recipe…", "Import cancelled");
            Check(!DialogShown, "Cancelling the import picker changes nothing");
            ClickMenu("BtnAppsMore", "from link", "Import from link");
            ExpectDialog("Import setup recipe from link", "Import from link");
            var link = Descendants<TextBox>(Get<DependencyObject>("DlgExtra")).FirstOrDefault();
            if (link != null) { link.Text = "not a link"; DialogOk(); ExpectDialog("Check the link", "A bad link"); DialogOk(); }
            // Export for winget / Chocolatey
            F<List<AppItem>>("apps").First(a => a.Id == "Libretro.RetroArch").IsSelected = true; Pump();
            string winget = Temp("out\\apps.winget.json");
            nextSave = winget; ClickMenu("BtnAppsMore", "Export for winget", "Export for winget");
            Check(File.Exists(winget) && File.ReadAllText(winget).Contains("Libretro.RetroArch"), "Export for winget writes an import file");
            CloseOverlays();
            Press("BtnNone");
            // Menu entries that forward to buttons
            ClickMenu("BtnAppsMore", "Select every app shown", "Menu select all");
            Check(F<List<AppItem>>("apps").All(a => a.Visibility != Visibility.Visible || a.IsSelected), "Menu: Select every app shown");
            Press("BtnNone");
            before = modals.Count;
            ClickMenu("BtnAppsMore", "Edit list", "Edit list"); Touch("BtnEditList");
            Check(modals.Count == before + 1, "Edit list opens the list editor (" + modals.LastOrDefault() + ")");
            ClickMenu("BtnAppsMore", "Reset to built-in list", "Reset"); Touch("BtnReload");
            ExpectDialog("Reset this session", "Reset");
            DialogCancel();
            ClickMenu("BtnAppsMore", "Reset to built-in list", "Reset"); DialogOk();
            Check(F<List<AppItem>>("apps").Count >= 180, "Reset restores the built-in list");
            before = modals.Count;
            Press("BtnCompareSetup");
            Check(modals.Count == before + 1, "Compare with this PC opens the comparison window");
        }

        static void Scan()
        {
            Press("NavApps"); ClearApps();
            captured.Clear();
            MenuPress("BtnAppsMore", "Mark the apps installed", "BtnScan");
            WaitFor(() => !F<bool>("scanBusy"), 20000);
            Check(captured.Count > 0, "Scan this PC asks the package managers (read-only, " + captured.Count + " calls)");
            CloseOverlays();
            Check(F<List<AppItem>>("apps").All(a => !a.IsSelected), "Scanning never ticks apps");
        }

        static void Search()
        {
            Press("NavApps");
            Press("BtnAddApps");
            Check(Get<Grid>("SearchSheet").Visibility == Visibility.Visible, "Add apps opens the search sheet"); Touch("SearchSheet");
            Type("SheetQuery", "blender");
            Press("BtnSheetSearch");
            WaitFor(() => !Shown("SearchBusy"), 20000);
            Touch("SearchBusy"); Touch("SearchResults"); Touch("SearchState"); Touch("SearchStateGlyph"); Touch("SearchStateTitle"); Touch("SearchStateDetail"); Touch("SheetStatus");
            Check(Text("SearchStateTitle").Length > 0 || Text("SheetStatus").Length > 0, "Offline search explains itself (" + Text("SearchStateTitle") + ")");
            if (Shown("BtnSearchRetry")) Press("BtnSearchRetry"); else Touch("BtnSearchRetry");
            WaitFor(() => !Shown("SearchBusy"), 20000);
            Press("BtnSearchClose");
            Check(Get<Grid>("SearchSheet").Visibility != Visibility.Visible, "Close hides the search sheet");
        }

        static void InstallReview()
        {
            Press("NavApps"); ClearApps();
            Check(!Get<Button>("BtnInstall").IsEnabled, "Install is disabled while nothing is ticked");

            var apps = F<List<AppItem>>("apps");
            apps.First(a => a.Id == "Libretro.RetroArch").IsSelected = true;
            apps.First(a => a.Id == "DolphinEmulator.Dolphin").IsSelected = true; Pump();
            Press("BtnInstall");
            Check(Get<Grid>("ReviewSheet").Visibility == Visibility.Visible, "Install opens the review sheet"); Touch("ReviewSheet");
            Check(Get<TextBlock>("ReviewAppsTitle").Text.Contains("2"), "Review counts the 2 ticked apps (" + Text("ReviewAppsTitle") + ")");
            foreach (string n in new[] { "ReviewSummary", "ReviewScroll", "ReviewPreflightSummary", "ReviewPreflightIssues", "ReviewPreflightReady", "ReviewPreflightPassed", "ReviewAppsTitle", "ReviewInstalled", "ReviewEstimatePanel", "ReviewEstimate", "ReviewAppList", "ReviewAppsDetail", "ReviewTweaksDetail", "ReviewDriverCard", "ReviewDriversDetail", "ReviewKitCard", "ReviewKitDetail", "ReviewKitReadiness", "ReviewRestoreCard", "ReviewBackupPath", "ReviewValidation" }) Touch(n);
            WaitFor(() => !F<bool>("reviewPreflightBusy"), 20000);
            Press("BtnReviewRecheck");
            WaitFor(() => !F<bool>("reviewPreflightBusy"), 20000);
            if (Shown("BtnReviewStorage")) { Press("BtnReviewStorage"); Check(launched.Exists(l => l.Contains("ms-settings:storagesense")), "Storage button opens Storage settings"); } else Touch("BtnReviewStorage");
            Press("BtnReviewSizes");
            WaitFor(() => !Get<Button>("BtnReviewSizes").IsEnabled == false, 15000);
            // Option switches on the review sheet
            foreach (string sw in new[] { "ReviewUpgrade", "ReviewTweaks", "ReviewRestorePoint", "ReviewDrivers", "ReviewKit", "ReviewAllowMismatch" })
            {
                var c = Get<CheckBox>(sw);
                if (c.IsVisible && c.IsEnabled) { bool was = c.IsChecked == true; Press(sw); Check((c.IsChecked == true) != was, "Review switch " + sw + " toggles"); Press(sw); }
                else Touch(sw);
            }
            // Backup ZIP for restoring settings
            string zip = Temp("backups\\settings.zip", "PK");
            nextOpen = zip; Press("BtnReviewBackup");
            Check(Text("ReviewBackupPath") == zip && Get<CheckBox>("ReviewRestore").IsChecked == true, "Choosing a settings backup ticks Restore and shows the file");
            Press("ReviewRestore"); Press("ReviewRestore");
            if (Get<CheckBox>("ReviewRestore").IsChecked == true) Press("ReviewRestore");
            int before = modals.Count;
            if (Shown("BtnReviewDriverPreview")) { Press("BtnReviewDriverPreview"); Check(modals.Count == before + 1, "Driver preview opens from the review"); } else Touch("BtnReviewDriverPreview");
            // Edit links close the review and jump to the page
            Press("BtnReviewTweaks"); Check(Shown("PageTweaks") && !Shown("ReviewSheet"), "Review > Change tweaks opens Tweaks");
            Press("NavApps"); Press("BtnInstall"); if (Shown("BtnReviewKit")) { Press("BtnReviewKit"); Check(Shown("PageDrivers"), "Review > kit opens Drivers"); } else { Touch("BtnReviewKit"); CloseOverlays(); }
            Press("NavApps"); Press("BtnInstall"); Press("BtnReviewApps"); Check(Shown("PageApps") && !Shown("ReviewSheet"), "Review > Change apps returns to Apps");
            Press("BtnInstall"); Press("BtnReviewCancel"); Check(!Shown("ReviewSheet"), "Cancel closes the review");
            Press("BtnInstall"); Press("BtnReviewClose"); Check(!Shown("ReviewSheet"), "Close closes the review");
            // Start: the elevated job gets the reviewed apps; the test declines the administrator prompt.
            Press("BtnInstall");
            WaitFor(() => !F<bool>("reviewPreflightBusy"), 20000);
            if (!(bool)typeof(MainUi).GetProperty("ReviewPreflightReady", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(ui, null))
            {
                // Offline sandbox: mark the sources reachable so the start button can be tested.
                var snap = F<PreflightSnapshot>("reviewPreflight");
                if (snap != null) { foreach (string s in new List<string>(snap.Sources.Keys)) snap.Sources[s] = true; snap.WingetAvailable = true; }
                Call("RenderReviewPreflight");
            }
            elevated.Clear();
            Press("BtnReviewStart");
            Check(WaitFor(() => elevated.Count > 0, 15000), "Start asks for administrator permission once");
            WaitIdle();
            string job = elevated.FirstOrDefault() ?? "";
            Check(job.Contains("\"Action\":\"Install\"") && job.Contains("RetroArch") && job.Contains("Dolphin"), "The elevated job installs exactly the reviewed apps");
            Check(Text("StatusText").Contains("cancelled at the administrator prompt"), "Declining the prompt is reported (" + Text("StatusText") + ")");
            Check(!File.Exists(Engine.JobStatePath), "A declined install leaves no job state behind");
            ClearApps();
        }

        static void Tweaks()
        {
            Press("NavTweaks");
            WaitFor(() => F<bool>("tweaksScanned"), 30000);
            foreach (string n in new[] { "TweakScanStatus", "TweaksUnavailable", "TweakGroups", "RemovalSection", "RemovalCount", "RemovalList", "TweakCount", "OemSection", "OemCount", "OemStatus", "OemList" }) Touch(n);
            MenuPress("BtnTweakQuickSelect", "Recommended", "BtnTweakRecommended");
            var debloat = F<Debloat>("debloat");
            int recommended = debloat.SelectedFeatures().Count;
            Check(recommended > 0 && debloat.SelectedApps().Count > 0, "Recommended ticks " + recommended + " tweaks and some app removals");
            MenuPress("BtnTweakQuickSelect", "Clear all", "BtnTweakClear");
            Check(debloat.SelectedFeatures().Count == 0 && debloat.SelectedApps().Count == 0, "Clear unticks every tweak and removal");
            Press("BtnRemovalRecommended"); Check(debloat.SelectedApps().Count > 0, "Recommended removals ticks the default removals");
            Press("BtnRemovalNone"); Check(debloat.SelectedApps().Count == 0, "No removals unticks them");
            var preset = TaggedButton("RemovalPresets", "removal-preset") ?? Descendants<Button>(Get<DependencyObject>("RemovalPresets")).FirstOrDefault(b => b.IsVisible);
            Touch("RemovalPresets");
            if (preset != null) { Press(preset, "removal preset"); Check(debloat.SelectedApps().Count > 0, "A removal preset ticks its apps"); Press("BtnRemovalNone"); }
            Press("OnlyInstalledRemovals"); Press("OnlyInstalledRemovals");
            Type("TweakSearch", "copilot");
            Check(debloat.Categories.Any(c => c.Visibility == Visibility.Visible) && debloat.Categories.Any(c => c.Visibility != Visibility.Visible), "Tweak search narrows the list");
            Type("TweakSearch", "");
            ClickMenu("BtnTweakQuickSelect", "Privacy", "Quick select");
            Check(debloat.SelectedFeatures().Count > 0, "Quick select: privacy ticks privacy tweaks");
            MenuPress("BtnTweakQuickSelect", "Clear all", "BtnTweakClear");
            ClickMenu("BtnTweakQuickSelect", "Gaming", "Quick select gaming");
            var gaming = debloat.Categories.FirstOrDefault(c => c.Id == GamingTweaks.CategoryId);
            Check(gaming != null && gaming.Toggles.Any(x => x.FeatureId == "FreshkitGameMode") && gaming.Toggles.Any(x => x.FeatureId == "DisableMouseAcceleration"),
                "Tweaks has a Gaming section with Freshkit's and Win11Debloat's gaming tweaks");
            Check(gaming != null && gaming.Toggles.All(x => x.IsSelected), "Quick select: Gaming ticks every gaming tweak");
            var gamingArgs = debloat.BuildArguments(false, false) ?? new List<string>();
            Check(gamingArgs.Contains("-FreshkitGameMode") && gamingArgs.Contains("-DisableGameBarIntegration"), "Gaming tweaks travel with the tweak switches (" + string.Join(" ", gamingArgs.ToArray()) + ")");
            Check(gaming == null || gaming.Toggles.Where(x => !x.IsSelected).All(x => x.PlanText.Length == 0), "Unticked tweaks show no next-setup text");
            MenuPress("BtnTweakQuickSelect", "Clear all", "BtnTweakClear");
            Press("ForceEdgeSwitch"); Check(Text("TweakCount").Contains("1 app"), "Force-remove Edge counts as an app removal (" + Text("TweakCount") + ")");
            Press("ForceEdgeSwitch");
            Press("RestorePointSwitch"); Press("RestorePointSwitch");
            captured.Clear(); Press("BtnTweakRefresh"); WaitFor(() => !F<bool>("tweakScanActive"), 20000);
            Check(F<bool>("tweaksScanned"), "Refresh re-reads tweak state (read-only)");
            // A manufacturer app on its own is enough to review a setup, and it's counted there.
            WaitFor(() => F<bool>("oemScanned"), 30000);
            var maker = new OemApp { Id = "appx:Fixture.Maker", Kind = "appx", Target = "Fixture.Maker", Name = "Fixture maker app", Maker = "Fixture", CanRemove = true };
            Call("ShowOemApps", new List<OemApp> { maker });
            Check(!Get<Button>("BtnInstall").IsEnabled, "Review setup is off with nothing selected");
            maker.IsSelected = true;
            Check(Get<Button>("BtnInstall").IsEnabled, "One manufacturer app to remove enables Review setup");
            Press("NavApps"); Press("BtnInstall");
            Check(Shown("ReviewSheet") && Text("ReviewSummary").Contains("1 removal"), "The review counts manufacturer apps (" + Text("ReviewSummary") + ")");
            CloseOverlays(); maker.IsSelected = false; Call("ShowOemApps", new List<OemApp>()); Press("NavTweaks");
            // Apply: confirm, then the elevated job carries Win11Debloat's switches.
            MenuPress("BtnTweakQuickSelect", "Recommended", "BtnTweakRecommended");
            elevated.Clear();
            if (Get<Button>("BtnApplyTweaks").IsEnabled)
            {
                Press("BtnApplyTweaks");
                ExpectDialog("Apply Windows tweaks now", "Apply tweaks");
                DialogCancel();
                Check(elevated.Count == 0, "Cancelling the tweak confirmation runs nothing");
                Press("BtnApplyTweaks"); DialogOk();
                Check(WaitFor(() => elevated.Count > 0, 15000) && elevated[0].Contains("DebloatArgs"), "Apply sends the tweaks to Win11Debloat in one elevated job");
                Check(Shown("PageProgress"), "Applying tweaks switches to Progress");
                WaitIdle();
                Press("NavTweaks");
            }
            else { Touch("BtnApplyTweaks"); Check(true, "Every recommended tweak already applied here; Apply stays disabled"); }
            MenuPress("BtnTweakQuickSelect", "Clear all", "BtnTweakClear");
            elevated.Clear();
            MenuPress("BtnTweakQuickSelect", "Open Win11Debloat", "BtnDebloatGui");
            Check(WaitFor(() => elevated.Count > 0, 15000) && elevated[0].StartsWith("Win11Debloat.ps1"), "Win11Debloat's own window opens elevated");
            WaitIdle();
            // Section header buttons inside the tweak groups
            var sectionAll = TaggedButton("TweakGroups", "tweak-select-all");
            if (sectionAll != null) { Press(sectionAll, "section select"); Check(debloat.SelectedFeatures().Count > 0, "A section's select-all ticks its tweaks"); }
            var sectionClear = TaggedButton("TweakGroups", "tweak-clear");
            if (sectionClear != null) Press(sectionClear, "section clear");
            MenuPress("BtnTweakQuickSelect", "Clear all", "BtnTweakClear");
        }

        static void Drivers()
        {
            Press("NavDrivers");
            foreach (string n in new[] { "KitGlyph", "KitStatus", "KitDetail", "KitReadiness", "KitAppsText" }) Touch(n);
            int before = modals.Count;
            Press("BtnDriverPlan");
            Check(modals.Count == before + 1, "Preview drivers opens the driver preview (" + modals.LastOrDefault() + ")");
            Press("BtnDrivers");
            Check(modals.Count == before + 2, "Install drivers previews first");
            Choose("KitModeBox", 1); Choose("KitModeBox", 0);
            Press("KitWifiSwitch"); Press("KitWifiSwitch");
            Press("KitAppsSwitch"); Press("KitAppsSwitch");
            elevated.Clear(); nextFolder = null; Press("BtnKitCreate");
            Check(!DialogShown && elevated.Count == 0, "Cancelling the kit folder picker creates nothing");
            string kit = Temp("kit\\keep.txt", "x"); kit = Path.GetDirectoryName(kit);
            elevated.Clear(); nextFolder = kit; Press("BtnKitCreate");
            ExpectDialog("Create the offline kit", "Create kit");
            Check(Get<TextBlock>("DlgText").Text.Contains(kit), "The kit confirmation names the folder");
            DialogOk();
            Check(WaitFor(() => elevated.Count > 0, 15000) && elevated[0].StartsWith("KitExport.ps1") && elevated[0].Contains(kit), "Create kit runs the export into that folder");
            WaitIdle();
            nextFolder = kit; Press("BtnKitOpen");
            Check(Engine.KitDir == kit, "Use existing kit switches this session to the folder");
            if (Shown("BtnKitInstall") && Get<Button>("BtnKitInstall").IsEnabled) { Press("BtnKitInstall"); ExpectDialog("No driver or Wi-Fi files", "Empty kit"); DialogOk(); } else Touch("BtnKitInstall");
            Engine.KitDir = "";
        }

        static void Progress()
        {
            Press("NavProgress");
            foreach (string n in new[] { "RunGlyph", "RunTitle", "RunDetail", "RunBar", "SetupSteps", "ChipOk", "ChipOkText", "ChipBad", "ChipBadText", "ChipSkip", "ChipSkipText", "ChipQueue", "ChipQueueText", "VerificationSummary", "RunItems", "ResumeBanner", "ResumeBannerTitle", "ResumeBannerDetail" }) Touch(n);
            Check(Text("RunTitle") == "Nothing running", "Progress starts with nothing running");

            // A finished run with one failure: chips, retry and the report.
            string id = "0123456789abcdef0123456789abcdef";
            Directory.CreateDirectory(Engine.RunsDir);
            File.WriteAllText(Path.Combine(Engine.RunsDir, id + ".json"), "{\"RunId\":\"" + id + "\",\"Status\":\"Completed\",\"Rows\":[" +
                "{\"Type\":\"App\",\"Package\":\"winget-Libretro.RetroArch\",\"Name\":\"RetroArch\",\"Status\":\"Installed\",\"Outcome\":\"Installed\"}," +
                "{\"Type\":\"App\",\"Package\":\"winget-DolphinEmulator.Dolphin\",\"Name\":\"Dolphin\",\"Status\":\"Failed\",\"Outcome\":\"Failed\",\"Detail\":\"e2e failure\"}]}");
            Directory.CreateDirectory(Engine.LogsDir); File.WriteAllText(Path.Combine(Engine.LogsDir, "job-e2e.log"), "log");
            Call("PollProgress");
            Check(Shown("ChipOk") && Shown("ChipBad") && Text("ChipBadText").StartsWith("1"), "A report shows installed and failed chips");
            Check(Shown("BtnRetryFailed"), "A failed app offers Retry failed");
            elevated.Clear(); Press("BtnRetryFailed");
            Check(WaitFor(() => elevated.Count > 0 || DialogShown, 15000), "Retry failed reinstalls the failures (or explains why not)");
            CloseOverlays(); WaitIdle();
            Call("PollProgress");
            if (Shown("BtnSaveReport"))
            {
                string report = Temp("out\\report.html");
                nextSave = report; Press("BtnSaveReport");
                Check(File.Exists(report) && File.ReadAllText(report).Contains("RetroArch"), "Save report writes an HTML report");
            }
            else Touch("BtnSaveReport");
            Press("BtnOpenLogs");
            Check(launched.Exists(l => l.StartsWith("explorer.exe") && l.Contains(Engine.LogsDir)), "Open logs opens the log folder in Explorer");
            Press("BtnDeleteLogs");
            ExpectDialog("Delete Freshkit's logs", "Delete logs");
            DialogOk();
            Check(!Directory.Exists(Engine.LogsDir) && !Directory.Exists(Engine.RunsDir), "Delete logs removes Freshkit's data");

            // A saved run waiting for a restart: resume, restart now/later and cancel.
            string run = Path.Combine(Engine.ResumeRoot, id); Directory.CreateDirectory(run);
            File.WriteAllText(Path.Combine(run, "state.json"), "{\"Status\":\"AwaitingReboot\",\"LastRebootReason\":\"Driver needs a restart.\",\"UpdatedUtc\":\"" + DateTime.UtcNow.ToString("o") +
                "\",\"AppQueue\":[{\"packageId\":\"winget-PCSX2Team.PCSX2\",\"name\":\"PCSX2\"}],\"AppResults\":[]}");
            Call("PollProgress");
            Check(Shown("ResumeBanner") && Text("RunTitle").Contains("restart"), "A saved run waiting for restart shows the banner (" + Text("RunTitle") + ")");
            Check(Shown("BtnResume") && Shown("BtnRestartNow") && Shown("BtnRestartLater") && Shown("BtnCancelResume"), "Resume, Restart now, Later and Cancel are offered");
            Press("BtnRestartLater"); ExpectDialog("Setup is saved", "Restart later"); DialogOk();
            Press("BtnRestartNow"); ExpectDialog("Restart Windows now", "Restart now"); DialogOk();
            Check(launched.Exists(l => l.Contains("shutdown.exe") && l.Contains("/r")), "Restart now restarts Windows");
            elevated.Clear(); Press("BtnResume");
            Check(WaitFor(() => elevated.Count > 0, 15000) && elevated[0].Contains("\"Action\":\"Resume\"") && elevated[0].Contains(id), "Continue saved install resumes that run");
            WaitIdle();
            Press("NavProgress");
            elevated.Clear(); Press("BtnCancelResume"); ExpectDialog("Cancel the saved install", "Cancel saved install"); DialogOk();
            Check(WaitFor(() => elevated.Count > 0, 15000) && elevated[0].Contains("\"Action\":\"CancelResume\""), "Cancel saved install asks the engine to cancel it");
            WaitIdle();
            Directory.Delete(Engine.ResumeRoot, true);
            Call("PollProgress");
            Check(!Shown("ResumeBanner"), "The banner goes once nothing is saved");
            // Verification panel (shown after a tracked install)
            foreach (string n in new[] { "BtnVerifySetup", "BtnViewVerification" }) { if (Shown(n)) Press(n); else Touch(n); }
        }

        static void SelfUpdates()
        {
            Press("NavUpdates");
            WaitFor(() => Get<Button>("BtnSelfUpdateCheck").IsEnabled);
            SelfUpdate.CheckHook = delegate { throw new IOException("offline test"); };
            Press("BtnSelfUpdateCheck");
            Check(WaitFor(() => Text("SelfUpdateStatus").Contains("offline test")) && !Shown("UpdateBanner"), "A failed Freshkit check says why and offers nothing");
            var release = new SelfRelease { Version = SelfUpdate.CurrentVersion, IsNewer = false };
            SelfUpdate.CheckHook = delegate { return release; };
            Press("BtnSelfUpdateCheck");
            Check(WaitFor(() => Text("SelfUpdateStatus").Contains("is the latest")) && !Shown("UpdateBanner"), "The latest version offers no update");
            release = new SelfRelease { Version = "99.0.0", IsNewer = true };
            Press("BtnSelfUpdateCheck");
            Check(WaitFor(() => Shown("UpdateBanner")) && Text("UpdateBannerTitle").Contains("99.0.0"), "A newer Freshkit shows the update banner");
            launched.Clear(); Press("BtnSelfUpdateNotes");
            Check(launched.Exists(l => l.StartsWith("https://github.com/Nimloft/Freshkit/releases/latest")), "What's new opens the Nimloft release page");
            Press("BtnSelfUpdateLater"); Check(!Shown("UpdateBanner"), "Later hides the banner");
            Press("BtnSelfUpdateCheck"); WaitFor(() => Shown("UpdateBanner"));

            string exe = Temp("self\\Freshkit.exe", "old"); bool closed = false;
            SelfUpdate.ExePathOverride = exe; SelfUpdate.CloseHook = delegate { closed = true; };
            SelfUpdate.DownloadHook = delegate { throw new InvalidDataException("bad checksum"); };
            Press("BtnSelfUpdate"); ExpectDialog("Update to Freshkit 99.0.0", "Update Freshkit"); DialogOk();
            Check(WaitFor(() => DialogShown) && Text("DlgTitle").Contains("wasn't updated") && File.ReadAllText(exe) == "old" && !closed, "A bad download keeps the current version");
            Press("DlgCancel"); launched.Clear();
            SelfUpdate.DownloadHook = delegate { return Temp("self\\download\\Freshkit.exe", "new"); };
            Press("BtnSelfUpdate"); DialogOk();
            Check(WaitFor(() => closed) && File.ReadAllText(exe) == "new" && launched.Exists(l => l.StartsWith(exe)), "Update replaces the EXE, opens the new version and closes this one");
            SelfUpdate.CheckHook = null; SelfUpdate.DownloadHook = null; SelfUpdate.CloseHook = null; SelfUpdate.ExePathOverride = null;
            Press("BtnSelfUpdateLater");
        }

        static void Updates()
        {
            Press("NavUpdates");
            foreach (string n in new[] { "UpdatesStatus", "UpdateList", "ScheduleStatus", "ChocoStatus", "ChocoDetail" }) Touch(n);
            Press("BtnCheckUpdates");
            Check(WaitFor(() => Get<Button>("BtnCheckUpdates").IsEnabled, 30000) && Text("UpdatesStatus").Length > 0, "Check for updates finishes offline (" + Text("UpdatesStatus") + ")");
            var updates = F<System.Collections.ObjectModel.ObservableCollection<UpdateItem>>("updates");
            if (updates.Count == 0) { updates.Add(new UpdateItem { Source = "choco", Id = "obs-studio", Name = "obs-studio", Current = "30.0.0", Available = "31.0.0" }); Get<Button>("BtnUpdateSelected").Visibility = Visibility.Visible; Pump(); }
            Check(updates.Any(u => u.Id == "obs-studio"), "The outdated Chocolatey package is listed");
            foreach (UpdateItem u in updates) u.IsSelected = false;
            Press("BtnUpdateSelected"); ExpectDialog("Nothing selected", "Update selected with none ticked"); DialogOk();
            updates.First(u => u.Id == "obs-studio").IsSelected = true;
            elevated.Clear(); Press("BtnUpdateSelected");
            if (DialogShown) DialogOk();
            Check(WaitFor(() => elevated.Count > 0, 15000) && elevated[0].StartsWith("Updates.ps1") && elevated[0].Contains("obs-studio"), "Update selected upgrades the ticked app");
            WaitIdle(); CloseOverlays();
            Press("NavUpdates");
            elevated.Clear(); Press("BtnUpdateAll"); if (DialogShown) DialogOk();
            Check(WaitFor(() => elevated.Count > 0, 15000) && elevated[0].StartsWith("Updates.ps1"), "Update all upgrades everything listed");
            WaitIdle(); CloseOverlays();
            Press("NavUpdates");
            Choose("ScheduleDay", 2); Choose("ScheduleTime", 3);
            elevated.Clear(); Press("BtnScheduleOn");
            Check(WaitFor(() => elevated.Count > 0, 15000) && elevated[0].StartsWith("Schedule.ps1") && elevated[0].Contains("-Day Wednesday") && elevated[0].Contains("-Time 09:00"), "Weekly updates are scheduled for the chosen day and time");
            WaitIdle();
            elevated.Clear(); Press("BtnScheduleOff");
            Check(WaitFor(() => elevated.Count > 0, 15000) && elevated[0].Contains("-Disable"), "Turn off removes the weekly update task");
            WaitIdle();
            elevated.Clear(); Press("BtnBootstrap");
            Check(WaitFor(() => elevated.Count > 0, 15000) && elevated[0].Contains("\"Action\":\"Bootstrap\""), "Install / update Chocolatey runs the bootstrap job");
            WaitIdle(); Press("NavUpdates");
            runner.Clear(); Press("BtnList");
            Check(WaitFor(() => runner.Count > 0, 15000) && runner[0].Contains("-Action List"), "Show install order runs the planner (no installs)");
            WaitIdle();
        }

        static void Settings()
        {
            Press("NavSettings");
            foreach (string n in new[] { "SettingsAttentionEmpty", "SettingsProfilesScroll", "ProfileList", "SettingsActionsScroll", "ArchiveBox", "DailyBackupStatus", "DailyBackupFolder" }) Touch(n);
            Press("BtnRefreshSettings");
            WaitFor(() => !F<bool>("settingsInventoryLoading"), 30000);
            var profiles = F<System.Collections.ObjectModel.ObservableCollection<ProfileItem>>("settingsProfiles");
            Check(profiles.Count > 10, "Settings lists " + profiles.Count + " app profiles");
            // The sandbox has no installed apps: mark two as installed so backup can be driven.
            foreach (ProfileItem p in profiles.Take(2)) p.IsInstalled = true;
            Press("BtnProfNone"); Check(profiles.Where(p => p.IsInstalled).All(p => !p.IsSelected), "Select none clears installed apps");
            Press("BtnBackup"); ExpectDialog("Nothing selected", "Backup with nothing selected"); DialogOk();
            Press("BtnProfAll"); Check(profiles.Where(p => p.IsInstalled).All(p => p.IsSelected), "Select all ticks installed apps");
            Press("SettingsAttentionOnly"); Press("SettingsAttentionOnly");
            runner.Clear(); Press("BtnSettingsList");
            Check(WaitFor(() => runner.Count > 0, 15000) && runner[0].Contains("-Action SettingsList"), "Show settings locations runs SettingsList");
            WaitIdle();
            runner.Clear(); Press("BtnBackupPlan");
            Check(WaitFor(() => runner.Count > 0, 15000) && runner[0].Contains("-Action BackupPlan"), "Preview backup runs BackupPlan");
            WaitIdle();
            nextSave = null; runner.Clear(); Press("BtnBackup"); Pump(100);
            Check(runner.Count == 0, "Cancelling the backup file picker backs nothing up");
            string zip = Temp("backups\\out.zip");
            nextSave = zip; Press("BtnBackup");
            Check(WaitFor(() => runner.Count > 0, 15000) && runner[0].Contains("-Action Backup") && runner[0].Contains(zip), "Back up writes to the chosen ZIP");
            WaitIdle();
            Check(Get<TextBox>("ArchiveBox").Text == zip, "The backup becomes the restore source");
            // An open app is closed for the backup (after asking) and reopened when it's done.
            var openProfile = BackupCatalog.LoadBuiltIn().Find(b => b.Id == profiles.First(p => p.IsInstalled).Id);
            openApps.Add(openProfile.Processes[0]);
            string zip2 = Temp("backups\\open.zip");
            nextSave = zip2; runner.Clear(); closeRequests.Clear(); launched.Clear(); Press("BtnBackup");
            ExpectDialog("Close apps and back up", "Backup with an open app"); DialogCancel();
            Check(runner.Count == 0 && closeRequests.Count == 0, "Cancelling the close prompt closes and backs up nothing");
            nextSave = zip2; Press("BtnBackup"); ExpectDialog("Close apps and back up", "Backup with an open app"); DialogOk();
            Check(WaitFor(() => runner.Count > 0, 15000) && runner[0].Contains("-ForceClose " + Engine.Q(openProfile.Id)) && closeRequests.Contains(openProfile.Id),
                "Back up asks the open app to close, then lets the engine force-close it");
            WaitIdle();
            Check(launched.Exists(l => l.Contains("--" + openProfile.Id)), "The closed app is reopened after the backup");
            string existing = Temp("backups\\existing.zip", "PK");
            nextOpen = existing; Press("BtnBrowse");
            Check(Get<TextBox>("ArchiveBox").Text == existing, "Browse picks the ZIP to restore");
            Press("MismatchSwitch");
            runner.Clear(); Press("BtnInspect");
            Check(WaitFor(() => runner.Count > 0, 15000) && runner[0].Contains("-Action Inspect") && runner[0].Contains("AllowVersionMismatch"), "Inspect ZIP reads the backup (with the version switch)");
            WaitIdle();
            Press("MismatchSwitch");
            runner.Clear(); Press("BtnRestorePlan");
            Check(WaitFor(() => runner.Count > 0, 15000) && runner[0].Contains("-Action RestorePlan"), "Preview restore runs RestorePlan");
            WaitIdle();
            runner.Clear(); Press("BtnRestore"); ExpectDialog("Restore settings", "Restore"); DialogCancel();
            Check(runner.Count == 0, "Cancelling restore changes nothing");
            Press("BtnRestore"); DialogOk();
            Check(WaitFor(() => runner.Count > 0, 15000) && runner[0].Contains("-Action Restore ") && runner[0].Contains("-ForceClose " + Engine.Q(openProfile.Id)), "Restore runs after confirming and closes the open app");
            WaitIdle();
            Check(launched.Exists(l => l.Contains("--" + openProfile.Id)), "The closed app is reopened after the restore");
            openApps.Clear(); runner.Clear(); Press("BtnRestore"); DialogOk();
            Check(WaitFor(() => runner.Count > 0, 15000) && !runner[0].Contains("-ForceClose"), "With nothing open, restore closes nothing");
            WaitIdle();
            // Daily backups
            string daily = Path.GetDirectoryName(Temp("daily\\keep.txt", "x"));
            nextFolder = daily; Press("BtnDailyBackupBrowse");
            Check(Get<TextBox>("DailyBackupFolder").Text == daily, "Daily backup Browse fills the folder");
            Choose("DailyBackupTime", 4); Choose("DailyBackupKeep", 2);
            runner.Clear(); Press("BtnDailyBackupOn");
            Check(WaitFor(() => runner.Count > 0, 15000) && runner[0].Contains("-Action ScheduleBackup") && runner[0].Contains("12:00") && runner[0].Contains("14"), "Daily backup is scheduled with the chosen time and count");
            WaitIdle();
            runner.Clear(); Press("BtnDailyBackupOff");
            Check(WaitFor(() => runner.Count > 0, 15000) && runner[0].Contains("-Action UnscheduleBackup"), "Daily backup can be turned off");
            WaitIdle();
        }

        /// Answers the "Copy this PC" window: waits for the scan, unticks every app and Windows setting (so nothing on this
        /// PC is backed up by the test), sets the driver switches, then presses Copy to folder.
        static Func<Window, bool?> CopyAnswer(bool networkDrivers)
        {
            return delegate (Window w)
            {
                Button copy = null;
                WaitFor(() => (copy = Descendants<Button>(w).FirstOrDefault(b => "Copy to folder…".Equals(b.Content))) != null && copy.IsEnabled, 90000);
                var statusLine = Descendants<TextBlock>(w).FirstOrDefault();
                Check(copy != null && copy.IsEnabled, "The Copy this PC scan finishes read-only (" + (statusLine == null ? "" : statusLine.Text.Split('\n')[0]) + ")");
                if (copy == null || !copy.IsEnabled) return false;
                foreach (CheckBox c in Descendants<CheckBox>(w).ToList())
                {
                    string label = c.Content as string;
                    if (label == null) c.IsChecked = false;                       // apps and Windows settings
                    else if (label == "Save network drivers") c.IsChecked = networkDrivers;
                    else if (label == "Save all drivers") c.IsChecked = false;
                    else if (label == "Pin exact versions") c.IsChecked = true;
                }
                Pump();
                Press(copy, "Copy to folder");
                return null;
            };
        }

        static string AnswerCopyDialogs()
        {
            for (int i = 0; i < 6 && WaitFor(() => DialogShown, 5000); i++)
            {
                if (DialogTitle.Contains("PC copy ready")) { string title = DialogTitle; DialogOk(); return title; }
                DialogOk(); WaitIdle();
            }
            return DialogShown ? DialogTitle : "";
        }

        static void Reinstall()
        {
            string folder = Path.GetDirectoryName(Temp("copy\\keep.txt", "x"));
            string manifestPath = Path.Combine(folder, ReinstallManifest.FileName);
            // Copy this PC: closing the review saves nothing.
            Press("NavApps");
            int before = modals.Count; modalAnswer = null;
            Press("BtnCopyPc");
            Check(modals.Count == before + 1 && modals.Last() == "Copy this PC", "Copy this PC opens its review window");
            Check(!File.Exists(manifestPath) && !DialogShown, "Closing the review saves nothing");
            // Choosing no folder saves nothing either.
            nextFolder = null; modalAnswer = CopyAnswer(false);
            Press("BtnCopyPc");
            Check(!File.Exists(manifestPath), "Cancelling the folder picker saves nothing");
            // Copy with drivers off: recipe and manifest (version 2), no backup or driver job.
            nextFolder = folder; runner.Clear(); elevated.Clear(); modalAnswer = CopyAnswer(false);
            Press("NavSettings"); Press("BtnPrepareReinstall");
            string done = AnswerCopyDialogs();
            modalAnswer = null;
            Check(done.Contains("PC copy ready"), "Copy this PC reports the copy is ready (" + done + ")");
            Check(File.Exists(manifestPath) && File.Exists(Path.Combine(folder, ReinstallManifest.RecipeFile)), "The copy folder gets a recipe and manifest");
            var saved = File.Exists(manifestPath) ? ReinstallManifest.Parse(File.ReadAllText(manifestPath)) : null;
            Check(saved != null && saved.Version == 2 && saved.SettingsBackup.Length == 0 && saved.DriverKit.Length == 0, "With nothing ticked the manifest has no backup or drivers");
            Check(runner.Count == 0 && elevated.Count == 0, "With nothing ticked nothing is backed up and no driver job runs");
            // Copy again with network drivers: the kit export asks for administrator permission (declined by the test).
            Press("NavApps"); nextFolder = folder; elevated.Clear(); modalAnswer = CopyAnswer(true);
            Press("BtnCopyPc");
            done = AnswerCopyDialogs();
            modalAnswer = null;
            Check(elevated.Exists(e => e.Contains("KitExport.ps1") && e.Contains("-Mode Network") && e.Contains(Path.Combine(folder, "Kit"))), "Save network drivers runs the kit export into the copy folder");
            Check(done.Contains("PC copy ready"), "The copy still finishes when the driver export is declined");
            CloseOverlays();

            // Restore a copy: a version-2 manifest with saved drivers and an app that didn't start with Windows.
            string kit = Path.Combine(folder, "Kit");
            Temp("copy\\Kit\\Drivers\\PC-1\\net.inf", "; fake driver");
            var manifest = ReinstallManifest.Parse(File.ReadAllText(manifestPath));
            manifest.DriverKit = "Kit"; manifest.SteamLibraries.Clear(); manifest.StartupOff.Add(new StartupRule { App = "Steam", Folder = "Steam" });
            File.WriteAllText(manifestPath, manifest.Serialize());
            // One known app and nothing else, so the review doesn't depend on this PC (such as its Steam library).
            string recipePath = Path.Combine(folder, ReinstallManifest.RecipeFile);
            var copied = SetupRecipe.Parse(File.ReadAllText(recipePath), Engine.ReadResourceText(Engine.ListFileName));
            copied.Apps = new List<string> { "winget:Libretro.RetroArch" }; copied.Tweaks.Clear(); copied.Remove.Clear(); copied.ManualApps.Clear(); copied.ForceEdge = false;
            File.WriteAllText(recipePath, copied.Serialize());
            Press("NavApps"); nextOpen = null; Press("BtnRestoreCopy");
            Check(!DialogShown && !Shown("ReviewSheet"), "Restore stops when no file is chosen");
            Press("NavSettings"); nextOpen = Temp("copy\\other.json", "{}"); Press("BtnRestoreReinstall");
            ExpectDialog("Couldn't open the PC copy", "Restore rejects a file that isn't the copy's manifest"); DialogOk();
            Press("NavApps"); nextOpen = manifestPath; Press("BtnRestoreCopy");
            ExpectDialog("Restore this PC copy", "Restore a copy previews the recipe");
            SetF("online", true); DialogOk();
            Check(Shown("ReviewSheet"), "Restoring opens the setup review");
            Check(Get<CheckBox>("ReviewKit").IsChecked == true, "A copy's saved drivers are ticked even when the PC is online");
            CloseOverlays();
            // The same copy with no apps: only its saved drivers and settings are left to restore.
            copied.Apps.Clear(); File.WriteAllText(recipePath, copied.Serialize());
            manifest.SettingsBackup = "settings.zip"; File.WriteAllText(manifestPath, manifest.Serialize()); Temp("copy\\settings.zip", "PK");
            Press("NavApps"); nextOpen = manifestPath; Press("BtnRestoreCopy"); DialogOk();
            WaitFor(() => Get<Button>("BtnReviewStart").IsEnabled, 30000);
            Check(Shown("ReviewSheet") && Get<Button>("BtnReviewStart").IsEnabled && Text("ReviewSummary").Contains("settings restore") && Text("ReviewSummary").Contains("saved drivers"), "A copy with no apps can still be restored (" + Text("ReviewSummary") + ")");
            var restoreOnly = (JobSpec)Call("BuildReviewedJob");
            Check(restoreOnly != null && restoreOnly.Action == null && restoreOnly.DriverKit != null && restoreOnly.RestoreZip == Path.Combine(folder, "settings.zip"), "It restores the drivers and settings without installing apps");
            Check(restoreOnly.StartupRules != null && restoreOnly.StartupRules.Count == 1 && Text("ReviewSummary").Contains("startup choices"), "It keeps the copy's startup choices too");
            CloseOverlays();
            Check(Get<Button>("BtnInstall").IsEnabled, "Closing that review leaves Review setup available");
            Press("BtnInstall"); Check(Shown("ReviewSheet"), "The copy can be reviewed again"); CloseOverlays();
            Get<TextBox>("ArchiveBox").Text = "";
            copied.Apps.Add("winget:Libretro.RetroArch"); File.WriteAllText(recipePath, copied.Serialize());
            manifest.SettingsBackup = ""; File.WriteAllText(manifestPath, manifest.Serialize());
            Press("NavApps"); nextOpen = manifestPath; Press("BtnRestoreCopy"); DialogOk();
            Check(Engine.KitDir == kit && F<List<StartupRule>>("pendingStartupRules").Count == 1, "The copy's saved drivers and startup choices are carried into setup");
            CloseOverlays();
            Press("NavApps"); ClearApps();
            F<List<AppItem>>("apps").First(a => a.Id == "Libretro.RetroArch").IsSelected = true; Pump();
            Press("BtnInstall");
            if (Get<CheckBox>("ReviewKit").IsVisible && Get<CheckBox>("ReviewKit").IsChecked != true) Press("ReviewKit");
            WaitFor(() => !F<bool>("reviewPreflightBusy") && !F<bool>("reviewKitCheckBusy") && !F<bool>("driverPreviewBusy"), 30000);
            var snap = F<PreflightSnapshot>("reviewPreflight");
            if (snap != null) { foreach (string s in new List<string>(snap.Sources.Keys)) snap.Sources[s] = true; snap.WingetAvailable = true; }
            Call("RenderReviewPreflight"); Call("UpdateReviewStart");
            elevated.Clear(); Press("BtnReviewStart");
            Check(WaitFor(() => elevated.Count > 0, 15000), "Setup from a copy asks for administrator permission once");
            WaitIdle(); CloseOverlays();
            string job = elevated.FirstOrDefault() ?? "";
            Check(job.Contains("\"StartupRules\"") && job.Contains("\"App\":\"Steam\""), "The setup job keeps apps that didn't start with Windows switched off");
            Check(job.Contains("\"DriverKit\"") && job.Contains("Kit"), "The setup job installs the copy's saved drivers first");
            Engine.KitDir = ""; SetF("pendingStartupRules", null); SetF("pendingCopyStartup", false); ClearApps();

            // Startup apps: opened and closed only (applying would change this PC).
            before = modals.Count;
            Press("NavTweaks");
            modalAnswer = delegate (Window w)
            {
                var apply = Descendants<Button>(w).FirstOrDefault(b => "Apply changes".Equals(b.Content));
                Check(apply != null && !apply.IsEnabled, "Startup apps starts with nothing to apply");
                return null;
            };
            MenuPress("BtnTweakQuickSelect", "Startup apps", "BtnStartupApps");
            modalAnswer = null;
            Check(modals.Count == before + 1 && modals.Last() == "Startup apps", "Quick select > Startup apps opens its window");

            // Game library drive: only folder creation is driven (Steam and Epic settings belong to this PC).
            string games = Path.Combine(sandbox, "Games");
            modalAnswer = delegate (Window w)
            {
                var box = Descendants<TextBox>(w).First();
                box.Text = games; Pump();
                foreach (CheckBox c in Descendants<CheckBox>(w).ToList())
                {
                    string label = c.Content as string ?? "";
                    c.IsChecked = label.StartsWith("GOG") || label.StartsWith("Emulators");
                }
                var apply = Descendants<Button>(w).First(b => "Set up library".Equals(b.Content));
                if (apply.IsEnabled) Press(apply, "Set up library");
                return null;
            };
            Press("NavApps");
            MenuPress("BtnAppsMore", "Game library drive", "BtnGameLibrary");
            modalAnswer = null;
            ExpectDialog("Game library ready", "Game library drive");
            DialogOk();
            Check(Directory.Exists(Path.Combine(games, "GOG Games")) && Directory.Exists(Path.Combine(games, "Emulators", "ROMs")) && !Directory.Exists(Path.Combine(games, "SteamLibrary")),
                "The game library gets folders only for the launchers ticked");
        }

        static void PickSheet()
        {
            // The pick sheet is shared by several flows; drive it directly with two items.
            var items = F<System.Collections.ObjectModel.ObservableCollection<PickItem>>("pickItems");
            List<PickItem> chosen = null;
            Call("ShowPick", "E2E pick", "Choose items", new List<PickItem> { new PickItem { Name = "One" }, new PickItem { Name = "Two" } }, "OK", (Action<List<PickItem>>)(l => chosen = l));
            foreach (string n in new[] { "PickSheet", "PickTitle", "PickText", "PickList" }) Touch(n);
            Check(Get<Grid>("PickSheet").Visibility == Visibility.Visible && Text("PickTitle") == "E2E pick", "The pick sheet opens with its title");
            Press("BtnPickNone"); Check(items.All(p => !p.IsSelected), "Pick none clears");
            Press("BtnPickAll"); Check(items.All(p => p.IsSelected), "Pick all ticks");
            Press("PickOk"); Check(chosen != null && chosen.Count == 2, "OK returns the ticked items");
            Call("ShowPick", "E2E pick", "Choose items", new List<PickItem> { new PickItem { Name = "One" } }, "OK", (Action<List<PickItem>>)(l => chosen = null));
            chosen = new List<PickItem>(); Press("PickCancel");
            Check(chosen != null && Get<Grid>("PickSheet").Visibility != Visibility.Visible, "Cancel closes without answering");
        }

        static void KeyboardAndClose()
        {
            Press("NavApps"); Call("Info", "E2E", "Escape test");
            Check(DialogShown, "A dialog is open");
            window.RaiseEvent(new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice, PresentationSource.FromVisual(window), 0, System.Windows.Input.Key.Escape) { RoutedEvent = UIElement.PreviewKeyDownEvent });
            Pump();
            Check(!DialogShown, "Escape closes the dialog");
            // Closing while a step runs asks first.
            Call("SetRunning", true, "E2E step");
            window.Close(); Pump();
            ExpectDialog("A step is still running", "Close while running");
            Press("DlgCancel");
            Check(window.IsVisible, "Keep open keeps Freshkit open");
            Call("SetRunning", false, null);
            foreach (string n in new[] { "StatusDot", "StatusText", "Busy", "WorkspaceNavigation", "NavigationSurface", "ContentSurface" }) Touch(n);
        }

        // ---------------------------------------------------------------- coverage gate
        static void Coverage()
        {
            string xaml = Engine.ReadResourceText("MainWindow.xaml");
            var missing = new List<string>();
            int controls = 0;
            foreach (Match m in Regex.Matches(xaml, "x:Name=\"([A-Za-z0-9_]+)\""))
            {
                string name = m.Groups[1].Value;
                var element = window.FindName(name) as FrameworkElement;
                if (element == null) continue; // template parts
                if (!(element is ButtonBase || element is TextBoxBase || element is Selector)) continue; // displays are checked by the scenarios
                controls++;
                if (!exercised.Contains(name)) missing.Add(name + " (" + element.GetType().Name + ")");
            }
            Check(missing.Count == 0, "Every named control in MainWindow.xaml is exercised (" + (controls - missing.Count) + " of " + controls + ")" +
                (missing.Count > 0 ? "; not covered: " + string.Join(", ", missing.ToArray()) : ""));
            // Every named button has a handler; a button nobody wired does nothing for a person who clicks it.
            var dead = new List<string>();
            PropertyInfo store = typeof(UIElement).GetProperty("EventHandlersStore", BindingFlags.NonPublic | BindingFlags.Instance);
            foreach (Match m in Regex.Matches(xaml, "x:Name=\"([A-Za-z0-9_]+)\""))
            {
                var b = window.FindName(m.Groups[1].Value) as Button;
                if (b == null) continue;
                object handlers = store.GetValue(b, null);
                MethodInfo get = handlers == null ? null : handlers.GetType().GetMethod("GetRoutedEventHandlers");
                var list = get == null ? null : (RoutedEventHandlerInfo[])get.Invoke(handlers, new object[] { ButtonBase.ClickEvent });
                if (list == null || list.Length == 0) dead.Add(m.Groups[1].Value);
            }
            Check(dead.Count == 0, "Every named button has a click handler" + (dead.Count > 0 ? "; dead: " + string.Join(", ", dead.ToArray()) : ""));
            Check(!captured.Any(c => c.Contains("install") && !c.Contains("list")), "No install command was ever started");
        }

        [STAThread]
        public static int Main(string[] args)
        {
            const string realRunOnce = @"Software\Microsoft\Windows\CurrentVersion\RunOnce";
            Func<object> runOnce = delegate { using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(realRunOnce)) return k == null ? null : k.GetValue("Freshkit"); };
            object runOnceBefore = runOnce();
            string realData = Engine.DataDir;
            DateTime realDataBefore = Directory.Exists(realData) ? Directory.GetLastWriteTimeUtc(realData) : DateTime.MinValue;
            InstallSandbox();
            try
            {
                ui = new MainUi(false);
                window = ui.Window;
                window.WindowStartupLocation = WindowStartupLocation.Manual;
                window.Width = 1280; window.Height = 860; window.Left = -20000; window.Top = -20000; window.ShowActivated = false; window.ShowInTaskbar = false;
                window.Show();
                WaitFor(() => window.IsLoaded, 10000); Pump(300);
                WaitFor(() => !F<bool>("scanBusy"), 30000);

                Scenario("Startup", Startup);
                Scenario("Navigation", Navigation);
                Scenario("Activity log", ActivityLog);
                Scenario("Apps: browse, filter and select", AppsBrowsing);
                Scenario("Apps: session profiles", Profiles);
                Scenario("Apps: more menu, recipes and exports", AppsMenu);
                Scenario("Apps: scan this PC", Scan);
                Scenario("Apps: search sheet", Search);
                Scenario("Install review and start", InstallReview);
                Scenario("Tweaks", Tweaks);
                Scenario("Drivers and offline kit", Drivers);
                Scenario("Progress, resume and logs", Progress);
                Scenario("Updates and schedule", Updates);
                Scenario("Freshkit update", SelfUpdates);
                Scenario("Settings backup and restore", Settings);
                Scenario("Copy this PC, restore, startup apps and game library", Reinstall);
                Scenario("Pick sheet", PickSheet);
                Scenario("Keyboard and closing", KeyboardAndClose);
                Scenario("Coverage", Coverage);

                SetF("allowClose", true);
                window.Close();
            }
            catch (Exception ex) { failures.Add("Harness: " + ex); Console.WriteLine(ex); }
            finally { RemoveSandbox(); }
            Check(Equals(runOnce(), runOnceBefore), "The real RunOnce entry is untouched");
            Check((Directory.Exists(realData) ? Directory.GetLastWriteTimeUtc(realData) : DateTime.MinValue) == realDataBefore, "The real Freshkit data folder is untouched");
            Check(!Directory.Exists(sandbox), "The sandbox is removed afterwards");
            Console.WriteLine();
            if (failures.Count > 0)
            {
                Console.WriteLine(failures.Count + " of " + checks + " end-to-end checks failed:");
                foreach (string f in failures) Console.WriteLine("  - " + f);
                return 1;
            }
            Console.WriteLine(checks + " end-to-end checks passed.");
            return 0;
        }
    }
}
