using System;
using System.Collections.Generic;
using System.Data;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using Microsoft.Crm.Sdk.Messages;
using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Messages;
using Microsoft.Xrm.Sdk.Metadata;
using Microsoft.Xrm.Sdk.Query;
using ViralVelocity.XrmTools.Shared;
using XrmToolBox.Extensibility;
using Label = System.Windows.Forms.Label;

namespace ViralVelocity.CopilotReady
{
    public class CopilotReadyControl : VvToolControl
    {
        protected override string ToolTitle => "Copilot Ready";
        protected override string ToolSlug => "copilot-ready";
        protected override string ToolTagline => "Describe your Dataverse tables and columns so Copilot, agents and Dataverse search understand your data.";

        private const string ScopeCustom = "Your custom tables";
        private const string ScopeCustomisable = "All customisable tables";
        private const string SolutionPrefix = "Solution: ";
        private const string NoSolution = "(no solution: default)";

        private readonly ToolStripComboBox cboScope;
        private readonly ToolStripComboBox cboSaveTo;
        private readonly Label lblSummary;
        private readonly DataGridView gridTables;
        private readonly DataGridView gridColumns;
        private readonly Label lblColumnsTitle;

        private CopilotReadySettings settings;
        private readonly DataTable tableRows = new DataTable();
        private readonly DataTable columnRows = new DataTable();
        private List<SolutionInfo> solutions = new List<SolutionInfo>();

        private sealed class SolutionInfo
        {
            public Guid Id;
            public string UniqueName;
            public string FriendlyName;
            public bool Managed;
        }

        private sealed class ScanOutput
        {
            public List<SolutionInfo> Solutions;
            public List<EntityMetadata> Tables;
        }

        public CopilotReadyControl()
        {
            if (!SettingsManager.Instance.TryLoad(typeof(CopilotReadyControl), out settings) || settings == null)
                settings = new CopilotReadySettings();

            tableRows.Columns.Add("Select", typeof(bool));
            tableRows.Columns.Add("Table");
            tableRows.Columns.Add("Display name");
            tableRows.Columns.Add("Score", typeof(int));
            tableRows.Columns.Add("Columns described");
            tableRows.Columns.Add("Table described");
            tableRows.Columns.Add("In Dataverse search");

            // Review order: tick, what it is, what it says now, what we propose. Reference details go last.
            columnRows.Columns.Add("Accept", typeof(bool));
            columnRows.Columns.Add("Column");
            columnRows.Columns.Add("Display name");
            columnRows.Columns.Add("Current description");
            columnRows.Columns.Add("Proposed description");
            columnRows.Columns.Add("Synonyms");
            columnRows.Columns.Add("Confidence");
            columnRows.Columns.Add("Table");
            columnRows.Columns.Add("Type");
            columnRows.Columns.Add("Details");

            AddButton("Load tables", "Read table and column definitions and score them", (s, e) => ExecuteMethod(LoadTables), bold: true);
            cboScope = new ToolStripComboBox { DropDownStyle = ComboBoxStyle.DropDownList, AutoSize = false, Width = 230 };
            cboScope.Items.AddRange(new object[] { ScopeCustom, ScopeCustomisable });
            cboScope.SelectedIndex = 0;
            Toolbar.Items.Add(cboScope);
            AddSeparator();
            AddButton("✨ Draft with AI", "Draft descriptions for the selected tables with your own AI endpoint", (s, e) => ExecuteMethod(DraftWithAi), bold: true);
            AddSeparator();
            AddLabel("Save to:");
            cboSaveTo = new ToolStripComboBox { DropDownStyle = ComboBoxStyle.DropDownList, AutoSize = false, Width = 220, ToolTipText = "Unmanaged solution that will hold the changed tables and columns" };
            Toolbar.Items.Add(cboSaveTo);
            AddButton("Save accepted", "Write the accepted descriptions to Dataverse and publish", (s, e) => ExecuteMethod(SaveAccepted));
            AddSeparator();
            AddButton("Export CSV", "Save every scanned column with current and proposed descriptions and synonyms", (s, e) => ExportCsv());
            AddButton("Settings…", "AI connection, organisation context and scan options", (s, e) => OpenSettings());

            lblSummary = new Label { Dock = DockStyle.Top, Height = 32, Font = new Font("Segoe UI Semibold", 11F), ForeColor = VvBrand.Navy, TextAlign = ContentAlignment.MiddleLeft, Text = "Load tables to see how ready your data is for Copilot." };
            var hint = UiKit.InfoBanner("Copilot, agents and Dataverse search use table and column descriptions to understand your data. " +
                                        "Tick tables on the left, draft descriptions with AI, edit them on the right, then save the accepted ones into an unmanaged solution.");

            gridTables = UiKit.CreateGrid(readOnly: false);
            gridTables.DataSource = tableRows;
            gridTables.CurrentCellDirtyStateChanged += (s, e) => { if (gridTables.IsCurrentCellDirty) gridTables.CommitEdit(DataGridViewDataErrorContexts.Commit); };
            gridTables.CellValueChanged += (s, e) => FilterColumns();
            gridTables.SelectionChanged += (s, e) => FilterColumns();
            gridTables.CellFormatting += TablesFormatting;
            gridTables.DataBindingComplete += (s, e) =>
            {
                foreach (DataGridViewColumn c in gridTables.Columns) c.ReadOnly = c.Name != "Select";
            };

            gridColumns = UiKit.CreateGrid(readOnly: false);
            gridColumns.CurrentCellDirtyStateChanged += (s, e) => { if (gridColumns.IsCurrentCellDirty && gridColumns.CurrentCell is DataGridViewCheckBoxCell) gridColumns.CommitEdit(DataGridViewDataErrorContexts.Commit); };
            gridColumns.CellFormatting += ColumnsFormatting;
            gridColumns.DataBindingComplete += (s, e) =>
            {
                foreach (DataGridViewColumn c in gridColumns.Columns)
                    c.ReadOnly = !(c.Name == "Proposed description" || c.Name == "Synonyms" || c.Name == "Accept");
                var widths = new Dictionary<string, int>
                {
                    ["Accept"] = 55, ["Column"] = 165, ["Display name"] = 130, ["Current description"] = 200, ["Proposed description"] = 360,
                    ["Synonyms"] = 170, ["Confidence"] = 80, ["Table"] = 140, ["Type"] = 90, ["Details"] = 260
                };
                foreach (DataGridViewColumn c in gridColumns.Columns)
                {
                    if (widths.TryGetValue(c.Name, out var w)) c.Width = w;
                    if (c.Name.EndsWith("description") || c.Name == "Synonyms") c.DefaultCellStyle.WrapMode = DataGridViewTriState.True;
                }
                gridColumns.AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.DisplayedCells;
            };
            lblColumnsTitle = UiKit.SectionTitle("Columns");

            var split = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Vertical, SplitterWidth = 6 };
            split.Panel1.Controls.Add(gridTables);
            split.Panel1.Controls.Add(UiKit.SectionTitle("Tables"));
            split.Panel2.Controls.Add(gridColumns);
            split.Panel2.Controls.Add(lblColumnsTitle);
            Body.Controls.Add(split);
            Body.Controls.Add(hint);
            Body.Controls.Add(lblSummary);
            Load += (s, e) => { try { split.SplitterDistance = Math.Max(360, Width / 3); } catch { /* small window */ } };
        }

        protected override void OnConnectionChanged(bool actionPending)
        {
            if (actionPending) return;
            tableRows.Clear();
            columnRows.Clear();
            if (Service != null) LoadTables();
        }

        private void SaveSettings() => SettingsManager.Instance.Save(typeof(CopilotReadyControl), settings);

        private void OpenSettings()
        {
            using (var f = new AiSettingsForm(settings))
            {
                if (f.ShowDialog(this) == DialogResult.OK)
                {
                    SaveSettings();
                    SetStatus("Settings saved. Scan options apply the next time you load tables.");
                }
            }
        }

        // ---- load and score ---------------------------------------------------------------------

        public void LoadTables()
        {
            var scope = Convert.ToString(cboScope.SelectedItem);
            var solution = scope.StartsWith(SolutionPrefix) ? solutions.FirstOrDefault(x => SolutionPrefix + x.FriendlyName == scope) : null;
            var includeStandard = settings.IncludeStandardColumns;

            Run("Reading tables...", worker =>
            {
                var output = new ScanOutput { Solutions = ReadSolutions() };
                worker.ReportProgress(0, "Reading table list");
                var all = Dv.AllTables(Service).Where(t => t.IsIntersect != true && t.IsPrivate != true).ToList();

                IEnumerable<EntityMetadata> picked;
                if (solution != null)
                {
                    var q = new QueryExpression("solutioncomponent") { ColumnSet = new ColumnSet("objectid") };
                    q.Criteria.AddCondition("solutionid", ConditionOperator.Equal, solution.Id);
                    q.Criteria.AddCondition("componenttype", ConditionOperator.Equal, 1); // Entity
                    var ids = new HashSet<Guid>(Dv.RetrieveAll(Service, q).Select(r => r.GetAttributeValue<Guid>("objectid")));
                    picked = all.Where(t => t.MetadataId.HasValue && ids.Contains(t.MetadataId.Value));
                }
                else if (scope == ScopeCustomisable)
                    picked = all.Where(t => t.IsCustomizable?.Value == true && t.IsValidForAdvancedFind == true);
                else
                {
                    // "Custom" in Dataverse includes Microsoft's own solution tables (msdyn_ and friends), so leave out
                    // tables whose prefix belongs to a Microsoft publisher.
                    var microsoftPrefixes = MicrosoftPrefixes();
                    picked = all.Where(t => t.IsCustomEntity == true &&
                                            !microsoftPrefixes.Any(p => t.LogicalName.StartsWith(p + "_", StringComparison.OrdinalIgnoreCase)));
                }

                var names = picked.Select(t => t.LogicalName).OrderBy(n => n).ToList();
                output.Tables = new List<EntityMetadata>();
                for (var i = 0; i < names.Count; i++)
                {
                    if (worker.CancellationPending) break;
                    worker.ReportProgress(0, "Scanning table " + (i + 1) + " of " + names.Count + ": " + names[i]);
                    output.Tables.Add(Dv.Table(Service, names[i], EntityFilters.Attributes));
                }
                return output;
            },
            result =>
            {
                var output = (ScanOutput)result;
                BindSolutions(output.Solutions);
                BindScan(output.Tables, includeStandard);
            }, cancelable: true);
        }

        private HashSet<string> MicrosoftPrefixes()
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "msdyn", "msdynce", "msdynmkt", "mspp", "adx", "msfp", "mserp", "msa", "msevtmgt", "mspcat" };
            var q = new QueryExpression("publisher") { ColumnSet = new ColumnSet("customizationprefix", "friendlyname", "uniquename") };
            foreach (var p in Dv.RetrieveAll(Service, q, 1000))
            {
                var friendly = p.GetAttributeValue<string>("friendlyname") ?? "";
                var unique = p.GetAttributeValue<string>("uniquename") ?? "";
                var prefix = p.GetAttributeValue<string>("customizationprefix");
                if (string.IsNullOrEmpty(prefix)) continue;
                if (friendly.StartsWith("Microsoft", StringComparison.OrdinalIgnoreCase) || friendly.StartsWith("Dynamics 365", StringComparison.OrdinalIgnoreCase) ||
                    unique.StartsWith("microsoft", StringComparison.OrdinalIgnoreCase) || unique.StartsWith("dynamics365", StringComparison.OrdinalIgnoreCase))
                    set.Add(prefix);
            }
            return set;
        }

        private List<SolutionInfo> ReadSolutions()
        {
            var q = new QueryExpression("solution") { ColumnSet = new ColumnSet("uniquename", "friendlyname", "ismanaged") };
            q.Criteria.AddCondition("isvisible", ConditionOperator.Equal, true);
            q.AddOrder("friendlyname", OrderType.Ascending);
            return Dv.RetrieveAll(Service, q, 2000).Select(r => new SolutionInfo
            {
                Id = r.Id,
                UniqueName = r.GetAttributeValue<string>("uniquename"),
                FriendlyName = r.GetAttributeValue<string>("friendlyname"),
                Managed = r.GetAttributeValue<bool>("ismanaged")
            }).Where(s => s.UniqueName != "Default" && s.UniqueName != "Active" && s.UniqueName != "Basic").ToList();
        }

        private void BindSolutions(List<SolutionInfo> list)
        {
            solutions = list;
            var scope = Convert.ToString(cboScope.SelectedItem);
            cboScope.Items.Clear();
            cboScope.Items.Add(ScopeCustom);
            cboScope.Items.Add(ScopeCustomisable);
            foreach (var s in list) cboScope.Items.Add(SolutionPrefix + s.FriendlyName);
            cboScope.SelectedItem = cboScope.Items.Contains(scope) ? scope : ScopeCustom;

            var saveTo = Convert.ToString(cboSaveTo.SelectedItem);
            cboSaveTo.Items.Clear();
            cboSaveTo.Items.Add(NoSolution);
            foreach (var s in list.Where(x => !x.Managed)) cboSaveTo.Items.Add(s.FriendlyName);
            cboSaveTo.SelectedItem = cboSaveTo.Items.Contains(saveTo) ? saveTo : (cboSaveTo.Items.Count > 1 ? cboSaveTo.Items[1] : NoSolution);
        }

        private readonly Dictionary<string, EntityMetadata> scanned = new Dictionary<string, EntityMetadata>(StringComparer.OrdinalIgnoreCase);

        private void BindScan(List<EntityMetadata> tables, bool includeStandard)
        {
            scanned.Clear();
            tableRows.Clear();
            columnRows.Clear();
            foreach (var t in tables)
            {
                scanned[t.LogicalName] = t;
                AddColumnRow(t.LogicalName, MetadataScan.TableRowKey, Dv.Label(t.DisplayName), "Table", Dv.Label(t.DisplayCollectionName), Dv.Label(t.Description));
                foreach (var a in t.Attributes.Where(a => MetadataScan.IsRelevant(a, t, includeStandard)).OrderBy(a => a.LogicalName))
                    AddColumnRow(t.LogicalName, a.LogicalName, Dv.Label(a.DisplayName), a.AttributeTypeName?.Value?.Replace("Type", "") ?? a.AttributeType?.ToString(),
                        MetadataScan.Describe(a), Dv.Label(a.Description));
                tableRows.Rows.Add(false, t.LogicalName, Dv.Label(t.DisplayName), 0, "", "", MetadataScan.InSearch(t));
            }
            foreach (DataRow r in tableRows.Rows) Rescore(r);
            var sortedView = tableRows.DefaultView;
            sortedView.Sort = "[Score] ASC, [Table] ASC";
            gridTables.DataSource = sortedView;
            UpdateSummary();
            FilterColumns();
            SetStatus("Scanned " + tables.Count + " tables. Lowest scores are at the top.");
        }

        private void AddColumnRow(string table, string column, string display, string type, string details, string current)
        {
            var r = columnRows.NewRow();
            r["Accept"] = false;
            r["Table"] = table;
            r["Column"] = column;
            r["Display name"] = display;
            r["Type"] = type;
            r["Details"] = details;
            r["Current description"] = current;
            r["Proposed description"] = "";
            r["Synonyms"] = "";
            r["Confidence"] = "";
            columnRows.Rows.Add(r);
        }

        private void Rescore(DataRow tableRow)
        {
            var name = Convert.ToString(tableRow["Table"]);
            var rows = columnRows.Select("[Table] = '" + name.Replace("'", "''") + "'");
            var tableDescribed = rows.Any(r => Convert.ToString(r["Column"]) == MetadataScan.TableRowKey && !string.IsNullOrWhiteSpace(Convert.ToString(r["Current description"])));
            var cols = rows.Where(r => Convert.ToString(r["Column"]) != MetadataScan.TableRowKey).ToList();
            var described = cols.Count(r => !string.IsNullOrWhiteSpace(Convert.ToString(r["Current description"])));
            tableRow["Score"] = MetadataScan.Score(tableDescribed, cols.Count, described);
            tableRow["Columns described"] = described + " of " + cols.Count;
            tableRow["Table described"] = tableDescribed ? "Yes" : "No";
        }

        private void UpdateSummary()
        {
            if (tableRows.Rows.Count == 0) { lblSummary.Text = "No tables in this scope."; return; }
            var avg = tableRows.Rows.Cast<DataRow>().Average(r => (int)r["Score"]);
            var missing = columnRows.Rows.Cast<DataRow>().Count(r => string.IsNullOrWhiteSpace(Convert.ToString(r["Current description"])));
            lblSummary.Text = tableRows.Rows.Count + " tables · average readiness " + Math.Round(avg) + "% · " + missing + " descriptions missing";
        }

        private List<string> TargetTables()
        {
            var ticked = tableRows.Rows.Cast<DataRow>().Where(r => r["Select"] is bool b && b).Select(r => Convert.ToString(r["Table"])).ToList();
            if (ticked.Count > 0) return ticked;
            if (gridTables.CurrentRow != null && gridTables.Columns.Contains("Table"))
                return new List<string> { Convert.ToString(gridTables.CurrentRow.Cells["Table"].Value) };
            return new List<string>();
        }

        private void FilterColumns()
        {
            var targets = TargetTables();
            var view = new DataView(columnRows)
            {
                RowFilter = targets.Count == 0 ? "1 = 0" : "[Table] IN (" + string.Join(",", targets.Select(t => "'" + t.Replace("'", "''") + "'")) + ")",
                Sort = "[Table] ASC, [Column] ASC"
            };
            gridColumns.DataSource = view;
            lblColumnsTitle.Text = targets.Count == 1 ? "Columns in " + targets[0] : targets.Count + " tables selected";
        }

        private void TablesFormatting(object sender, DataGridViewCellFormattingEventArgs e)
        {
            if (e.RowIndex < 0 || !gridTables.Columns.Contains("Score") || e.ColumnIndex != gridTables.Columns["Score"].Index) return;
            if (!(e.Value is int score)) return;
            e.CellStyle.BackColor = score >= 80 ? VvBrand.OkBack : score >= 50 ? VvBrand.WarningBack : VvBrand.ProblemBack;
            e.Value = score + "%";
            e.FormattingApplied = true;
        }

        private void ColumnsFormatting(object sender, DataGridViewCellFormattingEventArgs e)
        {
            if (e.RowIndex < 0) return;
            var row = gridColumns.Rows[e.RowIndex];
            if (Convert.ToString(row.Cells["Column"].Value) == MetadataScan.TableRowKey) e.CellStyle.Font = new Font(Font, FontStyle.Bold);
            if (gridColumns.Columns[e.ColumnIndex].Name == "Proposed description" && !string.IsNullOrEmpty(Convert.ToString(e.Value)))
                e.CellStyle.BackColor = Convert.ToString(row.Cells["Confidence"].Value) == "low" ? VvBrand.WarningBack : VvBrand.OkBack;
        }

        // ---- draft ----------------------------------------------------------------------------

        private sealed class DraftOutput
        {
            public Dictionary<string, List<MetadataScan.Suggestion>> ByTable = new Dictionary<string, List<MetadataScan.Suggestion>>();
            public List<string> Errors = new List<string>();
        }

        public void DraftWithAi()
        {
            if (!settings.IsConfigured)
            {
                MessageBox.Show(this, "Set up your AI connection first. Copilot Ready uses your own Azure OpenAI (or compatible) endpoint, so nothing goes through Viral Velocity.",
                    ToolTitle, MessageBoxButtons.OK, MessageBoxIcon.Information);
                OpenSettings();
                if (!settings.IsConfigured) return;
            }
            var targets = TargetTables();
            if (targets.Count == 0)
            {
                MessageBox.Show(this, "Load tables, then tick the ones to describe.", ToolTitle, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            var rewrite = settings.RewriteExisting;
            // Work out what to send while still on the UI thread.
            var work = new List<(EntityMetadata Table, bool IncludeTable, List<AttributeMetadata> Columns)>();
            foreach (var name in targets)
            {
                if (!scanned.TryGetValue(name, out var md)) continue;
                var rows = columnRows.Select("[Table] = '" + name.Replace("'", "''") + "'");
                var needTable = rows.Any(r => Convert.ToString(r["Column"]) == MetadataScan.TableRowKey &&
                                              (rewrite || string.IsNullOrWhiteSpace(Convert.ToString(r["Current description"]))));
                var wanted = new HashSet<string>(rows.Where(r => Convert.ToString(r["Column"]) != MetadataScan.TableRowKey &&
                                                                 (rewrite || string.IsNullOrWhiteSpace(Convert.ToString(r["Current description"]))))
                    .Select(r => Convert.ToString(r["Column"])), StringComparer.OrdinalIgnoreCase);
                var cols = md.Attributes.Where(a => wanted.Contains(a.LogicalName)).OrderBy(a => a.LogicalName).ToList();
                if (needTable || cols.Count > 0) work.Add((md, needTable, cols));
            }
            if (work.Count == 0)
            {
                MessageBox.Show(this, "Everything in the selected tables already has a description. Turn on \"suggest better wording\" in Settings to improve existing ones.",
                    ToolTitle, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            var calls = work.Sum(w => Math.Max(1, (int)Math.Ceiling(w.Columns.Count / 40.0)));
            if (calls > 15 && MessageBox.Show(this, "This sends " + calls + " requests to your AI endpoint. Continue?", ToolTitle,
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;

            var context = settings.OrganisationContext;
            var settingsCopy = settings;
            Run("Drafting descriptions...", worker =>
            {
                var client = new AiClient(settingsCopy);
                var output = new DraftOutput();
                var done = 0;
                foreach (var w in work)
                {
                    if (worker.CancellationPending) break;
                    var list = new List<MetadataScan.Suggestion>();
                    var batches = w.Columns.Select((c, i) => new { c, i }).GroupBy(x => x.i / 40).Select(g => g.Select(x => x.c).ToList()).ToList();
                    if (batches.Count == 0) batches.Add(new List<AttributeMetadata>());
                    for (var b = 0; b < batches.Count; b++)
                    {
                        if (worker.CancellationPending) break;
                        done++;
                        worker.ReportProgress(0, "Drafting " + w.Table.LogicalName + " (request " + done + " of " + calls + ")");
                        try
                        {
                            var prompt = MetadataScan.BuildUserPrompt(w.Table, batches[b], w.IncludeTable && b == 0, context);
                            list.AddRange(MetadataScan.Parse(client.Complete(MetadataScan.SystemPrompt, prompt)));
                        }
                        catch (Exception ex)
                        {
                            output.Errors.Add(w.Table.LogicalName + ": " + ex.Message);
                            if (output.Errors.Count >= 3 && output.ByTable.Count == 0) return output; // stop early on config errors
                        }
                    }
                    output.ByTable[w.Table.LogicalName] = list;
                }
                return output;
            },
            result =>
            {
                var output = (DraftOutput)result;
                var applied = 0;
                foreach (var kv in output.ByTable)
                {
                    foreach (var s in kv.Value)
                    {
                        if (string.IsNullOrWhiteSpace(s.Description)) continue;
                        var row = columnRows.Select("[Table] = '" + kv.Key.Replace("'", "''") + "' AND [Column] = '" + s.Name.Replace("'", "''") + "'").FirstOrDefault();
                        if (row == null) continue;
                        row["Proposed description"] = s.Description;
                        row["Synonyms"] = s.Synonyms;
                        row["Confidence"] = s.Confidence;
                        row["Accept"] = s.Confidence != "low";
                        applied++;
                    }
                }
                gridColumns.Refresh();
                SetStatus(applied + " descriptions drafted. Edit anything that's not right, untick what you don't want, then Save accepted.");
                if (output.Errors.Count > 0)
                    MessageBox.Show(this, "Some requests failed:\r\n\r\n" + string.Join("\r\n", output.Errors.Take(8)), ToolTitle, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }, cancelable: true);
        }

        // ---- save -----------------------------------------------------------------------------

        private sealed class SaveOutput
        {
            public List<DataRow> Saved = new List<DataRow>();
            public List<string> Errors = new List<string>();
            public int Tables;
        }

        public void SaveAccepted()
        {
            var accepted = columnRows.Rows.Cast<DataRow>()
                .Where(r => r["Accept"] is bool b && b && !string.IsNullOrWhiteSpace(Convert.ToString(r["Proposed description"]))).ToList();
            if (accepted.Count == 0)
            {
                MessageBox.Show(this, "Nothing is ticked to save.", ToolTitle, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            var saveTo = Convert.ToString(cboSaveTo.SelectedItem);
            var solution = solutions.FirstOrDefault(s => !s.Managed && s.FriendlyName == saveTo);
            var tableCount = accepted.Select(r => r["Table"]).Distinct().Count();
            var where = solution == null ? "without adding them to a solution (they land in the default solution)" : "into the \"" + solution.FriendlyName + "\" solution";
            if (MessageBox.Show(this, "Save " + accepted.Count + " descriptions on " + tableCount + " tables " + where + ", then publish those tables?\r\n\r\n" +
                                      "Changing descriptions on Microsoft tables creates an unmanaged layer, like any customisation.",
                    ToolTitle, MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;

            var lcid = Org?.LanguageCode ?? 1033;
            var solutionName = solution?.UniqueName;
            var items = accepted.Select(r => new
            {
                Row = r,
                Table = Convert.ToString(r["Table"]),
                Column = Convert.ToString(r["Column"]),
                Text = Convert.ToString(r["Proposed description"]).Trim()
            }).ToList();

            Run("Saving descriptions...", worker =>
            {
                var output = new SaveOutput();
                foreach (var group in items.GroupBy(i => i.Table))
                {
                    if (worker.CancellationPending) break;
                    worker.ReportProgress(0, "Saving " + group.Key);
                    var changed = false;
                    foreach (var item in group)
                    {
                        try
                        {
                            if (item.Column == MetadataScan.TableRowKey)
                            {
                                var em = Dv.Table(Service, item.Table, EntityFilters.Entity);
                                if (em.IsCustomizable?.Value == false) { output.Errors.Add(item.Table + ": table isn't customisable."); continue; }
                                em.Description = new Microsoft.Xrm.Sdk.Label(item.Text, lcid);
                                Service.Execute(new UpdateEntityRequest { Entity = em, MergeLabels = true, SolutionUniqueName = solutionName });
                            }
                            else
                            {
                                var am = ((RetrieveAttributeResponse)Service.Execute(new RetrieveAttributeRequest
                                {
                                    EntityLogicalName = item.Table,
                                    LogicalName = item.Column,
                                    RetrieveAsIfPublished = true
                                })).AttributeMetadata;
                                if (am.IsCustomizable?.Value == false) { output.Errors.Add(item.Table + "." + item.Column + ": column isn't customisable."); continue; }
                                am.Description = new Microsoft.Xrm.Sdk.Label(item.Text, lcid);
                                Service.Execute(new UpdateAttributeRequest { EntityName = item.Table, Attribute = am, MergeLabels = true, SolutionUniqueName = solutionName });
                            }
                            output.Saved.Add(item.Row);
                            changed = true;
                        }
                        catch (Exception ex)
                        {
                            output.Errors.Add(item.Table + "." + item.Column + ": " + UiKit.FirstLine(Dv.Message(ex), 200));
                        }
                    }
                    if (!changed) continue;
                    worker.ReportProgress(0, "Publishing " + group.Key);
                    try
                    {
                        Service.Execute(new PublishXmlRequest { ParameterXml = "<importexportxml><entities><entity>" + group.Key + "</entity></entities></importexportxml>" });
                        output.Tables++;
                    }
                    catch (Exception ex) { output.Errors.Add(group.Key + ": saved but couldn't publish: " + UiKit.FirstLine(Dv.Message(ex), 200)); }
                }
                return output;
            },
            result =>
            {
                var output = (SaveOutput)result;
                foreach (var row in output.Saved)
                {
                    row["Current description"] = row["Proposed description"];
                    row["Proposed description"] = "";
                    row["Accept"] = false;
                }
                foreach (var table in output.Saved.Select(r => Convert.ToString(r["Table"])).Distinct())
                {
                    var tr = tableRows.Select("[Table] = '" + table.Replace("'", "''") + "'").FirstOrDefault();
                    if (tr != null) Rescore(tr);
                }
                UpdateSummary();
                gridColumns.Refresh();
                SetStatus("Saved " + output.Saved.Count + " descriptions and published " + output.Tables + " tables.");
                if (output.Errors.Count > 0)
                    MessageBox.Show(this, output.Errors.Count + " item(s) weren't saved:\r\n\r\n" + string.Join("\r\n", output.Errors.Take(12)),
                        ToolTitle, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }, cancelable: true);
        }

        private void ExportCsv()
        {
            if (columnRows.Rows.Count == 0) return;
            var path = UiKit.AskSavePath(this, "Copilot-Ready-" + UiKit.SafeFileName(Org?.FriendlyName ?? "environment") + ".csv", "CSV file (*.csv)|*.csv");
            if (path == null) return;
            Csv.Write(path, columnRows);
            SetStatus("Saved " + path + ". The Synonyms column can be pasted into Copilot Studio knowledge sources that support synonyms.");
        }
    }
}
