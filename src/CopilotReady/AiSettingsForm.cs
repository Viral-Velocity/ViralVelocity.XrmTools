using System;
using System.Drawing;
using System.Windows.Forms;
using ViralVelocity.XrmTools.Shared;

namespace ViralVelocity.CopilotReady
{
    /// <summary>Where to send drafting requests. Nothing is sent anywhere until the user clicks Draft.</summary>
    internal sealed class AiSettingsForm : Form
    {
        private readonly ComboBox cboProvider;
        private readonly TextBox txtEndpoint;
        private readonly TextBox txtDeployment;
        private readonly TextBox txtVersion;
        private readonly TextBox txtKey;
        private readonly TextBox txtContext;
        private readonly CheckBox chkStandard;
        private readonly CheckBox chkRewrite;
        private readonly Label lblVersion;
        private readonly Label lblDeployment;
        private readonly Label lblEndpoint;
        private readonly CopilotReadySettings settings;

        public AiSettingsForm(CopilotReadySettings settings)
        {
            this.settings = settings;
            Text = "Copilot Ready: AI and scan settings";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MaximizeBox = false;
            MinimizeBox = false;
            ClientSize = new Size(520, 470);
            Font = new Font("Segoe UI", 9F);
            BackColor = Color.White;

            var y = 14;
            Controls.Add(Lbl("Provider", 14, y));
            cboProvider = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Location = new Point(150, y - 3), Width = 350 };
            cboProvider.Items.AddRange(new object[] { "Azure OpenAI", "OpenAI-compatible endpoint" });
            cboProvider.SelectedIndex = string.Equals(settings.Provider, "OpenAICompatible", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
            cboProvider.SelectedIndexChanged += (s, e) => UpdateLabels();
            Controls.Add(cboProvider);

            y += 34; lblEndpoint = Lbl("Endpoint", 14, y); Controls.Add(lblEndpoint);
            txtEndpoint = new TextBox { Location = new Point(150, y - 3), Width = 350, Text = settings.Endpoint };
            Controls.Add(txtEndpoint);

            y += 34; lblDeployment = Lbl("Deployment", 14, y); Controls.Add(lblDeployment);
            txtDeployment = new TextBox { Location = new Point(150, y - 3), Width = 350, Text = settings.Deployment };
            Controls.Add(txtDeployment);

            y += 34; lblVersion = Lbl("API version", 14, y); Controls.Add(lblVersion);
            txtVersion = new TextBox { Location = new Point(150, y - 3), Width = 160, Text = settings.ApiVersion };
            Controls.Add(txtVersion);

            y += 34; Controls.Add(Lbl("API key", 14, y));
            txtKey = new TextBox { Location = new Point(150, y - 3), Width = 350, UseSystemPasswordChar = true };
            txtKey.Text = string.IsNullOrEmpty(settings.ProtectedKey) ? "" : "••••••••";
            Controls.Add(txtKey);
            y += 24;
            Controls.Add(new Label { Text = "Stored encrypted for your Windows account only. Leave the dots to keep the saved key.", Location = new Point(150, y), Size = new Size(350, 30), ForeColor = Color.DimGray });

            y += 38; Controls.Add(Lbl("Organisation context", 14, y));
            txtContext = new TextBox { Location = new Point(150, y - 3), Width = 350, Height = 90, Multiline = true, ScrollBars = ScrollBars.Vertical, Text = settings.OrganisationContext };
            Controls.Add(txtContext);
            y += 92;
            Controls.Add(new Label { Text = "Optional. For example: \"UK housing association. A tenancy is a rental agreement; arrears means rent owed.\"", Location = new Point(150, y), Size = new Size(350, 32), ForeColor = Color.DimGray });

            y += 40;
            chkStandard = new CheckBox { Text = "Include standard (Microsoft) columns, not only custom ones", Location = new Point(150, y), AutoSize = true, Checked = settings.IncludeStandardColumns };
            Controls.Add(chkStandard);
            y += 26;
            chkRewrite = new CheckBox { Text = "Also suggest better wording for existing descriptions", Location = new Point(150, y), AutoSize = true, Checked = settings.RewriteExisting };
            Controls.Add(chkRewrite);

            var ok = new Button { Text = "Save", DialogResult = DialogResult.OK, Location = new Point(344, 430), Size = new Size(76, 28) };
            var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Location = new Point(426, 430), Size = new Size(76, 28) };
            ok.Click += (s, e) => SaveBack();
            Controls.Add(ok);
            Controls.Add(cancel);
            AcceptButton = ok;
            CancelButton = cancel;

            var privacy = new LinkLabel { Text = "What gets sent?", Location = new Point(14, 436), AutoSize = true, LinkColor = VvBrand.TealDark };
            privacy.LinkClicked += (s, e) => MessageBox.Show(this,
                "Only metadata is sent: table and column names, types, choice labels, existing descriptions and your organisation context. " +
                "No record data is ever sent. Requests go straight from this PC to the endpoint you set here.",
                "What gets sent", MessageBoxButtons.OK, MessageBoxIcon.Information);
            Controls.Add(privacy);

            UpdateLabels();
        }

        private static Label Lbl(string text, int x, int y) => new Label { Text = text, Location = new Point(x, y), AutoSize = true };

        private void UpdateLabels()
        {
            var azure = cboProvider.SelectedIndex == 0;
            lblEndpoint.Text = azure ? "Resource endpoint" : "Base URL";
            lblDeployment.Text = azure ? "Deployment name" : "Model";
            lblVersion.Visible = txtVersion.Visible = azure;
            if (string.IsNullOrEmpty(txtEndpoint.Text))
                txtEndpoint.Text = azure ? "https://your-resource.openai.azure.com" : "https://api.openai.com/v1";
        }

        private void SaveBack()
        {
            settings.Provider = cboProvider.SelectedIndex == 0 ? "AzureOpenAI" : "OpenAICompatible";
            settings.Endpoint = txtEndpoint.Text.Trim();
            settings.Deployment = txtDeployment.Text.Trim();
            settings.ApiVersion = txtVersion.Text.Trim();
            if (txtKey.Text != "••••••••") settings.ProtectedKey = SecretStore.Protect(txtKey.Text.Trim());
            settings.OrganisationContext = txtContext.Text.Trim();
            settings.IncludeStandardColumns = chkStandard.Checked;
            settings.RewriteExisting = chkRewrite.Checked;
        }
    }
}
