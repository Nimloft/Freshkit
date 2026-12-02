// Freshkit - a one-page HTML summary of a finished setup that people can keep or share when asking for help.
using System;
using System.Collections.Generic;
using System.Net;
using System.Text;

namespace Freshkit
{
    internal static class SetupReport
    {
        /// Replaces this PC's user folder, user name and computer name so a shared report doesn't identify anyone.
        public static string Redact(string text, string userProfile, string userName, string machineName)
        {
            if (string.IsNullOrEmpty(text)) return "";
            if (!string.IsNullOrEmpty(userProfile)) text = Replace(text, userProfile.TrimEnd('\\'), "%USERPROFILE%");
            if (!string.IsNullOrEmpty(userName) && userName.Length >= 3) text = Replace(text, userName, "<user>");
            if (!string.IsNullOrEmpty(machineName) && machineName.Length >= 3) text = Replace(text, machineName, "<this PC>");
            return text;
        }

        static string Replace(string text, string find, string with)
        {
            var sb = new StringBuilder(); int at = 0;
            while (true)
            {
                int i = text.IndexOf(find, at, StringComparison.OrdinalIgnoreCase);
                if (i < 0) { sb.Append(text, at, text.Length - at); return sb.ToString(); }
                sb.Append(text, at, i - at).Append(with); at = i + find.Length;
            }
        }

        public static string Html(RunSnapshot run, List<SetupStage> stages, AuditReport verification, DateTime when, string version, Func<string, string> redact)
        {
            Func<string, string> e = s => WebUtility.HtmlEncode(redact(s ?? ""));
            var h = new StringBuilder();
            h.Append("<!DOCTYPE html><html lang=\"en\"><head><meta charset=\"utf-8\"><title>Freshkit setup report</title><style>")
             .Append("body{font-family:Segoe UI,system-ui,sans-serif;max-width:900px;margin:32px auto;padding:0 20px;color:#1f2328}")
             .Append("h1{font-size:24px;margin-bottom:4px}h2{font-size:17px;margin-top:28px}.muted{color:#656d76}")
             .Append("table{border-collapse:collapse;width:100%;font-size:14px}td,th{text-align:left;padding:6px 8px;border-bottom:1px solid #d0d7de;vertical-align:top}")
             .Append(".Installed,.Done,.Verified{color:#1a7f37}.Failed,.Missing,.Different,.Attention{color:#cf222e}.Skipped,.Unknown,.Pending{color:#9a6700}")
             .Append("</style></head><body>");
            h.Append("<h1>Freshkit setup report</h1><p class=\"muted\">").Append(e(when.ToString("d MMMM yyyy, HH:mm"))).Append(" · Freshkit ").Append(e(version)).Append("</p>");
            if (run != null)
                h.Append("<p><strong>").Append(run.Ok).Append(" installed · ").Append(run.Bad).Append(" failed · ").Append(run.Skip).Append(" skipped")
                 .Append(run.Queue > 0 ? " · " + run.Queue + " not reached" : "").Append("</strong>").Append(string.IsNullOrEmpty(run.Failure) ? "" : "<br>" + e(run.Failure)).Append("</p>");
            if (stages != null && stages.Count > 0)
            {
                h.Append("<h2>Stages</h2><table><tr><th>Stage</th><th>Result</th><th>Detail</th></tr>");
                foreach (var s in stages) h.Append("<tr><td>").Append(e(s.Name)).Append("</td><td class=\"").Append(e(s.Status)).Append("\">").Append(e(s.Status)).Append("</td><td>").Append(e(s.Detail)).Append("</td></tr>");
                h.Append("</table>");
            }
            if (run != null && run.Rows.Count > 0)
            {
                var rows = new List<RunRow>(run.Rows);
                rows.Sort((a, b) => Rank(a).CompareTo(Rank(b)) != 0 ? Rank(a).CompareTo(Rank(b)) : string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
                h.Append("<h2>Apps and drivers</h2><table><tr><th>Name</th><th>Result</th><th>Detail</th></tr>");
                foreach (var r in rows)
                    h.Append("<tr><td>").Append(e(r.Name)).Append(r.Kind == "Driver" ? " <span class=\"muted\">(driver)</span>" : "").Append("</td><td class=\"").Append(e(r.Outcome)).Append("\">").Append(e(r.Outcome)).Append("</td><td>").Append(e(r.Detail)).Append("</td></tr>");
                h.Append("</table>");
            }
            if (verification != null && verification.Rows.Count > 0)
            {
                h.Append("<h2>Verification</h2><p>").Append(e(verification.Summary)).Append("</p>");
                var issues = verification.Rows.FindAll(r => r.Issue);
                if (issues.Count > 0)
                {
                    h.Append("<h3>Finish setup checklist</h3><table><tr><th>Item</th><th>Status</th><th>Detail</th><th>Next step</th></tr>");
                    foreach (var r in issues) h.Append("<tr><td>").Append(e(r.Name)).Append("</td><td class=\"").Append(e(r.Status)).Append("\">").Append(e(r.Status)).Append("</td><td>").Append(e(r.Detail)).Append("</td><td>").Append(e(r.NextStep)).Append("</td></tr>");
                    h.Append("</table>");
                }
            }
            h.Append("<p class=\"muted\">Detailed logs stay on the PC in %LOCALAPPDATA%\\Freshkit\\logs. This report leaves out the user name, the computer name and the user folder path.</p></body></html>");
            return h.ToString();
        }

        static int Rank(RunRow r) { return r.Outcome == "Failed" ? 0 : r.Outcome == "Skipped" ? 1 : r.Outcome == "Installed" ? 2 : 3; }
    }
}
