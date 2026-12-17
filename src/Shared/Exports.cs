using System;
using System.Collections.Generic;
using System.Data;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Windows.Forms;

namespace ViralVelocity.XrmTools.Shared
{
    public static class Csv
    {
        public static void Write(string path, DataTable table)
        {
            var sb = new StringBuilder();
            var cols = table.Columns.Cast<DataColumn>().Where(c => !c.ColumnName.StartsWith("_")).ToList();
            sb.AppendLine(string.Join(",", cols.Select(c => Escape(c.ColumnName))));
            foreach (DataRow r in table.Rows)
                sb.AppendLine(string.Join(",", cols.Select(c => Escape(Convert.ToString(r[c])))));
            // BOM so Excel opens UTF-8 (accents, £) correctly.
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(true));
        }

        public static void Write(string path, DataGridView grid)
        {
            var cols = grid.Columns.Cast<DataGridViewColumn>().Where(c => c.Visible).OrderBy(c => c.DisplayIndex).ToList();
            var sb = new StringBuilder();
            sb.AppendLine(string.Join(",", cols.Select(c => Escape(c.HeaderText))));
            foreach (DataGridViewRow r in grid.Rows)
            {
                if (r.IsNewRow) continue;
                sb.AppendLine(string.Join(",", cols.Select(c => Escape(Convert.ToString(r.Cells[c.Index].Value)))));
            }
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(true));
        }

        private static string Escape(string s)
        {
            if (s == null) return "";
            // Neutralise spreadsheet formula injection from data values.
            if (s.Length > 0 && "=+-@".IndexOf(s[0]) >= 0) s = "'" + s;
            return s.IndexOfAny(new[] { ',', '"', '\n', '\r' }) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
        }
    }

    /// <summary>Builds a self-contained, branded HTML report that opens in any browser and prints cleanly.</summary>
    public sealed class HtmlReport
    {
        private readonly StringBuilder body = new StringBuilder();
        private readonly string title;
        private readonly string subtitle;
        private readonly string toolTitle;
        private readonly string toolSlug;

        public HtmlReport(string title, string subtitle, string toolTitle, string toolSlug)
        {
            this.title = title;
            this.subtitle = subtitle;
            this.toolTitle = toolTitle;
            this.toolSlug = toolSlug;
        }

        public HtmlReport Heading(string text)
        {
            body.Append("<h2>").Append(E(text)).Append("</h2>\n");
            return this;
        }

        public HtmlReport Paragraph(string text, string cssClass = null)
        {
            body.Append(cssClass == null ? "<p>" : "<p class=\"" + cssClass + "\">").Append(E(text)).Append("</p>\n");
            return this;
        }

        /// <summary>Adds a table. If statusColumn is given, rows get a coloured class from its value.</summary>
        public HtmlReport Table(DataTable t, int maxRows = 200, string statusColumn = null)
        {
            if (t == null || t.Rows.Count == 0)
            {
                body.Append("<p class=\"muted\">Nothing to show.</p>\n");
                return this;
            }
            var cols = t.Columns.Cast<DataColumn>().Where(c => !c.ColumnName.StartsWith("_")).ToList();
            body.Append("<table><thead><tr>");
            foreach (var c in cols) body.Append("<th>").Append(E(c.ColumnName)).Append("</th>");
            body.Append("</tr></thead><tbody>\n");
            var shown = 0;
            foreach (DataRow r in t.Rows)
            {
                if (shown++ >= maxRows) break;
                var cls = statusColumn != null && t.Columns.Contains(statusColumn) ? StatusClass(Convert.ToString(r[statusColumn])) : "";
                body.Append(cls == "" ? "<tr>" : "<tr class=\"" + cls + "\">");
                foreach (var c in cols) body.Append("<td>").Append(E(Convert.ToString(r[c]))).Append("</td>");
                body.Append("</tr>\n");
            }
            body.Append("</tbody></table>\n");
            if (t.Rows.Count > maxRows)
                body.Append("<p class=\"muted\">Showing the first ").Append(maxRows).Append(" of ").Append(t.Rows.Count).Append(" rows. Export to CSV for the full list.</p>\n");
            return this;
        }

        public void Save(string path) => File.WriteAllText(path, Build(), new UTF8Encoding(false));

        public string Build()
        {
            var review = VvBrand.Link(toolSlug, VvBrand.ReviewPath);
            var site = VvBrand.Link(toolSlug);
            return "<!DOCTYPE html>\n<html lang=\"en-GB\"><head><meta charset=\"utf-8\">" +
                   "<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">" +
                   "<title>" + E(title) + "</title><style>" + Css + "</style></head><body>" +
                   "<header><div class=\"wrap\"><div class=\"kicker\">" + E(toolTitle) + " · XrmToolBox</div>" +
                   "<h1>" + E(title) + "</h1><div class=\"sub\">" + E(subtitle) + "</div></div></header>" +
                   "<main class=\"wrap\">" + body + "</main>" +
                   "<footer><div class=\"wrap\">Generated " + E(DateTime.Now.ToString("d MMM yyyy HH:mm")) + " by " + E(toolTitle) +
                   ", a free XrmToolBox tool from <a href=\"" + E(site) + "\">" + VvBrand.Company + "</a> — " + E(VvBrand.Strapline) +
                   ". <a href=\"" + E(review) + "\">Book a free 30-minute architecture review</a>.</div></footer>" +
                   "</body></html>";
        }

        private static string StatusClass(string status)
        {
            switch ((status ?? "").Trim().ToLowerInvariant())
            {
                case "problem": return "problem";
                case "warning": return "warning";
                case "ok": return "ok";
                case "skipped": return "skipped";
                case "info": return "info";
                default: return "";
            }
        }

        private static string E(string s) => WebUtility.HtmlEncode(s ?? "");

        private const string Css =
            ":root{--navy:#0E1422;--teal:#2DD4BF;--teal-dark:#0F766E;--surface:#F3F8FA;--border:#D6E2E8}" +
            "*{box-sizing:border-box}body{margin:0;font-family:Inter,'Segoe UI',system-ui,sans-serif;color:var(--navy);background:#fff;font-size:14px;line-height:1.45}" +
            ".wrap{max-width:1180px;margin:0 auto;padding:0 24px}" +
            "header{background:var(--navy);color:#fff;padding:28px 0 24px}header h1{font-family:Outfit,'Segoe UI',sans-serif;font-size:28px;margin:4px 0}" +
            ".kicker{color:var(--teal);font-size:12px;letter-spacing:.08em;text-transform:uppercase}.sub{opacity:.85}" +
            "main{padding:12px 24px 32px}h2{font-family:Outfit,'Segoe UI',sans-serif;font-size:19px;margin:28px 0 8px;border-bottom:2px solid var(--teal);padding-bottom:4px}" +
            "table{border-collapse:collapse;width:100%;margin:8px 0 4px;font-size:13px}th{background:var(--surface);text-align:left;padding:7px 8px;border-bottom:1px solid var(--border)}" +
            "td{padding:6px 8px;border-bottom:1px solid var(--border);vertical-align:top;overflow-wrap:break-word}" +
            "tr.problem td{background:#FDE8E8}tr.warning td{background:#FFF4D6}tr.ok td{background:#E6F7F1}tr.skipped td{background:#F1F1F1;color:#666}tr.info td{background:#EAF2FB}" +
            ".muted{color:#5b6b75;font-size:12px}footer{border-top:1px solid var(--border);background:var(--surface);padding:16px 0;font-size:12px;color:#40525c}" +
            "a{color:var(--teal-dark)}@media print{header{-webkit-print-color-adjust:exact;print-color-adjust:exact}}";
    }
}
