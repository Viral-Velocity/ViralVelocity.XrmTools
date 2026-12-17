using System;
using System.Diagnostics;
using System.Drawing;

namespace ViralVelocity.XrmTools.Shared
{
    /// <summary>
    /// Brand constants and links used by every tool in the suite.
    /// GitHubUser is the GitHub organisation that hosts the repo.
    /// </summary>
    public static class VvBrand
    {
        public const string Company = "Viral Velocity";
        public const string Strapline = "UK Microsoft & AWS consultancy";
        public const string Website = "https://viralvelocity.co.uk/";
        public const string ReviewPath = "architecture-review/";

        public const string GitHubUser = "Viral-Velocity";
        public const string GitHubRepo = "ViralVelocity.XrmTools";

        public static readonly Color Navy = ColorTranslator.FromHtml("#0E1422");
        public static readonly Color Teal = ColorTranslator.FromHtml("#2DD4BF");
        public static readonly Color TealDark = ColorTranslator.FromHtml("#0F766E");
        public static readonly Color Surface = ColorTranslator.FromHtml("#F3F8FA");
        public static readonly Color Border = ColorTranslator.FromHtml("#D6E2E8");

        public static readonly Color ProblemBack = ColorTranslator.FromHtml("#FDE8E8");
        public static readonly Color WarningBack = ColorTranslator.FromHtml("#FFF4D6");
        public static readonly Color OkBack = ColorTranslator.FromHtml("#E6F7F1");
        public static readonly Color InfoBack = ColorTranslator.FromHtml("#EAF2FB");
        public static readonly Color SkippedBack = ColorTranslator.FromHtml("#F1F1F1");

        public static string RepoUrl => "https://github.com/" + GitHubUser + "/" + GitHubRepo;

        /// <summary>A link to the Viral Velocity site, tagged so visits from the tools show up in analytics.</summary>
        public static string Link(string toolSlug, string path = "")
        {
            return Website + path + "?utm_source=xrmtoolbox&utm_medium=tool&utm_campaign=" + Uri.EscapeDataString(toolSlug ?? "suite");
        }

        public static void Open(string url)
        {
            if (string.IsNullOrWhiteSpace(url)) return;
            try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
            catch { /* no default browser; nothing useful to do */ }
        }
    }
}
