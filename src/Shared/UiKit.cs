using System;
using System.Data;
using System.Drawing;
using System.Reflection;
using System.Windows.Forms;

namespace ViralVelocity.XrmTools.Shared
{
    /// <summary>Consistent, fast WinForms building blocks for the tools.</summary>
    public static class UiKit
    {
        public static DataGridView CreateGrid(bool readOnly = true)
        {
            var grid = new DataGridView
            {
                Dock = DockStyle.Fill,
                ReadOnly = readOnly,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                AllowUserToResizeRows = false,
                RowHeadersVisible = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                MultiSelect = true,
                BackgroundColor = Color.White,
                BorderStyle = BorderStyle.None,
                CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal,
                GridColor = VvBrand.Border,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.None,
                ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize,
                EnableHeadersVisualStyles = false
            };
            grid.ColumnHeadersDefaultCellStyle.BackColor = VvBrand.Surface;
            grid.ColumnHeadersDefaultCellStyle.ForeColor = VvBrand.Navy;
            grid.ColumnHeadersDefaultCellStyle.Font = new Font("Segoe UI Semibold", 9F);
            grid.ColumnHeadersDefaultCellStyle.Padding = new Padding(2, 4, 2, 4);
            grid.DefaultCellStyle.SelectionBackColor = ColorTranslator.FromHtml("#CCF5EE");
            grid.DefaultCellStyle.SelectionForeColor = VvBrand.Navy;
            grid.DefaultCellStyle.WrapMode = DataGridViewTriState.False;

            // Double buffering makes large grids scroll smoothly.
            typeof(DataGridView).InvokeMember("DoubleBuffered",
                BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.SetProperty, null, grid, new object[] { true });

            grid.DataBindingComplete += (s, e) => SizeColumns(grid);
            grid.DataError += (s, e) => { e.ThrowException = false; };
            return grid;
        }

        /// <summary>Sizes columns to content, capped so long text columns don't push everything off screen.</summary>
        public static void SizeColumns(DataGridView grid, int maxWidth = 420)
        {
            if (grid.Columns.Count == 0) return;
            grid.AutoResizeColumns(DataGridViewAutoSizeColumnsMode.DisplayedCells);
            foreach (DataGridViewColumn c in grid.Columns)
            {
                if (c.Width > maxWidth) c.Width = maxWidth;
                if (c.Width < 60) c.Width = 60;
            }
        }

        public static void HideColumns(DataGridView grid, params string[] names)
        {
            foreach (var n in names)
                if (grid.Columns.Contains(n)) grid.Columns[n].Visible = false;
        }

        public static Label SectionTitle(string text)
        {
            return new Label
            {
                Text = text,
                Dock = DockStyle.Top,
                Height = 30,
                Font = new Font("Segoe UI Semibold", 11F),
                ForeColor = VvBrand.Navy,
                TextAlign = ContentAlignment.MiddleLeft,
                Padding = new Padding(2, 0, 0, 0)
            };
        }

        public static Label InfoBanner(string text)
        {
            return new Label
            {
                Text = text,
                Dock = DockStyle.Top,
                AutoSize = false,
                Height = 44,
                BackColor = VvBrand.InfoBack,
                ForeColor = VvBrand.Navy,
                Padding = new Padding(8, 4, 8, 4),
                TextAlign = ContentAlignment.MiddleLeft
            };
        }

        /// <summary>Automated UI tests set these to skip the file and text dialogs. Leave null in normal use.</summary>
        public static Func<string, string> SavePathOverride;
        public static Func<string, string> PromptOverride;

        public static string AskSavePath(IWin32Window owner, string defaultName, string filter)
        {
            if (SavePathOverride != null) return SavePathOverride(defaultName);
            using (var dlg = new SaveFileDialog { FileName = defaultName, Filter = filter, OverwritePrompt = true })
            {
                return dlg.ShowDialog(owner) == DialogResult.OK ? dlg.FileName : null;
            }
        }

        /// <summary>A one-line text prompt. Returns null if cancelled.</summary>
        public static string Prompt(IWin32Window owner, string title, string label, string defaultValue = "")
        {
            if (PromptOverride != null) return PromptOverride(label);
            using (var f = new Form
            {
                Text = title,
                FormBorderStyle = FormBorderStyle.FixedDialog,
                StartPosition = FormStartPosition.CenterParent,
                MinimizeBox = false,
                MaximizeBox = false,
                ClientSize = new Size(420, 120),
                Font = new Font("Segoe UI", 9F)
            })
            {
                var lbl = new Label { Text = label, Location = new Point(12, 12), Size = new Size(396, 20) };
                var txt = new TextBox { Text = defaultValue ?? "", Location = new Point(12, 36), Size = new Size(396, 24) };
                var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, Location = new Point(252, 76), Size = new Size(75, 28) };
                var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Location = new Point(333, 76), Size = new Size(75, 28) };
                f.Controls.AddRange(new Control[] { lbl, txt, ok, cancel });
                f.AcceptButton = ok;
                f.CancelButton = cancel;
                return f.ShowDialog(owner) == DialogResult.OK ? txt.Text.Trim() : null;
            }
        }

        public static string SafeFileName(string text)
        {
            foreach (var c in System.IO.Path.GetInvalidFileNameChars()) text = text.Replace(c, '-');
            return text.Replace(' ', '-');
        }

        public static DataTable NewTable(params string[] columns)
        {
            var t = new DataTable();
            foreach (var c in columns) t.Columns.Add(c);
            return t;
        }

        public static string FirstLine(string text, int max = 240)
        {
            if (string.IsNullOrEmpty(text)) return "";
            var line = text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            var s = line.Length > 0 ? line[0].Trim() : "";
            return s.Length > max ? s.Substring(0, max) + "…" : s;
        }

        public static string Local(DateTime? utc)
        {
            if (!utc.HasValue) return "";
            var v = utc.Value.Kind == DateTimeKind.Local ? utc.Value : utc.Value.ToLocalTime();
            return v.ToString("yyyy-MM-dd HH:mm:ss");
        }
    }
}
