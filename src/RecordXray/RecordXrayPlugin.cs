using System.ComponentModel.Composition;
using XrmToolBox.Extensibility;
using XrmToolBox.Extensibility.Interfaces;

namespace ViralVelocity.RecordXray
{
    [Export(typeof(IXrmToolBoxPlugin)),
     ExportMetadata("Name", "Record X-ray"),
     ExportMetadata("Description", "Paste a record URL and see its whole story on one timeline: field changes, plug-ins, flow runs, system jobs, sharing and every column. Free from Viral Velocity."),
     ExportMetadata("SmallImageBase64", ToolIcons.Small),
     ExportMetadata("BigImageBase64", ToolIcons.Big),
     ExportMetadata("BackgroundColor", "#F3F8FA"),
     ExportMetadata("PrimaryFontColor", "#0E1422"),
     ExportMetadata("SecondaryFontColor", "#0F766E")]
    public class RecordXrayPlugin : PluginBase
    {
        public override IXrmToolBoxPluginControl GetControl() => new RecordXrayControl();
    }
}
