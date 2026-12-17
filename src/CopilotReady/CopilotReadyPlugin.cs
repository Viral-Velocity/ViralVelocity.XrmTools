using System.ComponentModel.Composition;
using XrmToolBox.Extensibility;
using XrmToolBox.Extensibility.Interfaces;

namespace ViralVelocity.CopilotReady
{
    [Export(typeof(IXrmToolBoxPlugin)),
     ExportMetadata("Name", "Copilot Ready"),
     ExportMetadata("Description", "Score how well your tables are described for Copilot and agents, draft missing table and column descriptions with your own Azure OpenAI, review them, and save them to a solution. Free from Viral Velocity."),
     ExportMetadata("SmallImageBase64", ToolIcons.Small),
     ExportMetadata("BigImageBase64", ToolIcons.Big),
     ExportMetadata("BackgroundColor", "#F3F8FA"),
     ExportMetadata("PrimaryFontColor", "#0E1422"),
     ExportMetadata("SecondaryFontColor", "#0F766E")]
    public class CopilotReadyPlugin : PluginBase
    {
        public override IXrmToolBoxPluginControl GetControl() => new CopilotReadyControl();
    }

    /// <summary>Saved per user through XrmToolBox's settings manager. The API key is stored encrypted with Windows DPAPI.</summary>
    public class CopilotReadySettings
    {
        /// <summary>"AzureOpenAI" or "OpenAICompatible".</summary>
        public string Provider { get; set; } = "AzureOpenAI";
        /// <summary>Azure: https://your-resource.openai.azure.com · Compatible: base URL such as https://api.openai.com/v1</summary>
        public string Endpoint { get; set; } = "";
        /// <summary>Azure deployment name, or model name for compatible endpoints.</summary>
        public string Deployment { get; set; } = "";
        public string ApiVersion { get; set; } = "2024-10-21";
        public string ProtectedKey { get; set; } = "";
        /// <summary>Optional notes about the organisation and its terms, sent with every request.</summary>
        public string OrganisationContext { get; set; } = "";
        public bool IncludeStandardColumns { get; set; }
        public bool RewriteExisting { get; set; }

        public bool IsConfigured => !string.IsNullOrWhiteSpace(Endpoint) && !string.IsNullOrWhiteSpace(Deployment) && !string.IsNullOrWhiteSpace(ProtectedKey);
    }
}
