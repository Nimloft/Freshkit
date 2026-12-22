// Freshkit - offers a new version of Freshkit itself: a banner after a quiet check on start, and a check on Updates.
using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Controls;

namespace Freshkit
{
    internal sealed partial class MainUi
    {
        SelfRelease selfRelease;
        bool selfUpdateBusy;

        void InitSelfUpdate()
        {
            Get<TextBlock>("SelfUpdateStatus").Text = "Version " + SelfUpdate.CurrentVersion;
            Click("BtnSelfUpdateCheck", delegate { CheckSelfUpdate(true); });
            Click("BtnSelfUpdate", delegate { ConfirmSelfUpdate(); });
            Click("BtnSelfUpdateNotes", delegate { OpenReleaseNotes(); });
            Click("BtnSelfUpdateLater", delegate { Get<Border>("UpdateBanner").Visibility = Visibility.Collapsed; });
        }

        /// asked: the person pressed Check, so failures are shown. The check on start stays quiet.
        void CheckSelfUpdate(bool asked)
        {
            if (selfUpdateBusy) return;
            selfUpdateBusy = true;
            Get<Button>("BtnSelfUpdateCheck").IsEnabled = false;
            if (asked) Get<TextBlock>("SelfUpdateStatus").Text = "Checking GitHub…";
            new Thread(delegate ()
            {
                SelfRelease found = null; string error = null;
                try { found = SelfUpdate.Check(); } catch (Exception ex) { error = ex.Message; }
                Ui(delegate
                {
                    selfUpdateBusy = false;
                    Get<Button>("BtnSelfUpdateCheck").IsEnabled = true;
                    string version = "Version " + SelfUpdate.CurrentVersion;
                    if (error != null) { Get<TextBlock>("SelfUpdateStatus").Text = asked ? version + ". Couldn't check for a new version: " + error : version; return; }
                    if (!found.IsNewer) { Get<TextBlock>("SelfUpdateStatus").Text = version + " is the latest"; return; }
                    selfRelease = found;
                    Get<TextBlock>("SelfUpdateStatus").Text = version + ". Freshkit " + found.Version + " is available";
                    Get<TextBlock>("UpdateBannerTitle").Text = "Freshkit " + found.Version + " is available";
                    Get<Border>("UpdateBanner").Visibility = Visibility.Visible;
                });
            }) { IsBackground = true }.Start();
        }

        bool SetupActive { get { return running || Get<Border>("ResumeBanner").Visibility == Visibility.Visible; } }

        void ConfirmSelfUpdate()
        {
            if (selfRelease == null || selfUpdateBusy) return;
            if (SetupActive) { Info("Finish setup first", "Freshkit can update once the current setup or task has finished."); return; }
            Confirm("Update to Freshkit " + selfRelease.Version + "?", "Freshkit downloads the new version from GitHub, checks it, replaces " + Path.GetFileName(SelfUpdate.ExePath) +
                " and reopens. Your current selections aren't kept, so export a recipe first if you need them.", "Update and reopen", RunSelfUpdate);
        }

        void RunSelfUpdate()
        {
            SelfRelease release = selfRelease;
            selfUpdateBusy = true;
            Get<Button>("BtnSelfUpdate").IsEnabled = false;
            Action<int> progress = delegate (int p) { Ui(delegate { Get<TextBlock>("UpdateBannerTitle").Text = "Downloading Freshkit " + release.Version + "  " + p + "%"; }); };
            progress(0);
            new Thread(delegate ()
            {
                string file = null, error = null;
                try { file = SelfUpdate.Download(release, progress); } catch (Exception ex) { error = ex.Message; }
                Ui(delegate
                {
                    selfUpdateBusy = false;
                    Get<Button>("BtnSelfUpdate").IsEnabled = true;
                    Get<TextBlock>("UpdateBannerTitle").Text = "Freshkit " + release.Version + " is available";
                    if (error == null && SetupActive) error = "A setup or task started during the download. Update again when it has finished.";
                    if (error == null)
                        try { SelfUpdate.Install(file, SelfUpdate.ExePath); }
                        catch (Exception ex) { error = "Freshkit couldn't replace its file: " + ex.Message; }
                    if (error != null) { SelfUpdateFailed(error); return; }
                    try { Host.Launch(new ProcessStartInfo(SelfUpdate.ExePath) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(SelfUpdate.ExePath) }); }
                    catch (Exception ex) { Info("Freshkit was updated", "Close Freshkit and open it again to use " + release.Version + ". " + ex.Message); return; }
                    if (SelfUpdate.CloseHook != null) SelfUpdate.CloseHook(); else Window.Close();
                });
            }) { IsBackground = true }.Start();
        }

        void SelfUpdateFailed(string error)
        {
            Log("Freshkit update failed: " + error);
            ShowDialog("Freshkit wasn't updated", error + "\n\nThis version still works. You can also download the new one from GitHub.", "Open download page", "Close", OpenReleaseNotes);
        }

        void OpenReleaseNotes()
        {
            try { Host.Open(Publisher.Releases + "/latest"); } catch (Exception ex) { Info("Couldn't open the page", ex.Message); }
        }
    }
}
