using System.ComponentModel.Composition;
using XrmToolBox.Extensibility;
using XrmToolBox.Extensibility.Interfaces;

namespace ViralVelocity.MorningCheck
{
    [Export(typeof(IXrmToolBoxPlugin)),
     ExportMetadata("Name", "Morning Check"),
     ExportMetadata("Description", "One-click daily health check: failed flows, plug-in errors, stuck system jobs, broken connections, deployments and record growth. Free from Viral Velocity."),
     ExportMetadata("SmallImageBase64", ToolIcons.Small),
     ExportMetadata("BigImageBase64", ToolIcons.Big),
     ExportMetadata("BackgroundColor", "#F3F8FA"),
     ExportMetadata("PrimaryFontColor", "#0E1422"),
     ExportMetadata("SecondaryFontColor", "#0F766E")]
    public class MorningCheckPlugin : PluginBase
    {
        public override IXrmToolBoxPluginControl GetControl() => new MorningCheckControl();
    }

    /// <summary>Saved per user through XrmToolBox's settings manager.</summary>
    public class MorningCheckSettings
    {
        public int LookbackHours { get; set; } = 24;
        public bool RunWhenOpened { get; set; } = true;
    }
}
