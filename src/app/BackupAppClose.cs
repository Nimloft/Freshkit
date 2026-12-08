using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Microsoft.Win32;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Threading;

namespace Freshkit
{
    // One program to start again after its settings were backed up or restored.
    internal sealed class Reopen
    {
        public string Name;       // process name, used to skip apps that already came back (or restarted themselves)
        public string Path;
        public string Arguments = "";
    }

    // Closing apps for a settings backup or restore: Freshkit asks them to close (save prompts still work), the engine
    // force-closes whatever is left (-ForceClose), and the programs that were open are started again afterwards.
    internal static class BackupAppClose
    {
        internal const int GraceSeconds = 10;
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint processId);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        static extern bool Process32FirstW(IntPtr snapshot, ref ProcessEntry entry);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        static extern bool Process32NextW(IntPtr snapshot, ref ProcessEntry entry);
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern IntPtr OpenProcess(uint access, bool inherit, int processId);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool QueryFullProcessImageNameW(IntPtr process, int flags, System.Text.StringBuilder name, ref int size);
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct ProcessEntry
        {
            public uint Size, Usage, ProcessId; public IntPtr HeapId; public uint ModuleId, Threads, ParentProcessId; public int PriorityBase; public uint Flags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string ExeFile;
        }

        internal static string Ids(List<BackupProfile> apps)
        {
            return string.Join(",", apps.ConvertAll(p => p.Id).ToArray());
        }

        static Dictionary<int, int> Parents()
        {
            var parents = new Dictionary<int, int>();
            IntPtr snapshot = CreateToolhelp32Snapshot(2, 0);
            if (snapshot == IntPtr.Zero || snapshot == new IntPtr(-1)) return parents;
            try
            {
                var entry = new ProcessEntry { Size = (uint)Marshal.SizeOf(typeof(ProcessEntry)) };
                for (bool more = Process32FirstW(snapshot, ref entry); more; more = Process32NextW(snapshot, ref entry))
                    parents[(int)entry.ProcessId] = (int)entry.ParentProcessId;
            }
            finally { CloseHandle(snapshot); }
            return parents;
        }

        static string ImagePath(int processId)
        {
            IntPtr handle = OpenProcess(0x1000, false, processId); // PROCESS_QUERY_LIMITED_INFORMATION
            if (handle == IntPtr.Zero) return null;
            try
            {
                var name = new System.Text.StringBuilder(1024); int size = name.Capacity;
                return QueryFullProcessImageNameW(handle, 0, name, ref size) ? name.ToString(0, size) : null;
            }
            finally { CloseHandle(handle); }
        }

        // The arguments a tray app's own startup entry uses (G HUB starts with --background), so reopening it doesn't
        // pop up a window that wasn't open before.
        static string StartupArguments(string path)
        {
            foreach (RegistryKey hive in new[] { Registry.CurrentUser, Registry.LocalMachine })
                using (RegistryKey run = hive.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run"))
                {
                    if (run == null) continue;
                    foreach (string name in run.GetValueNames())
                    {
                        string command = Convert.ToString(run.GetValue(name, "")).Trim();
                        string rest = null;
                        if (command.StartsWith("\"" + path + "\"", StringComparison.OrdinalIgnoreCase)) rest = command.Substring(path.Length + 2);
                        else if (command.StartsWith(path, StringComparison.OrdinalIgnoreCase)) rest = command.Substring(path.Length);
                        if (rest != null && (rest.Length == 0 || rest[0] == ' ')) return rest.Trim();
                    }
                }
            return "";
        }

        // Reads (never changes) which of the apps' programs are open in this session, so they can be started again.
        // A program started by another program of the same app (a helper or tray process) is left to that program.
        internal static List<Reopen> Snapshot(List<BackupProfile> apps)
        {
            if (RequestHook != null) return RequestHook(apps);
            var result = new List<Reopen>();
            try
            {
                var parents = Parents();
                using (var self = Process.GetCurrentProcess())
                    foreach (var app in apps)
                    {
                        var own = new Dictionary<int, Process>();
                        foreach (string name in app.Processes)
                            foreach (var process in Process.GetProcessesByName(name))
                            {
                                try { if (process.SessionId == self.SessionId && process.Id != self.Id) { own[process.Id] = process; continue; } } catch (InvalidOperationException) { }
                                process.Dispose();
                            }
                        foreach (var pair in own)
                        {
                            int parent;
                            if (parents.TryGetValue(pair.Key, out parent) && own.ContainsKey(parent)) continue;
                            string path = ImagePath(pair.Key);
                            if (path == null || result.Exists(r => string.Equals(r.Path, path, StringComparison.OrdinalIgnoreCase))) continue;
                            bool window = false;
                            try { window = pair.Value.MainWindowHandle != IntPtr.Zero; } catch (InvalidOperationException) { }
                            result.Add(new Reopen { Name = pair.Value.ProcessName, Path = path, Arguments = window ? "" : StartupArguments(path) });
                        }
                        foreach (var process in own.Values) process.Dispose();
                    }
            }
            catch (Exception) { }
            return result;
        }

        // Starts the programs again once the backup or restore is done. Ones that are already running (they restarted
        // themselves, or the user opened them) are left alone.
        internal static void ReopenApps(List<Reopen> apps, Action<string> log)
        {
            if (apps == null || apps.Count == 0) return;
            var running = BackupCatalog.RunningProcesses();
            var started = new List<string>();
            foreach (var app in apps)
            {
                if (running.Contains(app.Name) || !File.Exists(app.Path)) continue;
                try
                {
                    // Through the shell, as Explorer starts apps: the reopened app inherits none of Freshkit's handles.
                    Host.Launch(new ProcessStartInfo(app.Path, app.Arguments) { UseShellExecute = true, WorkingDirectory = System.IO.Path.GetDirectoryName(app.Path) });
                    started.Add(System.IO.Path.GetFileNameWithoutExtension(app.Path));
                    running.Add(app.Name);
                }
                catch (Exception ex) { log("Couldn't reopen " + app.Path + ": " + ex.Message); }
            }
            if (started.Count > 0) log("==> Reopened " + string.Join(", ", started.ToArray()));
        }

        [DllImport("advapi32.dll", SetLastError = true)]
        static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);
        [DllImport("kernel32.dll")]
        static extern bool CloseHandle(IntPtr handle);

        internal static List<BackupProfile> Plan(string selectedIds, HashSet<string> running)
        {
            var selected = new HashSet<string>(selectedIds.Split(','), StringComparer.OrdinalIgnoreCase);
            // Only the embedded profile may authorize a close. Imported process names can only block a backup.
            return BackupCatalog.LoadBuiltIn().FindAll(p => selected.Contains(p.Id) && p.Processes.Exists(running.Contains));
        }

        internal static Func<List<BackupProfile>, List<Reopen>> RequestHook;   // end-to-end tests: never touch real apps
        internal static List<Reopen> Request(List<BackupProfile> apps, Action<string> log)
        {
            if (RequestHook != null) return RequestHook(apps);
            var reopen = Snapshot(apps);
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var app in apps) names.UnionWith(app.Processes);
            log("==> Asking apps to close. Answer any save prompt within " + GraceSeconds + " seconds; apps still open after that are force-closed");
            var asked = new List<Process>();
            using (var self = Process.GetCurrentProcess())
            using (var identity = WindowsIdentity.GetCurrent())
            {
                foreach (string name in names)
                    foreach (var process in Process.GetProcessesByName(name))
                        if (TryClose(process, self, identity.User)) asked.Add(process); else process.Dispose();
            }

            // Wait only for the windows that were asked to close (a save prompt may be showing). Background and tray
            // processes can't be asked, so the engine force-closes them without a pointless wait.
            var time = Stopwatch.StartNew();
            while (time.Elapsed < TimeSpan.FromSeconds(GraceSeconds) && asked.Exists(p => { try { return !p.HasExited; } catch (InvalidOperationException) { return false; } })) Thread.Sleep(250);
            foreach (var process in asked) process.Dispose();
            return reopen;
        }

        [DllImport("user32.dll")]
        static extern bool IsWindowVisible(IntPtr window);

        // Asks a visible window of this user's session to close. A hidden window (a tray app's) is left to the engine.
        static bool TryClose(Process process, Process self, SecurityIdentifier user)
        {
            try
            {
                if (process.Id == self.Id || process.SessionId != self.SessionId || process.MainWindowHandle == IntPtr.Zero || !IsWindowVisible(process.MainWindowHandle)) return false;
                const uint tokenQuery = 0x0008;
                IntPtr token;
                if (!OpenProcessToken(process.Handle, tokenQuery, out token)) return false;
                try
                {
                    using (var owner = new WindowsIdentity(token))
                        if (user.Equals(owner.User) && !process.HasExited) return process.CloseMainWindow();
                }
                finally { CloseHandle(token); }
            }
            catch (InvalidOperationException) { }
            catch (Win32Exception) { }
            catch (UnauthorizedAccessException) { }
            return false;
        }
    }
}
