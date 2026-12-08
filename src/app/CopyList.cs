// Freshkit - Copy this PC: turns everything Windows lists as installed into the apps a person chose to install.
// Windows parts, app dependencies and drivers are set aside (with the reason), runtimes become one row each,
// and the same app found through several sources becomes one row. No UI code; nothing here reads the PC.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Freshkit
{
    internal sealed class SetAside
    {
        public string Name, Reason;
    }

    internal static class CopyList
    {
        public const string WindowsPart = "Part of Windows or kept up to date by Windows";
        public const string Dependency = "Installed by the apps that need it";
        public const string Driver = "Driver software: the Drivers step installs current versions";
        public const string Game = "Games: reinstall them from their launcher, which finds the library folder again";

        const RegexOptions Ci = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

        static readonly Regex WindowsIds = new Regex(@"^winget:Microsoft\.(WindowsAppRuntime|UI\.Xaml|VCLibs|AppInstaller|WindowsSDK|EdgeWebView2Runtime|Edge(Update)?|OneDrive|GameInput|DirectX|UpdateHealthTools|WindowsPCHealthCheck|NET\.Native|DesktopAppInstaller|StorePurchaseApp)\b", Ci);
        static readonly Regex WindowsNames = new Regex(
            @"^(Microsoft\.)?(WindowsAppRuntime|UI\.Xaml|VCLibs|NET\.Native)\b|^Microsoft Windows App Runtime|^Windows App Runtime|^App Installer$" +
            @"|^Microsoft (Edge|Edge Update|Edge WebView2 Runtime|OneDrive|Update Health Tools|GameInput|Teams Meeting Add-in for Microsoft Office)\b" +
            @"|^Outlook for Windows$|^Windows PC Health Check|^Microsoft Windows Application Compatibility|^(Security )?Update for |^Microsoft Store$|^Xbox\b|^Gaming Services$|^Windows Driver Package\b", Ci);
        static readonly Regex DependencyNames = new Regex(
            @"^Windows (SDK|Software Development Kit|App Certification Kit|Driver Kit|Assessment|Desktop Extension SDK|IoT Extension SDK|Mobile Extension SDK|Team Extension SDK)\b" +
            @"|^(Universal (CRT|General MIDI)|Kits Configuration Installer|WinRT Intellisense|MSI Development Tools|Application Verifier|SDK ARM|Windows Simulator)\b|^vs_|^icecap_|^IntelliTraceProfilerProxy" +
            @"|^Microsoft Visual Studio (Installer|Setup Configuration|Setup WMI Provider)|^Visual Studio (Installer|Setup)\b|^Microsoft (DCF|TestPlatform|NetStandard|Windows Desktop Targeting Pack|\.NET (Host|Targeting Pack|Toolset|Templates|AppHost|Workload|Native))" +
            @"|Maintenance Service$|^Mozilla Maintenance|^Google Update|^Java( \d+)? Auto Updater|^Adobe (Refresh Manager|Genuine Service|Acrobat Update Service)|^Apple (Mobile Device Support|Application Support|Software Update)|^Bonjour$" +
            @"|^Steamworks Common Redistributables|^Epic Online Services|^Python Launcher$|^Python \d[\d.]* (Add to Path|Core Interpreter|Development Libraries|Documentation|Executables|pip Bootstrap|Standard Library|Tcl/Tk Support|Test Suite|Utility Scripts)\b" +
            @"|^Microsoft Update Health Tools|^Office 16 Click-to-Run|^Microsoft Office (Click-to-Run|.*Language Pack)|^Teams Machine-Wide Installer$", Ci);
        static readonly Regex DriverNames = new Regex(
            @"^(AMD|NVIDIA|Intel(\(R\))?|Realtek|Dolby|Synaptics|ELAN|Killer|Qualcomm|MediaTek|Broadcom)\b.*\b(Chipset|Drivers?|Install Manager|Graphics|Audio|PhysX|Control Panel|Management Engine|Serial IO|Rapid Storage|Bluetooth|Wi-?Fi|Wireless|USB|Software|FrameView|Ethernet|LAN|Optane|Dynamic( Tuning| Platform)|Platform|Display|Arc Control|Telemetry|Install|Setup|Updater?|Utility|HDMI)\b" +
            @"|^NVIDIA (App|Graphics|HD Audio|PhysX|FrameView|USBC|Container|Backend|Update)\b|^AMD (Software|Chipset)", Ci);

        static readonly Regex GameUninstall = new Regex(@"steam://uninstall/|com\.epicgames\.launcher://|uplay://uninstall|amazon-games://uninstall|\\goggame-\d+\.(ico|exe)|GalaxyClient.*/gameId=", Ci);
        static readonly Regex VcKeys = new Regex(@"^(vcredist|winget:Microsoft\.VCRedist\.)", Ci);
        static readonly Regex VcNames = new Regex(@"^(Microsoft )?Visual C\+\+ (\d{4}|runtimes|20\d\d-20\d\d)|^Microsoft Visual C\+\+ .*(Redistributable|Runtime)", Ci);
        static readonly Regex DotNetKeys = new Regex(@"^(dotnet-[\d.]+-(desktopruntime|aspnetruntime|runtime)|dotnet-desktopruntime|winget:Microsoft\.(DotNet\.(DesktopRuntime|Runtime|AspNetCore|HostingBundle)|WindowsDesktopRuntime)\b)", Ci);
        static readonly Regex DotNetNames = new Regex(@"^(Microsoft )?(Windows Desktop Runtime|\.NET (Desktop )?Runtime|ASP\.NET Core (Runtime|Shared Framework|\d)|\.NET Core Runtime|Microsoft \.NET Runtime)\b", Ci);

        /// Why an app isn't worth installing on the new PC, or null when it is.
        internal static string Reason(CaptureChoice choice)
        {
            string key = choice.PackageKey ?? "", name = choice.Name ?? "";
            if (WindowsIds.IsMatch(key) || WindowsNames.IsMatch(name)) return WindowsPart;
            if (DriverNames.IsMatch(name)) return Driver;
            if (DependencyNames.IsMatch(name)) return Dependency;
            var record = choice.Record;
            if (string.IsNullOrEmpty(choice.PackageKey) && record != null &&
                (GameUninstall.IsMatch(record.UninstallString ?? "") || (record.RegistryPath ?? "").Contains("|Steam App ") || (record.InstallLocation ?? "").IndexOf(@"\steamapps\common\", StringComparison.OrdinalIgnoreCase) >= 0))
                return Game;
            return null;
        }

        static bool IsVc(CaptureChoice c) { return VcKeys.IsMatch(c.PackageKey ?? "") || VcNames.IsMatch(c.Name ?? ""); }
        static bool IsDotNet(CaptureChoice c) { return DotNetKeys.IsMatch(c.PackageKey ?? "") || DotNetNames.IsMatch(c.Name ?? ""); }

        /// Name used to spot the same app found twice: no version, architecture, language or LTS/Current channel.
        internal static string SameAppToken(string name)
        {
            string value = Regex.Replace(name ?? "", @"\s+-\s+[a-z]{2}(-[a-z]{2})?$", "", Ci);
            value = Regex.Replace(value, @"\b(LTS|Current|Latest)\b", " ", Ci);
            value = Regex.Replace(value, @"\b(x64|x86|64-bit|32-bit|arm64)\b", " ", Ci);
            return StartupApps.Token(value);
        }

        static int Rank(CaptureChoice c, HashSet<string> catalogKeys)
        {
            if (string.IsNullOrEmpty(c.PackageKey)) return 3;
            if (catalogKeys.Contains(c.PackageKey)) return c.PackageKey.StartsWith("github:", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
            return 2;
        }

        static void Absorb(CaptureChoice parent, CaptureChoice child)
        {
            string label = child.Name + (string.IsNullOrEmpty(child.PackageKey) ? "" : " · " + child.PackageKey);
            if (!parent.Grouped.Contains(label, StringComparer.OrdinalIgnoreCase)) parent.Grouped.Add(label);
            foreach (string g in child.Grouped) if (!parent.Grouped.Contains(g, StringComparer.OrdinalIgnoreCase)) parent.Grouped.Add(g);
            if (parent.Record == null) parent.Record = child.Record;
        }

        /// The apps worth offering on the new PC, in name order. Everything left out goes to setAside.
        public static List<CaptureChoice> Tidy(List<CaptureChoice> choices, IEnumerable<string> catalogKeys, List<SetAside> setAside)
        {
            var catalog = new HashSet<string>(catalogKeys ?? new string[0], StringComparer.OrdinalIgnoreCase);
            var apps = new List<CaptureChoice>();
            var vc = new List<CaptureChoice>();
            var dotnet = new List<CaptureChoice>();
            foreach (var choice in choices)
            {
                if (!choice.IsApp) continue;
                if (IsVc(choice)) { vc.Add(choice); continue; }
                if (IsDotNet(choice)) { dotnet.Add(choice); continue; }
                string reason = Reason(choice);
                if (reason != null) { setAside.Add(new SetAside { Name = choice.Name, Reason = reason }); continue; }
                apps.Add(choice);
            }

            // Visual C++: one row. The catalog's all-versions package covers every year an app may need.
            if (vc.Count > 0)
            {
                CaptureChoice row;
                if (catalog.Contains("vcredist-all"))
                    row = new CaptureChoice { Name = "Visual C++ runtimes (all versions)", Detail = "vcredist-all", IsApp = true, Bundle = true, PackageKey = "vcredist-all", Apply = r => { if (!r.Apps.Contains("vcredist-all")) r.Apps.Add("vcredist-all"); } };
                else
                {
                    var packages = vc.FindAll(c => !string.IsNullOrEmpty(c.PackageKey));
                    if (packages.Count == 0) { foreach (var c in vc) setAside.Add(new SetAside { Name = c.Name, Reason = Dependency }); row = null; }
                    else row = new CaptureChoice { Name = "Visual C++ runtimes", Detail = packages.Count + " packages", IsApp = true, Bundle = true, Apply = r => { foreach (var p in packages) p.Apply(r); } };
                }
                if (row != null) { foreach (var c in vc) Absorb(row, c); row.Record = null; apps.Add(row); }
            }

            // .NET: one row with one package per runtime and major version; manual-only entries are left to the apps that need them.
            if (dotnet.Count > 0)
            {
                var packages = new List<CaptureChoice>();
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var c in dotnet.OrderBy(c => Rank(c, catalog)))
                {
                    if (string.IsNullOrEmpty(c.PackageKey)) continue;
                    string text = c.PackageKey + " " + c.Name;
                    string kind = Regex.IsMatch(text, "asp", Ci) ? "asp" : Regex.IsMatch(text, "desktop", Ci) ? "desktop" : "core";
                    Match major = Regex.Match(text, @"(?<![\d.])(\d{1,2})(?:\.0)?(?![\d])");
                    if (seen.Add(kind + (major.Success ? major.Groups[1].Value : "latest"))) packages.Add(c);
                }
                // "Latest" adds nothing when specific versions are kept.
                if (packages.Count > 1) packages.RemoveAll(p => p.PackageKey == "dotnet-desktopruntime");
                if (packages.Count == 0) foreach (var c in dotnet) setAside.Add(new SetAside { Name = c.Name, Reason = Dependency });
                else
                {
                    var row = new CaptureChoice { Name = ".NET runtimes", Detail = DotNetDetail(packages), IsApp = true, Bundle = true, Apply = r => { foreach (var p in packages) p.Apply(r); } };
                    foreach (var c in dotnet) Absorb(row, c);
                    row.Record = null;
                    apps.Add(row);
                }
            }

            // The same app found through several sources (a package and its uninstall entry, or LTS and Current builds of one install).
            apps = apps.OrderBy(c => Rank(c, catalog)).ThenBy(c => c.Name, StringComparer.OrdinalIgnoreCase).ToList();
            var kept = new List<CaptureChoice>();
            foreach (var choice in apps)
            {
                CaptureChoice parent = kept.FirstOrDefault(k => SameApp(k, choice));
                if (parent != null)
                {
                    // Sources disagree (an app that updates itself): neither version is shown or pinned.
                    if (!string.IsNullOrEmpty(choice.PackageKey) && !SameVersion(parent.Version, choice.Version)) parent.Version = null;
                    Absorb(parent, choice);
                }
                else kept.Add(choice);
            }
            kept.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
            setAside.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
            return kept;
        }

        static string DotNetDetail(List<CaptureChoice> packages)
        {
            var versions = new List<int>();
            bool asp = false, latest = false;
            foreach (var p in packages)
            {
                string text = p.PackageKey + " " + p.Name;
                if (Regex.IsMatch(text, "asp", Ci)) asp = true;
                Match major = Regex.Match(text, @"(?<![\d.])(\d{1,2})(?:\.0)?(?![\d])");
                if (major.Success) { int v = int.Parse(major.Groups[1].Value); if (!versions.Contains(v)) versions.Add(v); } else latest = true;
            }
            versions.Sort();
            string list = versions.Count == 0 ? "latest" : "versions " + string.Join(", ", versions.ConvertAll(v => v.ToString()).ToArray()) + (latest ? " and latest" : "");
            return list + (asp ? " (desktop and ASP.NET Core)" : "");
        }

        /// One app found twice: a package that leaves its version behind (Chocolatey records the version it installed),
        /// or a package and a longer uninstall name for the same install, such as "PuTTY" and "PuTTY release 0.85 (64-bit)".
        static bool SameApp(CaptureChoice kept, CaptureChoice choice)
        {
            if (choice.Record != null && ReferenceEquals(kept.Record, choice.Record)) return true;
            string a = SameAppToken(kept.Name), b = SameAppToken(choice.Name);
            if (a.Length < 3 || b.Length < 3) return false;
            if (a == b)
            {
                if (SameVersion(kept.Version, choice.Version)) return true;
                // Two packages from different sources are one app whose versions were recorded at different times.
                return !string.IsNullOrEmpty(kept.PackageKey) && !string.IsNullOrEmpty(choice.PackageKey) && Source(kept.PackageKey) != Source(choice.PackageKey);
            }
            string shorter = a.Length <= b.Length ? a : b, longer = a.Length <= b.Length ? b : a;
            if (!(shorter.Length >= 4 && longer.StartsWith(shorter, StringComparison.Ordinal) && string.IsNullOrEmpty(choice.PackageKey))) return false;
            if (ExactVersion(kept.Version, choice.Version)) return true;
            // Without versions to compare, the uninstall name must start with the whole app name: "Voicemeeter, The Virtual Mixing Console".
            bool unknown = !Regex.IsMatch(kept.Version ?? "", @"\d") || !Regex.IsMatch(choice.Version ?? "", @"\d");
            string name = (kept.Name ?? "").Trim();
            return unknown && name.Length >= 4 && (choice.Name ?? "").StartsWith(name, StringComparison.OrdinalIgnoreCase) &&
                Regex.IsMatch(choice.Name.Substring(name.Length), @"^(\s*[,:(]|\s+-\s)");
        }

        static string Source(string key)
        {
            int colon = key.IndexOf(':');
            return colon < 0 ? "choco" : key.Substring(0, colon).ToLowerInvariant();
        }

        static bool ExactVersion(string a, string b)
        {
            string x = Regex.Match(a ?? "", @"\d+(\.\d+)+").Value, y = Regex.Match(b ?? "", @"\d+(\.\d+)+").Value;
            return x.Length > 0 && x == y;
        }

        /// Versions that may be one install: either unknown, or the same major.minor.
        static bool SameVersion(string a, string b)
        {
            Func<string, string> part = v => Regex.Match(v ?? "", @"\d+(\.\d+)?").Value;
            string x = part(a), y = part(b);
            return x.Length == 0 || y.Length == 0 || x == y;
        }
    }
}
