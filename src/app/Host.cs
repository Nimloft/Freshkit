// Freshkit - the window's doors to the rest of Windows: shell launches (websites, Explorer, Settings, restart)
// and file/folder pickers. Kept in one place so end-to-end tests can answer them instead of a person.
using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Interop;

namespace Freshkit
{
    internal static class Host
    {
        // Test stand-ins (always null in the app).
        internal static Action<ProcessStartInfo> LaunchHook;
        internal static Func<string, string> OpenFileHook;   // filter -> chosen path, or null for Cancel
        internal static Func<string, string, string> SaveFileHook; // (filter, suggested file name) -> chosen path, or null
        internal static Func<string, string> FolderHook;      // description -> chosen folder, or null
        internal static Func<Window, bool?> ModalHook;        // a tool window Freshkit would show modally -> its result

        /// Shows one of Freshkit's own tool windows modally.
        public static bool? ShowModal(Window window)
        {
            if (ModalHook != null) return ModalHook(window);
            return window.ShowDialog();
        }

        /// Starts a program, document or URI; throws like Process.Start when Windows can't.
        public static void Launch(ProcessStartInfo psi)
        {
            if (LaunchHook != null) { LaunchHook(psi); return; }
            using (Process.Start(psi)) { }
        }
        public static void Open(string target) { Launch(new ProcessStartInfo(target) { UseShellExecute = true }); }

        public static string OpenFile(Window owner, string filter, string initialDirectory = null)
        {
            if (OpenFileHook != null) return OpenFileHook(filter);
            var picker = new Microsoft.Win32.OpenFileDialog { Filter = filter, CheckFileExists = true };
            if (initialDirectory != null) picker.InitialDirectory = initialDirectory;
            return picker.ShowDialog(owner) == true ? picker.FileName : null;
        }

        public static string SaveFile(Window owner, string filter, string fileName, string title = null, string initialDirectory = null, bool overwritePrompt = true)
        {
            if (SaveFileHook != null) return SaveFileHook(filter, fileName);
            var picker = new Microsoft.Win32.SaveFileDialog { Filter = filter, FileName = fileName, OverwritePrompt = overwritePrompt };
            if (title != null) picker.Title = title;
            if (initialDirectory != null) picker.InitialDirectory = initialDirectory;
            return picker.ShowDialog(owner) == true ? picker.FileName : null;
        }

        public static string ChooseFolder(Window owner, string description, string selected = null)
        {
            if (FolderHook != null) return FolderHook(description);
            using (var dialog = new System.Windows.Forms.FolderBrowserDialog { Description = description, ShowNewFolderButton = true })
            {
                if (!string.IsNullOrEmpty(selected)) dialog.SelectedPath = selected;
                return dialog.ShowDialog(new Owner(new WindowInteropHelper(owner).Handle)) == System.Windows.Forms.DialogResult.OK ? dialog.SelectedPath : null;
            }
        }
        sealed class Owner : System.Windows.Forms.IWin32Window
        {
            readonly IntPtr handle;
            public Owner(IntPtr handle) { this.handle = handle; }
            public IntPtr Handle { get { return handle; } }
        }
    }
}
