using System;
using System.Collections.Generic;
using System.Data;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using ViralVelocity.MorningCheck.Checks;
using ViralVelocity.XrmTools.Shared;
using XrmToolBox.Extensibility;

namespace ViralVelocity.MorningCheck
{
    public class MorningCheckControl : VvToolControl
    {
        protected override string ToolTitle => "Morning Check";
        protected override string ToolSlug => "morning-check";
        protected override string ToolTagline => "A one-click daily health check for a Dataverse environment.";

        private static readonly (string Label, int Hours)[] Windows =
        {
            ("Last 12 hours", 12), ("Last 24 hours", 24), ("Last 48 hours", 48), ("Last 72 hours", 72), ("Last 7 days", 168)
        };

        private readonly ToolStripComboBox cboWindow;
        private readonly ToolStripButton btnRunOnOpen;
        private readonly Label lblHeader;
        private readonly DataGridView gridSummary;
        private readonly DataGridView gridDetail;
        private readonly Label lblDetailTitle;
        private readonly Label lblAdvice;

        private MorningCheckSettings settings;
        private List<CheckResult> results = new List<CheckResult>();
        private DateTime lastRun;
        private int lastWindowHours;

        public MorningCheckControl()
        {
            if (!SettingsManager.Instance.TryLoad(typeof(MorningCheckControl), out settings) || settings == null)
                settings = new MorningCheckSettings();

            AddButton("▶ Run checks", "Run every check against the connected environment", (s, e) => ExecuteMethod(RunChecks), bold: true);
            AddSeparator();
            AddLabel("Look back:");
            cboWindow = new ToolStripComboBox { DropDownStyle = ComboBoxStyle.DropDownList, AutoSize = false, Width = 120 };
            foreach (var w in Windows) cboWindow.Items.Add(w.Label);
            var idx = Array.FindIndex(Windows, w => w.Hours == settings.LookbackHours);
            cboWindow.SelectedIndex = idx >= 0 ? idx : 1;
            cboWindow.SelectedIndexChanged += (s, e) => { settings.LookbackHours = Windows[cboWindow.SelectedIndex].Hours; SaveSettings(); };
            Toolbar.Items.Add(cboWindow);
            AddSeparator();
            AddButton("Copy summary", "Copy a plain-text summary for Teams, email or stand-up", (s, e) => CopySummary());
            AddButton("HTML report", "Save a one-page report you can send to a client or manager", (s, e) => ExportHtml());
            AddButton("Export CSV", "Save the selected check's details as CSV", (s, e) => ExportCsv());
            AddSeparator();
            btnRunOnOpen = new ToolStripButton("Run when opened") { CheckOnClick = true, Checked = settings.RunWhenOpened, ToolTipText = "Run the checks automatically when you open the tool" };
            btnRunOnOpen.CheckedChanged += (s, e) => { settings.RunWhenOpened = btnRunOnOpen.Checked; SaveSettings(); };
            Toolbar.Items.Add(btnRunOnOpen);

            lblHeader = new Label
            {
                Dock = DockStyle.Top,
                Height = 34,
                Font = new Font("Segoe UI Semibold", 11F),
                ForeColor = VvBrand.Navy,
                Text = "Connect to an environment, then run the checks.",
                TextAlign = ContentAlignment.MiddleLeft
            };

            gridSummary = UiKit.CreateGrid();
            gridSummary.MultiSelect = false;
            gridSummary.SelectionChanged += (s, e) => ShowSelectedDetail();
            gridSummary.CellFormatting += SummaryCellFormatting;

            gridDetail = UiKit.CreateGrid();
            gridDetail.CellDoubleClick += (s, e) => OpenDetailRow(e.RowIndex);

            lblDetailTitle = UiKit.SectionTitle("Details");
            lblAdvice = new Label { Dock = DockStyle.Top, Height = 22, ForeColor = Color.FromArgb(70, 85, 95), TextAlign = ContentAlignment.MiddleLeft };

            var split = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal, SplitterWidth = 6 };
            split.Panel1.Controls.Add(gridSummary);
            split.Panel2.Controls.Add(gridDetail);
            split.Panel2.Controls.Add(lblAdvice);
            split.Panel2.Controls.Add(lblDetailTitle);

            Body.Controls.Add(split);
            Body.Controls.Add(lblHeader);
            Load += (s, e) => { try { split.SplitterDistance = Math.Max(160, Height / 2 - 60); } catch { /* tiny window */ } };
        }

        protected override void OnConnectionChanged(bool actionPending)
        {
            if (actionPending) return; // the Run button asked for this connection and the checks are already running
            results.Clear();
            BindSummary();
            lblHeader.Text = Org != null ? Org.FriendlyName + " · ready to check" : "Connected.";
            if (settings.RunWhenOpened && Service != null) RunChecks();
        }

        private void SaveSettings() => SettingsManager.Instance.Save(typeof(MorningCheckControl), settings);

        private static List<ICheck> AllChecks() => new List<ICheck>
        {
            new FailedFlowRunsCheck(),
            new PluginExceptionsCheck(),
            new FailedSystemJobsCheck(),
            new RetryingSystemJobsCheck(),
            new QueueBacklogCheck(),
            new FlowsTurnedOffCheck(),
            new DisabledPluginStepsCheck(),
            new UnboundConnectionReferencesCheck(),
            new EnvironmentVariablesCheck(),
            new SolutionDeploymentsCheck(),
            new RecordGrowthCheck()
        };

        public void RunChecks()
        {
            var hours = Windows[cboWindow.SelectedIndex].Hours;
            var dataFolder = Path.Combine(Paths.SettingsPath, "ViralVelocity", "MorningCheck");
            Run("Running morning checks...", worker =>
            {
                var ctx = new CheckContext
                {
                    Service = Service,
                    Org = Org,
                    LookbackHours = hours,
                    SinceUtc = DateTime.UtcNow.AddHours(-hours),
                    Worker = worker,
                    DataFolder = dataFolder
                };
                var list = new List<CheckResult>();
                var checks = AllChecks();
                for (var i = 0; i < checks.Count; i++)
                {
                    if (worker.CancellationPending) break;
                    var check = checks[i];
                    worker.ReportProgress(0, "Check " + (i + 1) + " of " + checks.Count + ": " + check.Name);
                    list.Add(RunOne(check, ctx));
                }
                return list;
            },
            result =>
            {
                results = (List<CheckResult>)result;
                lastRun = DateTime.Now;
                lastWindowHours = hours;
                BindSummary();
                var problems = results.Count(r => r.Severity == Severity.Problem);
                var warnings = results.Count(r => r.Severity == Severity.Warning);
                lblHeader.Text = (Org?.FriendlyName ?? "Environment") + " · " + lastRun.ToString("ddd d MMM HH:mm") + " · " +
                                 Windows[cboWindow.SelectedIndex].Label.ToLowerInvariant() + " · " +
                                 (problems == 0 && warnings == 0 ? "all clear" : problems + " problem(s), " + warnings + " warning(s)");
                SetStatus("Checks finished. Select a row to see details; double-click a detail row to open it.");
            }, cancelable: true);
        }

        private CheckResult RunOne(ICheck check, CheckContext ctx)
        {
            try
            {
                var r = check.Run(ctx);
                if (r.Details == null) r.Details = new DataTable();
                return r;
            }
            catch (Exception ex)
            {
                LogWarning("{0} failed: {1}", check.Name, ex);
                return Dv.IsMissingTable(ex)
                    ? CheckResult.Skipped(check.Name, "Not available in this environment.")
                    : CheckResult.Skipped(check.Name, "Couldn't run: " + UiKit.FirstLine(Dv.Message(ex), 200));
            }
        }

        // ---- display -------------------------------------------------------------------------

        private void BindSummary()
        {
            // Problems first, then warnings, then everything else in run order.
            var ordered = new DataTable();
            ordered.Columns.Add("Status");
            ordered.Columns.Add("Check");
            ordered.Columns.Add("Result");
            ordered.Columns.Add("Count", typeof(int));
            ordered.Columns.Add("_index", typeof(int));
            foreach (var r in results.Select((x, i) => new { x, i }).OrderByDescending(p => (int)p.x.Severity).ThenBy(p => p.i))
                ordered.Rows.Add(r.x.SeverityText, r.x.Name, r.x.Summary, r.x.Count, r.i);

            gridSummary.DataSource = ordered;
            UiKit.HideColumns(gridSummary, "_index");
            if (gridSummary.Columns.Contains("Result"))
            {
                gridSummary.Columns["Result"].AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
                gridSummary.Columns["Result"].DefaultCellStyle.WrapMode = DataGridViewTriState.True;
            }
            gridSummary.AutoResizeRows(DataGridViewAutoSizeRowsMode.AllCells);
            ShowSelectedDetail();
        }

        private void SummaryCellFormatting(object sender, DataGridViewCellFormattingEventArgs e)
        {
            if (e.RowIndex < 0 || !gridSummary.Columns.Contains("Status")) return;
            var status = Convert.ToString(gridSummary.Rows[e.RowIndex].Cells["Status"].Value);
            e.CellStyle.BackColor = BackFor(status);
            // Keep the severity colour visible on the selected row, just a shade darker.
            var b = e.CellStyle.BackColor;
            e.CellStyle.SelectionBackColor = Color.FromArgb((int)(b.R * 0.9), (int)(b.G * 0.9), (int)(b.B * 0.9));
            e.CellStyle.SelectionForeColor = VvBrand.Navy;
            if (e.ColumnIndex == gridSummary.Columns["Status"].Index) e.CellStyle.Font = new Font(Font, FontStyle.Bold);
        }

        private static Color BackFor(string status)
        {
            switch (status)
            {
                case "Problem": return VvBrand.ProblemBack;
                case "Warning": return VvBrand.WarningBack;
                case "OK": return VvBrand.OkBack;
                case "Info": return VvBrand.InfoBack;
                default: return VvBrand.SkippedBack;
            }
        }

        private CheckResult Selected()
        {
            if (gridSummary.CurrentRow == null || !gridSummary.Columns.Contains("_index")) return null;
            var idx = gridSummary.CurrentRow.Cells["_index"].Value;
            return idx is int i && i >= 0 && i < results.Count ? results[i] : null;
        }

        private void ShowSelectedDetail()
        {
            var r = Selected();
            if (r == null)
            {
                gridDetail.DataSource = null;
                lblDetailTitle.Text = "Details";
                lblAdvice.Text = "";
                return;
            }
            lblDetailTitle.Text = r.Name + (r.Details.Rows.Count > 0 ? " (" + r.Details.Rows.Count + ")" : "");
            lblAdvice.Text = r.Advice ?? "";
            gridDetail.DataSource = r.Details;
            UiKit.HideColumns(gridDetail, "_url");
        }

        private void OpenDetailRow(int rowIndex)
        {
            if (rowIndex < 0 || !gridDetail.Columns.Contains("_url")) return;
            VvBrand.Open(Convert.ToString(gridDetail.Rows[rowIndex].Cells["_url"].Value));
        }

        // ---- outputs -------------------------------------------------------------------------

        private string WindowText() => Windows.FirstOrDefault(w => w.Hours == lastWindowHours).Label?.ToLowerInvariant() ?? "";

        private bool HasResults()
        {
            if (results.Count > 0) return true;
            MessageBox.Show(this, "Run the checks first.", ToolTitle, MessageBoxButtons.OK, MessageBoxIcon.Information);
            return false;
        }

        private void CopySummary()
        {
            if (!HasResults()) return;
            var sb = new StringBuilder();
            sb.AppendLine("Morning Check: " + (Org?.FriendlyName ?? "environment") + " · " + lastRun.ToString("ddd d MMM HH:mm") + " (" + WindowText() + ")");
            foreach (var r in results.OrderByDescending(x => (int)x.Severity))
                sb.AppendLine(r.Emoji + " " + r.Name + ": " + r.Summary);
            sb.AppendLine();
            sb.AppendLine("Checked with Morning Check for XrmToolBox, free from Viral Velocity (viralvelocity.co.uk)");
            Clipboard.SetText(sb.ToString());
            SetStatus("Summary copied to the clipboard.");
        }

        private void ExportHtml()
        {
            if (!HasResults()) return;
            var name = "Morning-Check-" + UiKit.SafeFileName(Org?.FriendlyName ?? "environment") + "-" + lastRun.ToString("yyyy-MM-dd") + ".html";
            var path = UiKit.AskSavePath(this, name, "HTML report (*.html)|*.html");
            if (path == null) return;

            var summary = UiKit.NewTable("Status", "Check", "Result");
            foreach (var r in results.OrderByDescending(x => (int)x.Severity)) summary.Rows.Add(r.SeverityText, r.Name, r.Summary);

            var report = new HtmlReport("Morning Check: " + (Org?.FriendlyName ?? "environment"),
                lastRun.ToString("dddd d MMMM yyyy, HH:mm") + " · " + WindowText(), ToolTitle, ToolSlug);
            report.Heading("Summary").Table(summary, 100, "Status");
            foreach (var r in results.Where(x => x.Details.Rows.Count > 0 && x.Severity != Severity.Ok).OrderByDescending(x => (int)x.Severity))
            {
                report.Heading(r.Name);
                if (!string.IsNullOrEmpty(r.Advice)) report.Paragraph(r.Advice, "muted");
                report.Table(r.Details, 50);
            }
            report.Save(path);
            SetStatus("Report saved to " + path);
            VvBrand.Open(path);
        }

        private void ExportCsv()
        {
            var r = Selected();
            if (r == null || r.Details.Rows.Count == 0)
            {
                MessageBox.Show(this, "Select a check with details first.", ToolTitle, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            var path = UiKit.AskSavePath(this, UiKit.SafeFileName(r.Name) + ".csv", "CSV file (*.csv)|*.csv");
            if (path == null) return;
            Csv.Write(path, r.Details);
            SetStatus("Saved " + path);
        }
    }
}
