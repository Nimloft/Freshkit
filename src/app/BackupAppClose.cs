using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Threading;

namespace Freshkit
{
    internal static class BackupAppClose
    {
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

        internal static void Request(List<BackupProfile> apps, Action<string> log)
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var app in apps) names.UnionWith(app.Processes);
            log("==> Waiting for apps to close. Answer save prompts or quit apps from the tray");
            using (var self = Process.GetCurrentProcess())
            using (var identity = WindowsIdentity.GetCurrent())
            {
                foreach (string name in names)
                    foreach (var process in Process.GetProcessesByName(name))
                        using (process) TryClose(process, self, identity.User);
            }

            // A successful window-close request is not proof of exit. Check helpers as well as the main process.
            var time = Stopwatch.StartNew();
            while (time.Elapsed < TimeSpan.FromSeconds(30) && names.Overlaps(BackupCatalog.RunningProcesses())) Thread.Sleep(250);
            log("==> Backing up settings");
        }

        static void TryClose(Process process, Process self, SecurityIdentifier user)
        {
            try
            {
                if (process.Id == self.Id || process.SessionId != self.SessionId || process.MainWindowHandle == IntPtr.Zero) return;
                const uint tokenQuery = 0x0008;
                IntPtr token;
                if (!OpenProcessToken(process.Handle, tokenQuery, out token)) return;
                try
                {
                    using (var owner = new WindowsIdentity(token))
                        if (user.Equals(owner.User) && !process.HasExited) process.CloseMainWindow();
                }
                finally { CloseHandle(token); }
            }
            catch (InvalidOperationException) { }
            catch (Win32Exception) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
