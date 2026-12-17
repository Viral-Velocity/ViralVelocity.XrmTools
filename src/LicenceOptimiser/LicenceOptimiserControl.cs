using System;
using System.Data;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using ViralVelocity.XrmTools.Shared;
using XrmToolBox.Extensibility;
using Label = System.Windows.Forms.Label;

namespace ViralVelocity.LicenceOptimiser
{
    public class LicenceOptimiserControl : VvToolControl
    {
        protected override string ToolTitle => "Licence Optimiser";
        protected override string ToolSlug => "licence-optimiser";
        protected override string ToolTagline => "Compare what each user actually does in Dataverse with the licences they hold.";

        private const string ShowAll = "All users";
        private const string ShowCandidates = "Licences to review";
        private const string ShowCompliance = "May need a Dynamics 365 licence";

        private readonly ToolStripLabel lblFile;
        private readonly ToolStripComboBox cboDays;
        private readonly ToolStripComboBox cboShow;
        private readonly ToolStripButton btnAllTables;
        private readonly Label lblSummary;
        private readonly Label lblNotes;
        private readonly DataGridView grid;

        private LicenceOptimiserSettings settings;
        private LicenceFile licenceFile;
        private RestrictedTables restricted;
        private AnalysisResult current;

        public LicenceOptimiserControl()
        {
            if (!SettingsManager.Instance.TryLoad(typeof(LicenceOptimiserControl), out settings) || settings == null)
                settings = new LicenceOptimiserSettings();
            try { restricted = RestrictedTables.Load(); }
            catch (Exception ex) { LogError("Couldn't load restricted tables: {0}", ex); }

            AddButton("Import licences…", "Load the Microsoft 365 admin centre \"Export users\" CSV (Users > Active users > Export users)", (s, e) => ImportLicences());
            lblFile = AddLabel("No licence file");
            lblFile.ForeColor = Color.DimGray;
            AddSeparator();
            AddLabel("Activity:");
            cboDays = new ToolStripComboBox { DropDownStyle = ComboBoxStyle.DropDownList, AutoSize = false, Width = 100 };
            cboDays.Items.AddRange(new object[] { "30 days", "60 days", "90 days", "180 days" });
            cboDays.SelectedItem = settings.ActivityDays + " days";
            if (cboDays.SelectedIndex < 0) cboDays.SelectedIndex = 2;
            Toolbar.Items.Add(cboDays);
            btnAllTables = new ToolStripButton("Scan all tables") { CheckOnClick = true, Checked = settings.ScanAllTables, ToolTipText = "Slower. Off: restricted, custom and core tables only." };
            Toolbar.Items.Add(btnAllTables);
            AddButton("▶ Analyse", "Read sign-ins and record changes, then suggest licence reviews", (s, e) => ExecuteMethod(Analyse), bold: true);
            AddSeparator();
            AddLabel("Show:");
            cboShow = new ToolStripComboBox { DropDownStyle = ComboBoxStyle.DropDownList, AutoSize = false, Width = 220 };
            cboShow.Items.AddRange(new object[] { ShowAll, ShowCandidates, ShowCompliance });
            cboShow.SelectedIndex = 0;
            cboShow.SelectedIndexChanged += (s, e) => ApplyFilter();
            Toolbar.Items.Add(cboShow);
            AddSeparator();
            AddButton("HTML report", "Save a report to share with whoever manages licences", (s, e) => ExportHtml());
            AddButton("Export CSV", "Save the user list as CSV", (s, e) => ExportCsv());

            lblSummary = new Label { Dock = DockStyle.Top, Height = 32, Font = new Font("Segoe UI Semibold", 11F), ForeColor = VvBrand.Navy, TextAlign = ContentAlignment.MiddleLeft, Text = "Import your licence file (optional), then Analyse." };
            var caveat = UiKit.InfoBanner("Suggestions are signals to review, not licensing advice. Check them against the current Microsoft licensing guide before changing anything. " +
                                          "Restricted-table rules last checked " + (restricted?.Checked ?? "?") + ".");
            lblNotes = new Label { Dock = DockStyle.Bottom, Height = 54, ForeColor = Color.FromArgb(70, 85, 95), Padding = new Padding(2, 4, 2, 2) };

            grid = UiKit.CreateGrid();
            grid.CellFormatting += GridFormatting;
            grid.CellDoubleClick += (s, e) =>
            {
                if (e.RowIndex >= 0 && grid.Columns.Contains("_url")) VvBrand.Open(Convert.ToString(grid.Rows[e.RowIndex].Cells["_url"].Value));
            };

            Body.Controls.Add(grid);
            Body.Controls.Add(lblNotes);
            Body.Controls.Add(caveat);
            Body.Controls.Add(lblSummary);

            if (!string.IsNullOrEmpty(settings.LastCsvPath) && File.Exists(settings.LastCsvPath))
            {
                try { LoadLicenceFile(settings.LastCsvPath); } catch { /* stale file; ignore */ }
            }
        }

        private void SaveSettings() => SettingsManager.Instance.Save(typeof(LicenceOptimiserControl), settings);

        private void ImportLicences()
        {
            using (var dlg = new OpenFileDialog { Filter = "CSV file (*.csv)|*.csv", Title = "Microsoft 365 admin centre: Export users CSV" })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    LoadLicenceFile(dlg.FileName);
                    settings.LastCsvPath = dlg.FileName;
                    SaveSettings();
                    SetStatus("Loaded " + licenceFile.ByUpn.Count + " people from the licence file. Run Analyse to compare.");
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, ex.Message, ToolTitle, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
        }

        private void LoadLicenceFile(string path)
        {
            licenceFile = LicenceFile.Load(path);
            lblFile.Text = Path.GetFileName(path) + " (" + licenceFile.ByUpn.Count + " people)";
            lblFile.ForeColor = VvBrand.TealDark;
        }

        public void Analyse()
        {
            if (restricted == null)
            {
                MessageBox.Show(this, "The restricted-tables rules couldn't be loaded. Reinstall the tool.", ToolTitle, MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }
            settings.ActivityDays = int.Parse(Convert.ToString(cboDays.SelectedItem).Split(' ')[0]);
            settings.ScanAllTables = btnAllTables.Checked;
            SaveSettings();

            var runSettings = new LicenceOptimiserSettings
            {
                ActivityDays = settings.ActivityDays,
                InactiveDays = Math.Min(settings.InactiveDays, settings.ActivityDays),
                LightUserMaxChanges = settings.LightUserMaxChanges,
                ScanAllTables = settings.ScanAllTables
            };
            var file = licenceFile;
            Run("Analysing users...", worker => new Analyser(Service, Org, worker, runSettings, file, restricted).Run(), result =>
            {
                current = (AnalysisResult)result;
                lblSummary.Text = current.ActiveUsers + " active users · " + current.Candidates + " licence(s) to review" +
                                  (current.ComplianceFlags > 0 ? " · " + current.ComplianceFlags + " may need a Dynamics 365 licence" : "") +
                                  " · last " + current.ActivityDays + " days";
                lblNotes.Text = string.Join("  ", current.Notes.Select(n => "• " + n));
                ApplyFilter();
                SetStatus("Analysis finished. Double-click a user to open their record.");
            }, cancelable: true);
        }

        private void ApplyFilter()
        {
            if (current == null) return;
            var view = new DataView(current.Users);
            var show = Convert.ToString(cboShow.SelectedItem);
            if (show == ShowCandidates) view.RowFilter = "_candidate = true";
            else if (show == ShowCompliance) view.RowFilter = "_compliance = true";
            grid.DataSource = view;
            UiKit.HideColumns(grid, "_candidate", "_compliance", "_url");
            foreach (var (name, width) in new[] { ("User", 130), ("Suggestion", 230), ("Why", 380), ("Licences", 260) })
            {
                if (!grid.Columns.Contains(name)) continue;
                grid.Columns[name].Width = width;
                grid.Columns[name].DefaultCellStyle.WrapMode = DataGridViewTriState.True;
            }
            grid.AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.DisplayedCells;
        }

        private void GridFormatting(object sender, DataGridViewCellFormattingEventArgs e)
        {
            if (e.RowIndex < 0 || !grid.Columns.Contains("Suggestion")) return;
            var name = grid.Columns[e.ColumnIndex].Name;
            if (name != "Suggestion" && name != "User") return;
            var row = grid.Rows[e.RowIndex];
            if (row.Cells["_compliance"].Value is bool c && c) e.CellStyle.BackColor = VvBrand.ProblemBack;
            else if (row.Cells["_candidate"].Value is bool k && k) e.CellStyle.BackColor = VvBrand.WarningBack;
            else e.CellStyle.BackColor = VvBrand.OkBack;
        }

        private void ExportHtml()
        {
            if (current == null) return;
            var path = UiKit.AskSavePath(this, "Licence-Review-" + UiKit.SafeFileName(Org?.FriendlyName ?? "environment") + "-" + DateTime.Now.ToString("yyyy-MM-dd") + ".html", "HTML report (*.html)|*.html");
            if (path == null) return;
            var review = new DataView(current.Users) { RowFilter = "_candidate = true OR _compliance = true" }.ToTable();
            var report = new HtmlReport("Licence review: " + (Org?.FriendlyName ?? "environment"), lblSummary.Text, ToolTitle, ToolSlug);
            report.Paragraph("These are signals to review, not licensing advice. Check each one against the current Microsoft licensing guide. " +
                             "Restricted-table rules last checked " + restricted.Checked + ": " + restricted.Rule, "muted");
            foreach (var n in current.Notes) report.Paragraph(n, "muted");
            report.Heading("Licences to review (" + review.Rows.Count + ")").Table(review, 500);
            report.Heading("All users").Table(current.Users, 2000);
            report.Save(path);
            SetStatus("Report saved to " + path);
            VvBrand.Open(path);
        }

        private void ExportCsv()
        {
            if (current == null) return;
            var path = UiKit.AskSavePath(this, "Licence-Review-" + DateTime.Now.ToString("yyyy-MM-dd") + ".csv", "CSV file (*.csv)|*.csv");
            if (path == null) return;
            Csv.Write(path, current.Users);
            SetStatus("Saved " + path);
        }
    }
}
