// Freshkit - preinstalled manufacturer and trial apps (HP, Dell, Lenovo, Acer, ASUS, McAfee, Norton...).
// Detection is read-only. Only apps with a silent uninstall (MSI, a QuietUninstallString or a Store-style package)
// can be selected; the elevated job re-reads each entry before removing it.
using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Freshkit
{
    internal sealed class OemEntry { public string Name, Publisher, UninstallString, QuietUninstallString, RegistryPath; }

    public sealed class OemApp : Notifier
    {
        bool selected;
        public string Id { get; set; }        // "uninstall:<hive|view|key>" or "appx:<package name>"
        public string Name { get; set; }
        public string Maker { get; set; }
        public string Note { get; set; }
        public string Kind { get; set; }      // uninstall | appx
        public string Target { get; set; }    // registry path (hive|view|key) or package name
        public bool CanRemove { get; set; }
        public string Detail { get { return Maker + (CanRemove ? "" : " · no silent uninstall: remove it in Settings › Apps") + (string.IsNullOrEmpty(Note) ? "" : " · " + Note); } }
        public bool IsSelected { get { return selected; } set { if (selected == value || (value && !CanRemove)) return; selected = value; Raise("IsSelected"); if (Changed != null) Changed(); } }
        public Action Changed;
    }

    internal static class OemApps
    {
        sealed class Rule { public string Maker, Names, Appx, Note; }

        // Names: regex on the uninstall DisplayName. Appx: package-name prefixes (before the version).
        // Deliberately absent: drivers, hotkey/Fn-key utilities and printer apps (HP Smart), which hardware needs.
        static readonly Rule[] Rules =
        {
            new Rule { Maker = "HP", Names = @"^HP (Wolf Security|Security Update Service|Support Assistant|Sure Run|Sure Recover|Sure Sense|Connection Optimizer|Documentation|Audio Switch|JumpStart|Notifications|Privacy Settings|System Default Settings|Client Security Manager|Insights|QuickDrop|Easy Clean|PC Hardware Diagnostics Windows)\b",
                Appx = "AD2F1837.myHP AD2F1837.HPSupportAssistant AD2F1837.HPPrivacySettings AD2F1837.HPQuickDrop AD2F1837.HPEasyClean AD2F1837.HPPCHardwareDiagnosticsWindows AD2F1837.HPSystemInformation AD2F1837.HPJumpStarts AD2F1837.HPInsights" },
            new Rule { Maker = "Dell", Names = @"^Dell (SupportAssist|Digital Delivery|Optimizer|Customer Connect|Mobile Connect|Power Manager|Peripheral Manager|Pair|Core Services)\b",
                Appx = "DellInc.DellSupportAssistforPCs DellInc.DellDigitalDelivery DellInc.DellOptimizer DellInc.DellCustomerConnect DellInc.PartnerPromo DellInc.DellPowerManager" },
            new Rule { Maker = "Dell", Names = @"^Dell (Update|Command \| Update)\b", Appx = "DellInc.DellUpdate DellInc.DellCommandUpdate", Note = "updates Dell drivers and BIOS; keep it if you use it" },
            new Rule { Maker = "Lenovo", Names = @"^Lenovo (Now|Welcome|Smart Appearance|Smart Meeting|Commercial Vantage)\b", Appx = "E046963F.LenovoSettingsforEnterprise" },
            new Rule { Maker = "Lenovo", Names = @"^Lenovo Vantage\b", Appx = "E046963F.LenovoCompanion", Note = "controls battery conservation and fan modes on some models" },
            new Rule { Maker = "Acer", Names = @"^Acer (Care Center|Jumpstart|Portal|Collection|Product Registration|Quick Access|Configuration Manager|UEIP Framework|Registration|User Experience Improvement Program)\b",
                Appx = "AcerIncorporated.AcerCareCenterS AcerIncorporated.AcerCollectionS AcerIncorporated.AcerRegistration AcerIncorporated.UserExperienceImprovementProgram AcerIncorporated.AcerJumpstart AcerIncorporated.AcerPortal" },
            new Rule { Maker = "ASUS", Names = @"^(ASUS GiftBox|ASUS Live Update|ASUS Business Manager)\b", Appx = "B9ECED6F.ASUSGiftBox" },
            new Rule { Maker = "ASUS", Names = @"^MyASUS\b", Appx = "B9ECED6F.ASUSPCAssistant", Note = "sets battery charge limits and fan profiles on some models" },
            new Rule { Maker = "McAfee (trial)", Names = @"^McAfee\b", Appx = "5A894077.McAfeeSecurity" },
            new Rule { Maker = "Norton (trial)", Names = @"^Norton (360|Security|Online Backup|Utilities)\b" },
            new Rule { Maker = "Preinstalled offer", Names = @"^(WildTangent Games|Dropbox (25 GB|Promotion|Offer))\b", Appx = "WildTangentGames. PricelinePartnerNetwork.Booking.com Amazon.com.Amazon" },
        };

        public static List<OemApp> Detect(IEnumerable<OemEntry> entries, IEnumerable<string> appxNames)
        {
            var found = new List<OemApp>(); var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var e in entries)
            {
                if (string.IsNullOrWhiteSpace(e.Name)) continue;
                foreach (var rule in Rules)
                {
                    if (!Regex.IsMatch(e.Name.Trim(), rule.Names, RegexOptions.IgnoreCase)) continue;
                    bool msi = Regex.IsMatch(e.UninstallString ?? "", @"(?i)msiexec(\.exe)?""?\s+/[IX]\s*\{[0-9A-F-]{36}\}");
                    if (!seen.Add("uninstall:" + e.Name.Trim())) break;
                    found.Add(new OemApp { Id = "uninstall:" + e.RegistryPath, Name = e.Name.Trim(), Maker = rule.Maker, Note = rule.Note, Kind = "uninstall", Target = e.RegistryPath, CanRemove = msi || !string.IsNullOrWhiteSpace(e.QuietUninstallString) });
                    break;
                }
            }
            foreach (string full in appxNames)
            {
                string name = full.Split('_')[0];
                foreach (var rule in Rules)
                {
                    if (rule.Appx == null) continue;
                    bool match = false;
                    foreach (string prefix in rule.Appx.Split(' ')) if (prefix.Length > 0 && name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) match = true;
                    if (!match) continue;
                    if (seen.Add("appx:" + name)) found.Add(new OemApp { Id = "appx:" + name, Name = name, Maker = rule.Maker, Note = rule.Note, Kind = "appx", Target = name, CanRemove = true });
                    break;
                }
            }
            found.Sort((a, b) => string.Compare(a.Maker + a.Name, b.Maker + b.Name, StringComparison.OrdinalIgnoreCase));
            return found;
        }

        /// Read-only: uninstall entries from both hives and views, and this user's installed package names.
        public static List<OemApp> Scan()
        {
            var entries = new List<OemEntry>();
            foreach (RegistryHive hive in new[] { RegistryHive.LocalMachine, RegistryHive.CurrentUser })
                foreach (RegistryView view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
                {
                    try
                    {
                        using (var root = RegistryKey.OpenBaseKey(hive, view))
                        using (var keys = root.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"))
                        {
                            if (keys == null) continue;
                            foreach (string sub in keys.GetSubKeyNames())
                                using (var key = keys.OpenSubKey(sub))
                                {
                                    if (key == null || key.GetValue("SystemComponent") is int && (int)key.GetValue("SystemComponent") == 1) continue;
                                    entries.Add(new OemEntry { Name = key.GetValue("DisplayName") as string, Publisher = key.GetValue("Publisher") as string, UninstallString = key.GetValue("UninstallString") as string, QuietUninstallString = key.GetValue("QuietUninstallString") as string, RegistryPath = hive + "|" + view + "|" + sub });
                                }
                        }
                    }
                    catch (Exception) { }
                }
            var appx = new List<string>();
            try
            {
                using (var repo = Registry.CurrentUser.OpenSubKey(@"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages"))
                    if (repo != null) appx.AddRange(repo.GetSubKeyNames());
            }
            catch (Exception) { }
            return Detect(entries, appx);
        }

        /// Entries for the elevated job: kind, target and display name only (the job re-reads the uninstall entry).
        public static List<Dictionary<string, object>> JobEntries(IEnumerable<OemApp> apps)
        {
            var list = new List<Dictionary<string, object>>();
            foreach (var a in apps) if (a.IsSelected && a.CanRemove) list.Add(new Dictionary<string, object> { { "Kind", a.Kind }, { "Target", a.Target }, { "Name", a.Name } });
            return list;
        }
    }
}
