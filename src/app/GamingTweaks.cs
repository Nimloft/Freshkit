// Freshkit - gaming tweaks that Win11Debloat doesn't have. They travel with the Win11Debloat switches
// (as -Freshkit... arguments); Job.ps1 applies them itself and TweakState.ps1 detects them (read-only).
using System;
using System.Collections.Generic;

namespace Freshkit
{
    internal sealed class GamingTweak { public string Id, Label, Tooltip; }

    internal static class GamingTweaks
    {
        public const string CategoryId = "Gaming";

        /// Win11Debloat features shown in the Gaming section instead of their own category.
        public static readonly string[] VendorFeatures = { "DisableGameBarIntegration", "DisableMouseAcceleration" };

        public static readonly List<GamingTweak> All = new List<GamingTweak>
        {
            new GamingTweak { Id = "FreshkitGameMode", Label = "Turn on Game Mode",
                Tooltip = "Windows prioritises the game you're playing and holds back Windows Update installs and notifications while it runs." },
            new GamingTweak { Id = "FreshkitGpuScheduling", Label = "Turn on hardware-accelerated GPU scheduling",
                Tooltip = "Lets the graphics card manage its own memory scheduling, which can lower latency. Needs a supported GPU and driver; takes effect after a restart." },
            new GamingTweak { Id = "FreshkitHighPerformancePower", Label = "Use the High performance power plan",
                Tooltip = "Keeps the processor at full speed instead of saving power. Best on desktops; laptops use more battery. If Windows hides the plan, Freshkit restores it first." },
        };

        public static bool IsGaming(string featureId)
        {
            return featureId != null && featureId.StartsWith("Freshkit", StringComparison.OrdinalIgnoreCase) && All.Exists(g => g.Id.Equals(featureId, StringComparison.OrdinalIgnoreCase));
        }
    }
}
