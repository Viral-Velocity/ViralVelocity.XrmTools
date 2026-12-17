using System;
using System.ComponentModel;
using System.Data;
using Microsoft.Xrm.Sdk;
using ViralVelocity.XrmTools.Shared;

namespace ViralVelocity.MorningCheck.Checks
{
    public enum Severity { Ok = 0, Info = 1, Skipped = 2, Warning = 3, Problem = 4 }

    public sealed class CheckContext
    {
        public IOrganizationService Service { get; set; }
        public OrgInfo Org { get; set; }
        public DateTime SinceUtc { get; set; }
        public int LookbackHours { get; set; }
        public BackgroundWorker Worker { get; set; }
        public string DataFolder { get; set; }
    }

    public sealed class CheckResult
    {
        public string Name { get; set; }
        public Severity Severity { get; set; }
        public string Summary { get; set; }
        public int Count { get; set; }
        /// <summary>One line on what to do about it.</summary>
        public string Advice { get; set; }
        /// <summary>Detail rows. A hidden "_url" column, when present, is opened on double-click.</summary>
        public DataTable Details { get; set; }

        public static CheckResult Skipped(string name, string reason) =>
            new CheckResult { Name = name, Severity = Severity.Skipped, Summary = reason, Details = new DataTable() };

        public string SeverityText
        {
            get
            {
                switch (Severity)
                {
                    case Severity.Ok: return "OK";
                    case Severity.Info: return "Info";
                    case Severity.Warning: return "Warning";
                    case Severity.Problem: return "Problem";
                    default: return "Skipped";
                }
            }
        }

        public string Emoji
        {
            get
            {
                switch (Severity)
                {
                    case Severity.Ok: return "✅";
                    case Severity.Info: return "ℹ️";
                    case Severity.Warning: return "⚠️";
                    case Severity.Problem: return "❌";
                    default: return "⏭️";
                }
            }
        }
    }

    public interface ICheck
    {
        string Name { get; }
        CheckResult Run(CheckContext ctx);
    }

    internal static class CheckText
    {
        public static string Window(CheckContext ctx)
        {
            if (ctx.LookbackHours % 24 == 0 && ctx.LookbackHours >= 48) return "the last " + (ctx.LookbackHours / 24) + " days";
            return "the last " + ctx.LookbackHours + " hours";
        }

        public static string Plural(int n, string one, string many = null) => n + " " + (n == 1 ? one : (many ?? one + "s"));
    }
}
