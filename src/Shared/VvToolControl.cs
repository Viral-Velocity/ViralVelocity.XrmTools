using System;
using System.ComponentModel;
using System.Drawing;
using System.Windows.Forms;
using McTools.Xrm.Connection;
using Microsoft.Xrm.Sdk;
using XrmToolBox.Extensibility;
using XrmToolBox.Extensibility.Interfaces;

namespace ViralVelocity.XrmTools.Shared
{
    /// <summary>
    /// Base control for every tool: toolbar on top, branded status bar at the bottom,
    /// About/Help/GitHub menu entries, and a safe wrapper around XrmToolBox's WorkAsync.
    /// </summary>
    public abstract class VvToolControl : PluginControlBase, IGitHubPlugin, IHelpPlugin, IAboutPlugin
    {
        protected readonly ToolStrip Toolbar;
        protected readonly Panel Body;
        private readonly StatusStrip footer;
        private readonly ToolStripStatusLabel statusLabel;

        protected abstract string ToolTitle { get; }
        protected abstract string ToolSlug { get; }
        protected abstract string ToolTagline { get; }

        protected OrgInfo Org { get; private set; }

        protected VvToolControl()
        {
            Font = new Font("Segoe UI", 9F);
            BackColor = Color.White;

            Body = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Padding = new Padding(8) };

            Toolbar = new ToolStrip
            {
                Dock = DockStyle.Top,
                GripStyle = ToolStripGripStyle.Hidden,
                BackColor = VvBrand.Surface,
                Padding = new Padding(6, 4, 6, 4),
                ImageScalingSize = new Size(16, 16)
            };

            footer = new StatusStrip { Dock = DockStyle.Bottom, BackColor = VvBrand.Surface, SizingGrip = false };
            statusLabel = new ToolStripStatusLabel { Spring = true, TextAlign = ContentAlignment.MiddleLeft, Text = "Connect to an environment to start." };
            var brand = new ToolStripStatusLabel
            {
                IsLink = true,
                LinkColor = VvBrand.TealDark,
                ActiveLinkColor = VvBrand.Teal,
                Text = "Free tool by " + VvBrand.Company + " · get a free architecture review",
                ToolTipText = VvBrand.Strapline + " — " + VvBrand.Website
            };
            brand.Click += (s, e) => VvBrand.Open(VvBrand.Link(ToolSlug, VvBrand.ReviewPath));
            footer.Items.Add(statusLabel);
            footer.Items.Add(brand);

            // Fill first, then the docked bars, so the body takes the remaining space.
            Controls.Add(Body);
            Controls.Add(Toolbar);
            Controls.Add(footer);
        }

        // ---- XrmToolBox integration -------------------------------------------------------

        public string RepositoryName => VvBrand.GitHubRepo;
        public string UserName => VvBrand.GitHubUser;
        public string HelpUrl => VvBrand.RepoUrl + "/blob/main/docs/" + ToolSlug + ".md";

        public void ShowAboutDialog()
        {
            using (var dlg = new VvAboutForm(ToolTitle, ToolTagline, ToolSlug, GetType().Assembly.GetName().Version.ToString()))
            {
                dlg.ShowDialog(this);
            }
        }

        public override void UpdateConnection(IOrganizationService newService, ConnectionDetail detail, string actionName, object parameter)
        {
            // Org details must be ready before base.UpdateConnection, which may invoke the pending action.
            Org = null;
            if (newService != null)
            {
                try { Org = OrgInfo.Load(newService); }
                catch (Exception ex) { LogWarning("Could not read organisation details: {0}", ex.Message); }
            }
            base.UpdateConnection(newService, detail, actionName, parameter);
            SetStatus(Org != null ? "Connected to " + Org.FriendlyName + "." : "Connected.");
            OnConnectionChanged(!string.IsNullOrEmpty(actionName));
        }

        /// <summary>
        /// Called after every connection change, on the UI thread. actionPending is true when the connection
        /// was opened to run a specific action (XrmToolBox has already started that action).
        /// </summary>
        protected virtual void OnConnectionChanged(bool actionPending) { }

        // ---- helpers ---------------------------------------------------------------------

        protected void SetStatus(string text)
        {
            if (InvokeRequired) { BeginInvoke(new Action(() => SetStatus(text))); return; }
            statusLabel.Text = text ?? "";
        }

        protected ToolStripButton AddButton(string text, string tooltip, EventHandler onClick, bool bold = false)
        {
            var b = new ToolStripButton(text) { ToolTipText = tooltip, DisplayStyle = ToolStripItemDisplayStyle.Text };
            if (bold) b.Font = new Font(Font, FontStyle.Bold);
            b.Click += onClick;
            Toolbar.Items.Add(b);
            return b;
        }

        protected void AddSeparator() => Toolbar.Items.Add(new ToolStripSeparator());

        protected ToolStripLabel AddLabel(string text)
        {
            var l = new ToolStripLabel(text);
            Toolbar.Items.Add(l);
            return l;
        }

        /// <summary>
        /// Runs work off the UI thread with XrmToolBox's progress overlay.
        /// The work function may call worker.ReportProgress(0, "message") to update the overlay text.
        /// Errors are shown in XrmToolBox's error dialog; onDone runs on the UI thread with the result.
        /// </summary>
        protected void Run(string message, Func<BackgroundWorker, object> work, Action<object> onDone, bool cancelable = false)
        {
            WorkAsync(new WorkAsyncInfo
            {
                Message = message,
                IsCancelable = cancelable,
                Work = (worker, args) =>
                {
                    args.Result = work(worker);
                    if (worker.CancellationPending) args.Cancel = true;
                },
                ProgressChanged = e =>
                {
                    if (e.UserState is string text) SetWorkingMessage(text);
                },
                PostWorkCallBack = e =>
                {
                    if (e.Error != null)
                    {
                        LogError("{0}: {1}", ToolTitle, e.Error);
                        ShowErrorDialog(e.Error, ToolTitle);
                        SetStatus("Something went wrong: " + e.Error.Message);
                        return;
                    }
                    if (e.Cancelled)
                    {
                        SetStatus("Cancelled.");
                        return;
                    }
                    onDone?.Invoke(e.Result);
                }
            });
        }

        protected bool EnsureConnected()
        {
            if (Service != null) return true;
            MessageBox.Show(this, "Connect to an environment first (use the Connect button in XrmToolBox).", ToolTitle,
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return false;
        }
    }
}
