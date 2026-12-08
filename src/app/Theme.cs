// Freshkit - follows Windows' app mode (Settings > Personalisation > Colours). Dark is the designed palette; light
// is derived from it at start-up, so nothing is stored. Colours keep their hue: neutrals and tinted backgrounds flip
// lightness, and accents are darkened enough to stay readable on light backgrounds.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Freshkit
{
    internal static class Theme
    {
        static bool? light;
        /// Set by tests to render a theme; otherwise read once from Windows.
        public static bool? Override;
        public static bool Light
        {
            get
            {
                if (Override.HasValue) return Override.Value;
                if (!light.HasValue) light = WindowsUsesLightApps();
                return light.Value;
            }
        }

        static bool WindowsUsesLightApps()
        {
            try
            {
                using (var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                {
                    object v = key == null ? null : key.GetValue("AppsUseLightTheme");
                    return v is int && (int)v == 1;
                }
            }
            catch { return false; }
        }

        // Pairs that must keep their contrast relationship: the teal accent and the dark text on it.
        static readonly Dictionary<string, string> Fixed = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "2DD4BF", "0B7A6E" }, { "5EEAD4", "0D766B" }, { "2A8F84", "096A60" }, { "26786F", "5FB8AE" },
            { "042F2A", "FFFFFF" }, { "0B0D10", "FFFFFF" },
            { "101319", "F3F6FC" }, { "171D27", "EAF0FA" }, { "151A23", "FFFFFF" },
            { "131925", "F0F4FB" }, { "222B3B", "E5ECF9" }, { "2B3445", "D7E1F0" },
            { "EEF2FA", "18233A" }, { "BAC7DC", "41516A" }, { "93A2BB", "536580" },
            { "ADC3FF", "244BAA" }, { "C6D6FF", "1C3E94" }, { "182644", "FFFFFF" },
            { "1C2943", "E6EEFF" }, { "243451", "E7EEFF" },
            // Brand palette (teal and sky from the logo): darker in light mode so white text stays readable on it.
            { "99F6E4", "0B5F56" }, { "7DD3FC", "0369A1" }, { "BAE6FD", "075985" },
            { "10302C", "DDF5F1" }, { "14302D", "CDEFE9" }, { "0C1117", "F6F8FB" },
            { "6B7B98", "607493" }, { "49566F", "A9B8D0" }, { "7987A4", "879BB9" },
        };

        /// Maps a #RRGGBB or #AARRGGBB colour for the current theme (unchanged in dark).
        public static string Map(string hex) { return Light ? ToLight(hex) : hex; }

        public static string ToLight(string hex)
        {
            string h = hex.TrimStart('#');
            if (h.Length != 6 && h.Length != 8) return hex;
            string alpha = h.Length == 8 ? h.Substring(0, 2) : "", rgb = h.Substring(h.Length - 6);
            // Translucent black overlays (dialog scrims) stay dark.
            if (alpha.Length > 0 && alpha != "FF" && rgb.StartsWith("0", StringComparison.Ordinal)) return hex;
            string mapped;
            if (!Fixed.TryGetValue(rgb, out mapped)) mapped = Invert(rgb);
            return "#" + alpha + mapped;
        }

        static string Invert(string rgb)
        {
            double r = int.Parse(rgb.Substring(0, 2), NumberStyles.HexNumber) / 255.0, g = int.Parse(rgb.Substring(2, 2), NumberStyles.HexNumber) / 255.0, b = int.Parse(rgb.Substring(4, 2), NumberStyles.HexNumber) / 255.0;
            double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), l = (max + min) / 2, s = 0, hue = 0, d = max - min;
            if (d > 0)
            {
                s = l > 0.5 ? d / (2 - max - min) : d / (max + min);
                hue = max == r ? (g - b) / d + (g < b ? 6 : 0) : max == g ? (b - r) / d + 2 : (r - g) / d + 4;
                hue /= 6;
            }
            double nl;
            if (s < 0.3) nl = l < 0.5 ? 1 - l * 0.45 : 0.08 + (1 - l) * 0.85;   // neutrals and blue-greys: dark surfaces -> near white, light text -> near black
            else if (l < 0.35) { nl = 0.95 - l * 0.3; s = Math.Min(s, 0.55); }   // tinted dark backgrounds -> pale tints
            else nl = Math.Min(l, 0.26);                                            // accents and coloured text -> darker
            nl = Math.Max(0, Math.Min(1, nl));
            double q = nl < 0.5 ? nl * (1 + s) : nl + s - nl * s, p = 2 * nl - q;
            return Hex(HueToRgb(p, q, hue + 1.0 / 3)) + Hex(HueToRgb(p, q, hue)) + Hex(HueToRgb(p, q, hue - 1.0 / 3));
        }

        static double HueToRgb(double p, double q, double t)
        {
            if (t < 0) t += 1; if (t > 1) t -= 1;
            if (t < 1.0 / 6) return p + (q - p) * 6 * t;
            if (t < 0.5) return q;
            if (t < 2.0 / 3) return p + (q - p) * (2.0 / 3 - t) * 6;
            return p;
        }

        static string Hex(double v) { return ((int)Math.Round(v * 255)).ToString("X2"); }

        /// Rewrites every #RRGGBB / #AARRGGBB literal in XAML for the current theme.
        public static string ApplyToXaml(string xaml)
        {
            if (!Light) return xaml;
            return Regex.Replace(xaml, @"(?<=[""\s>])#(?:[0-9A-Fa-f]{8}|[0-9A-Fa-f]{6})(?=[""\s<])", m => ToLight(m.Value));
        }
    }
}
