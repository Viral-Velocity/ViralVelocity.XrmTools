using System.Drawing;
using System.Windows.Forms;

namespace ViralVelocity.XrmTools.Shared
{
    /// <summary>Small branded About box shown from XrmToolBox's tool menu.</summary>
    internal sealed class VvAboutForm : Form
    {
        public VvAboutForm(string toolTitle, string tagline, string toolSlug, string version)
        {
            Text = "About " + toolTitle;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MaximizeBox = false;
            MinimizeBox = false;
            ClientSize = new Size(440, 270);
            BackColor = Color.White;
            Font = new Font("Segoe UI", 9F);

            var header = new Panel { Dock = DockStyle.Top, Height = 78, BackColor = VvBrand.Navy };
            header.Controls.Add(new Label
            {
                Text = toolTitle,
                ForeColor = Color.White,
                Font = new Font("Segoe UI Semibold", 16F),
                AutoSize = true,
                Location = new Point(18, 12)
            });
            header.Controls.Add(new Label
            {
                Text = "by " + VvBrand.Company + "  ·  version " + version,
                ForeColor = VvBrand.Teal,
                AutoSize = true,
                Location = new Point(20, 48)
            });

            var body = new Label
            {
                Text = tagline + "\r\n\r\nFree and open source (MIT). Built by " + VvBrand.Company +
                       ", a " + VvBrand.Strapline + " specialising in Power Platform, Dynamics 365, Azure and AI.",
                Location = new Point(20, 92),
                Size = new Size(400, 90)
            };

            var site = MakeLink("viralvelocity.co.uk", VvBrand.Link(toolSlug), 20, 190);
            var review = MakeLink("Book a free 30-minute architecture review", VvBrand.Link(toolSlug, VvBrand.ReviewPath), 20, 212);
            var repo = MakeLink("Source code and issues on GitHub", VvBrand.RepoUrl, 20, 234);

            var ok = new Button { Text = "Close", DialogResult = DialogResult.OK, Location = new Point(344, 228), Size = new Size(76, 28) };
            AcceptButton = ok;
            CancelButton = ok;

            Controls.AddRange(new Control[] { header, body, site, review, repo, ok });
        }

        private static LinkLabel MakeLink(string text, string url, int x, int y)
        {
            var link = new LinkLabel { Text = text, AutoSize = true, Location = new Point(x, y), LinkColor = VvBrand.TealDark };
            link.LinkClicked += (s, e) => VvBrand.Open(url);
            return link;
        }
    }
}
