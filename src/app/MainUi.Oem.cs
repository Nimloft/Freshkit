// Freshkit - manufacturer and trial apps on the Windows tweaks page. Detection is read-only and selects nothing.
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Threading;
using System.Windows.Controls;

namespace Freshkit
{
    internal sealed partial class MainUi
    {
        readonly ObservableCollection<OemApp> oemApps = new ObservableCollection<OemApp>();
        bool oemScanned, oemScanning;

        void InitOem()
        {
            Get<ItemsControl>("OemList").ItemsSource = oemApps;
        }

        void RefreshOemApps()
        {
            if (oemScanned || oemScanning) return;
            oemScanning = true;
            new Thread(delegate ()
            {
                List<OemApp> found;
                try { found = OemApps.Scan(); } catch (Exception) { found = new List<OemApp>(); }
                Ui(delegate { ShowOemApps(found); });
            }) { IsBackground = true }.Start();
        }

        void ShowOemApps(List<OemApp> found)
        {
            oemScanning = false; oemScanned = true;
            oemApps.Clear();
            foreach (var app in found) { app.Changed = delegate { RefreshTweakCounts(); }; oemApps.Add(app); }
            int removable = 0; foreach (var a in found) if (a.CanRemove) removable++;
            Get<TextBlock>("OemStatus").Text = found.Count == 0
                ? "None found on this PC."
                : "Found on this PC. Nothing is selected; tick what you don't want. Hardware drivers, Fn-key utilities and printer apps aren't listed." + (removable < found.Count ? " Apps without a silent uninstaller can only be removed in Settings › Apps." : "");
            RefreshTweakCounts();
        }

        List<OemApp> SelectedOemApps()
        {
            var list = new List<OemApp>();
            foreach (var a in oemApps) if (a.IsSelected && a.CanRemove) list.Add(a);
            return list;
        }
    }
}
