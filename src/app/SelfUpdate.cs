// Freshkit - updates itself from its own GitHub releases. No UI code here: MainUi.SelfUpdate.cs shows the banner and asks.
// The EXE is replaced in place (same path and name) by renaming, which Windows allows while it is running.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Threading;

namespace Freshkit
{
    internal sealed class SelfRelease
    {
        public string Version, Url, Sha256;
        public bool IsNewer;
    }

    internal static class SelfUpdate
    {
        public const string Repo = "Nimloft/Freshkit", AssetName = "Freshkit.exe";
        const long MaxBytes = 100L * 1024 * 1024;

        // Test stand-ins (always null in the app).
        internal static Func<SelfRelease> CheckHook;
        internal static Func<SelfRelease, string> DownloadHook; // -> path of the new EXE
        internal static string ExePathOverride;
        internal static Action CloseHook;

        public static string ExePath { get { return ExePathOverride ?? typeof(SelfUpdate).Assembly.Location; } }
        public static string CurrentVersion { get { return typeof(SelfUpdate).Assembly.GetName().Version.ToString(3); } }

        /// The latest published release. Throws when GitHub can't be read or the release has no verifiable Freshkit.exe.
        public static SelfRelease Check()
        {
            if (CheckHook != null) return CheckHook();
            return FromRelease(Sources.GitHubLatest(Repo, true), CurrentVersion);
        }

        internal static SelfRelease FromRelease(Sources.GitHubRelease release, string current)
        {
            string sha;
            if (release == null) throw new InvalidDataException("No published release was found.");
            string name = release.Assets.Find(a => a.Equals(AssetName, StringComparison.OrdinalIgnoreCase));
            if (name == null || !release.Digests.TryGetValue(name, out sha)) throw new InvalidDataException("The latest release has no " + AssetName + " with a SHA-256 checksum.");
            return new SelfRelease { Version = release.Tag.TrimStart('v', 'V'), Sha256 = sha, IsNewer = Data.IsNewerRelease(release.Tag, current),
                Url = "https://github.com/" + Repo + "/releases/download/" + Uri.EscapeDataString(release.Tag) + "/" + Uri.EscapeDataString(name) };
        }

        /// Downloads the release to a temporary folder and returns the file, once it matches GitHub's checksum and is Freshkit at that version.
        public static string Download(SelfRelease release, Action<int> percent)
        {
            if (DownloadHook != null) return DownloadHook(release);
            Data.EnsureModernTls();
            string folder = Path.Combine(Path.GetTempPath(), "Freshkit-update-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            string file = Path.Combine(folder, AssetName);
            try
            {
                var request = (HttpWebRequest)WebRequest.Create(release.Url);
                request.UserAgent = "Freshkit"; request.Timeout = 30000; request.ReadWriteTimeout = 30000;
                using (var response = (HttpWebResponse)request.GetResponse())
                {
                    if (!TrustedHost(response.ResponseUri)) throw new InvalidDataException("Unexpected download location: " + response.ResponseUri.Host);
                    long total = response.ContentLength, done = 0; int last = -1;
                    using (Stream from = response.GetResponseStream()) using (Stream to = File.Create(file))
                    {
                        var buffer = new byte[81920]; int n;
                        while ((n = from.Read(buffer, 0, buffer.Length)) > 0)
                        {
                            done += n; if (done > MaxBytes) throw new InvalidDataException("The download is larger than expected.");
                            to.Write(buffer, 0, n);
                            int now = total > 0 ? (int)(done * 100 / total) : 0;
                            if (percent != null && now != last) { last = now; percent(now); }
                        }
                    }
                }
                Verify(file, release);
                return file;
            }
            catch { DeleteDownload(file); throw; }
        }

        internal static bool TrustedHost(Uri uri)
        {
            return uri.Scheme == "https" && (uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase) || uri.Host.EndsWith(".githubusercontent.com", StringComparison.OrdinalIgnoreCase));
        }

        internal static void Verify(string file, SelfRelease release)
        {
            string actual;
            using (var hash = SHA256.Create()) using (Stream s = File.OpenRead(file)) actual = BitConverter.ToString(hash.ComputeHash(s)).Replace("-", "");
            if (!actual.Equals(release.Sha256, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("The download doesn't match GitHub's SHA-256 checksum.");
            var info = FileVersionInfo.GetVersionInfo(file);
            if (info.ProductName != "Freshkit" || Data.CompareVersions(info.FileVersion, release.Version) != 0) throw new InvalidDataException("The download isn't Freshkit " + release.Version + ".");
        }

        /// Swaps the EXE at exePath for the downloaded one. The running copy stays beside it as .old until the next start.
        public static void Install(string file, string exePath)
        {
            string next = exePath + ".new", old = exePath + ".old";
            try
            {
                File.Copy(file, next, true);
                if (File.Exists(old)) File.Delete(old);
                File.Move(exePath, old);
                try { File.Move(next, exePath); }
                catch { File.Move(old, exePath); throw; }
            }
            finally { try { if (File.Exists(next)) File.Delete(next); } catch (IOException) { } catch (UnauthorizedAccessException) { } DeleteDownload(file); }
        }

        static void DeleteDownload(string file)
        {
            string folder = Path.GetDirectoryName(file);
            if (!Path.GetFileName(folder).StartsWith("Freshkit-update-", StringComparison.Ordinal)) return;
            try { Directory.Delete(folder, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        /// One window at a time. Right after an update, waits for the previous version to close instead of giving up.
        public static bool TakeTurn(Mutex mutex)
        {
            try { return mutex.WaitOne(File.Exists(ExePath + ".old") ? 15000 : 0); }
            catch (AbandonedMutexException) { return true; }
        }

        /// Removes the previous version once it has closed.
        public static void RemovePrevious()
        {
            string old = ExePath + ".old";
            for (int i = 0; i < 20 && File.Exists(old); i++)
            {
                try { File.Delete(old); return; } catch (IOException) { } catch (UnauthorizedAccessException) { }
                Thread.Sleep(500);
            }
        }
    }
}
