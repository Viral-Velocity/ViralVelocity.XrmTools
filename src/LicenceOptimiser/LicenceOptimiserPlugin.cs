using System.ComponentModel.Composition;
using XrmToolBox.Extensibility;
using XrmToolBox.Extensibility.Interfaces;

namespace ViralVelocity.LicenceOptimiser
{
    [Export(typeof(IXrmToolBoxPlugin)),
     ExportMetadata("Name", "Licence Optimiser"),
     ExportMetadata("Description", "See who signs in, what each user actually changes, and whether they write to Dynamics 365 restricted tables, then flag licences worth reviewing. Free from Viral Velocity."),
     ExportMetadata("SmallImageBase64", ToolIcons.Small),
     ExportMetadata("BigImageBase64", ToolIcons.Big),
     ExportMetadata("BackgroundColor", "#F3F8FA"),
     ExportMetadata("PrimaryFontColor", "#0E1422"),
     ExportMetadata("SecondaryFontColor", "#0F766E")]
    public class LicenceOptimiserPlugin : PluginBase
    {
        public override IXrmToolBoxPluginControl GetControl() => new LicenceOptimiserControl();
    }

    public class LicenceOptimiserSettings
    {
        /// <summary>How far back to look at sign-ins and changes.</summary>
        public int ActivityDays { get; set; } = 90;
        /// <summary>No sign-in or change for this long counts as inactive.</summary>
        public int InactiveDays { get; set; } = 30;
        /// <summary>At or below this many changed records in the window, a user counts as a light user.</summary>
        public int LightUserMaxChanges { get; set; } = 20;
        /// <summary>True scans every searchable table; false scans restricted, custom and core tables only.</summary>
        public bool ScanAllTables { get; set; }
        public string LastCsvPath { get; set; } = "";
    }
}
