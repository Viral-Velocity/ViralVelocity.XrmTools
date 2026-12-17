using System;
using System.Data;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using Microsoft.Crm.Sdk.Messages;
using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Query;
using Label = System.Windows.Forms.Label;
using ViralVelocity.XrmTools.Shared;

namespace ViralVelocity.RecordXray
{
    public class RecordXrayControl : VvToolControl
    {
        protected override string ToolTitle => "Record X-ray";
        protected override string ToolSlug => "record-xray";
        protected override string ToolTagline => "The full story of one Dataverse record on a single timeline.";

        private readonly TextBox txtTarget;
        private readonly Label lblTitle;
        private readonly Label lblSubtitle;
        private readonly Label lblNotes;
        private readonly TabControl tabs;
        private readonly DataGridView gridTimeline;
        private readonly DataGridView gridFields;
        private readonly DataGridView gridAccess;
        private readonly CheckBox chkEmpty;
        private readonly TextBox txtDetail;

        private XrayResult current;
        private string lastTable;

        public RecordXrayControl()
        {
            // The record box gets its own full-width row: record URLs are long.
            txtTarget = new TextBox { Dock = DockStyle.Fill, Font = new Font("Segoe UI", 10F) };
            txtTarget.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; ExecuteMethod(XrayRecord); } };
            var go = new Button { Text = "X-ray ▶", Dock = DockStyle.Right, Width = 90, BackColor = VvBrand.Navy, ForeColor = Color.White, FlatStyle = FlatStyle.Flat, Font = new Font("Segoe UI Semibold", 9.5F) };
            go.FlatAppearance.BorderSize = 0;
            go.Click += (s, e) => ExecuteMethod(XrayRecord);
            var inputRow = new Panel { Dock = DockStyle.Top, Height = 34, Padding = new Padding(0, 4, 0, 4) };
            inputRow.Controls.Add(txtTarget);
            inputRow.Controls.Add(new Label { Text = "Record URL or table + id:", Dock = DockStyle.Left, Width = 170, TextAlign = ContentAlignment.MiddleLeft });
            inputRow.Controls.Add(go);
            new ToolTip().SetToolTip(txtTarget, "Paste a record URL from a model-driven app, or a table name and id (for example: account 3f2504e0-4f89-11d3-9a0c-0305e82c3301)");

            AddButton("Open record", "Open the record in the browser", (s, e) => VvBrand.Open(current?.Url));
            AddButton("Check a user's access…", "See exactly what one user can do with this record", (s, e) => ExecuteMethod(CheckUserAccess));
            AddSeparator();
            AddButton("HTML report", "Save the X-ray as a report you can attach to a support ticket", (s, e) => ExportHtml());
            AddButton("Export CSV", "Save the current tab as CSV", (s, e) => ExportCsv());

            lblTitle = new Label { Dock = DockStyle.Top, Height = 30, Font = new Font("Segoe UI Semibold", 13F), ForeColor = VvBrand.Navy, Text = "Paste a record URL above and press X-ray.", TextAlign = ContentAlignment.MiddleLeft };
            lblSubtitle = new Label { Dock = DockStyle.Top, Height = 22, ForeColor = Color.FromArgb(70, 85, 95), TextAlign = ContentAlignment.MiddleLeft };
            lblNotes = UiKit.InfoBanner("");
            lblNotes.Visible = false;
            lblNotes.Height = 64;

            gridTimeline = UiKit.CreateGrid();
            gridTimeline.SelectionChanged += (s, e) => ShowTimelineDetail();
            gridTimeline.CellDoubleClick += (s, e) => OpenUrl(gridTimeline, e.RowIndex);
            gridTimeline.CellFormatting += TimelineFormatting;
            txtDetail = new TextBox { Dock = DockStyle.Bottom, Height = 90, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, BackColor = VvBrand.Surface, BorderStyle = BorderStyle.None, Font = new Font("Consolas", 9F) };

            gridFields = UiKit.CreateGrid();
            chkEmpty = new CheckBox { Text = "Show empty columns", Dock = DockStyle.Top, Height = 26 };
            chkEmpty.CheckedChanged += (s, e) => FilterFields();

            gridAccess = UiKit.CreateGrid();

            tabs = new TabControl { Dock = DockStyle.Fill };
            var tTimeline = new TabPage("Timeline");
            tTimeline.Controls.Add(gridTimeline);
            tTimeline.Controls.Add(txtDetail);
            var tFields = new TabPage("All columns");
            tFields.Controls.Add(gridFields);
            tFields.Controls.Add(chkEmpty);
            var tAccess = new TabPage("Access");
            tAccess.Controls.Add(gridAccess);
            tabs.TabPages.AddRange(new[] { tTimeline, tFields, tAccess });

            Body.Controls.Add(tabs);
            Body.Controls.Add(lblNotes);
            Body.Controls.Add(lblSubtitle);
            Body.Controls.Add(lblTitle);
            Body.Controls.Add(inputRow);
        }

        // ---- main action --------------------------------------------------------------------

        public void XrayRecord()
        {
            var target = RecordTarget.Parse(txtTarget.Text, null, out var error);
            if (error == "NEED_TABLE")
            {
                var table = UiKit.Prompt(this, ToolTitle, "Which table is this record in? (logical name, for example account)", lastTable ?? "");
                if (string.IsNullOrWhiteSpace(table)) return;
                target = target.WithTable(table);
            }
            else if (error != null)
            {
                MessageBox.Show(this, error, ToolTitle, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            lastTable = target.Table;
            Run("X-raying " + target.Table + "...", worker => new XrayEngine(Service, Org, worker).Run(target), result =>
            {
                current = (XrayResult)result;
                Bind();
                SetStatus("Done. " + current.Timeline.Rows.Count + " timeline entries. Double-click an entry to open it.");
            });
        }

        private void Bind()
        {
            lblTitle.Text = current.Title;
            lblSubtitle.Text = current.Subtitle;
            lblNotes.Text = string.Join("  ", current.Notes.Select(n => "• " + n));
            lblNotes.Visible = current.Notes.Count > 0;

            gridTimeline.DataSource = current.Timeline;
            UiKit.HideColumns(gridTimeline, "_url", "_sort", "Details");
            if (gridTimeline.Columns.Contains("What")) gridTimeline.Columns["What"].AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;

            gridAccess.DataSource = current.Access;
            FilterFields();
            ShowTimelineDetail();
        }

        private void FilterFields()
        {
            if (current == null) return;
            var view = new DataView(current.Fields) { RowFilter = chkEmpty.Checked ? "" : "_empty = false" };
            gridFields.DataSource = view;
            UiKit.HideColumns(gridFields, "_empty");
        }

        private void ShowTimelineDetail()
        {
            if (gridTimeline.CurrentRow == null || !gridTimeline.Columns.Contains("Details")) { txtDetail.Text = ""; return; }
            var what = Convert.ToString(gridTimeline.CurrentRow.Cells["What"].Value);
            var details = Convert.ToString(gridTimeline.CurrentRow.Cells["Details"].Value);
            txtDetail.Text = what + (string.IsNullOrEmpty(details) ? "" : "\r\n\r\n" + details);
        }

        private void TimelineFormatting(object sender, DataGridViewCellFormattingEventArgs e)
        {
            if (e.RowIndex < 0 || !gridTimeline.Columns.Contains("Source")) return;
            var source = Convert.ToString(gridTimeline.Rows[e.RowIndex].Cells["Source"].Value);
            if (source.Contains("error") || source.Contains("failed")) e.CellStyle.BackColor = VvBrand.ProblemBack;
            else if (source == "Flow run" || source == "Plug-in") e.CellStyle.BackColor = VvBrand.InfoBack;
        }

        private static void OpenUrl(DataGridView grid, int row)
        {
            if (row < 0 || !grid.Columns.Contains("_url")) return;
            VvBrand.Open(Convert.ToString(grid.Rows[row].Cells["_url"].Value));
        }

        // ---- user access check --------------------------------------------------------------

        public void CheckUserAccess()
        {
            if (current == null)
            {
                MessageBox.Show(this, "X-ray a record first.", ToolTitle, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            var who = UiKit.Prompt(this, ToolTitle, "User's email or sign-in name:");
            if (string.IsNullOrWhiteSpace(who)) return;
            var table = current.Table;
            var id = current.Id;

            Run("Checking access for " + who + "...", worker =>
            {
                var q = new QueryExpression("systemuser") { ColumnSet = new ColumnSet("fullname", "isdisabled"), TopCount = 2 };
                var f = q.Criteria.AddFilter(LogicalOperator.Or);
                f.AddCondition("internalemailaddress", ConditionOperator.Equal, who);
                f.AddCondition("domainname", ConditionOperator.Equal, who);
                var user = Service.RetrieveMultiple(q).Entities.FirstOrDefault();
                if (user == null) return "No user found with that email or sign-in name.";
                var resp = (RetrievePrincipalAccessResponse)Service.Execute(new RetrievePrincipalAccessRequest
                {
                    Principal = user.ToEntityReference(),
                    Target = new EntityReference(table, id)
                });
                var rights = resp.AccessRights;
                var name = user.GetAttributeValue<string>("fullname");
                var disabled = user.GetAttributeValue<bool>("isdisabled") ? " (disabled user)" : "";
                if (rights == AccessRights.None) return name + disabled + " has no access to this record.";
                var list = Enum.GetValues(typeof(AccessRights)).Cast<AccessRights>()
                    .Where(r => r != AccessRights.None && rights.HasFlag(r)).Select(r => r.ToString().Replace("Access", ""));
                return name + disabled + " can: " + string.Join(", ", list) + ".";
            }, result => MessageBox.Show(this, (string)result, "Access for " + who, MessageBoxButtons.OK, MessageBoxIcon.Information));
        }

        // ---- outputs --------------------------------------------------------------------------

        private void ExportHtml()
        {
            if (current == null) return;
            var path = UiKit.AskSavePath(this, "Record-Xray-" + current.Table + "-" + current.Id.ToString().Substring(0, 8) + ".html", "HTML report (*.html)|*.html");
            if (path == null) return;
            var report = new HtmlReport(current.Title, current.Subtitle, ToolTitle, ToolSlug);
            if (current.Notes.Count > 0) { report.Heading("Notes"); foreach (var n in current.Notes) report.Paragraph(n, "muted"); }
            var timeline = current.Timeline.Copy();
            timeline.Columns.Remove("_sort");
            report.Heading("Timeline").Table(timeline, 400);
            report.Heading("Access").Table(current.Access);
            report.Heading("Columns with a value").Table(new DataView(current.Fields) { RowFilter = "_empty = false" }.ToTable(), 500);
            report.Save(path);
            SetStatus("Report saved to " + path);
            VvBrand.Open(path);
        }

        private void ExportCsv()
        {
            if (current == null) return;
            var path = UiKit.AskSavePath(this, "Record-Xray-" + tabs.SelectedTab.Text.Replace(' ', '-') + ".csv", "CSV file (*.csv)|*.csv");
            if (path == null) return;
            // The timeline export includes the full details column that the grid keeps underneath.
            if (tabs.SelectedIndex == 0) Csv.Write(path, current.Timeline);
            else Csv.Write(path, tabs.SelectedIndex == 1 ? gridFields : gridAccess);
            SetStatus("Saved " + path);
        }
    }
}
