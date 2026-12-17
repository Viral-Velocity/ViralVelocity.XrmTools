using System;
using System.Data;
using System.Linq;
using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Query;
using ViralVelocity.XrmTools.Shared;

namespace ViralVelocity.MorningCheck.Checks
{
    /// <summary>Plug-in exceptions recorded in the plug-in trace log.</summary>
    public sealed class PluginExceptionsCheck : ICheck
    {
        public string Name => "Plug-in exceptions";

        public CheckResult Run(CheckContext ctx)
        {
            if (ctx.Org != null && ctx.Org.PluginTraceLogSetting == 0)
                return CheckResult.Skipped(Name, "The plug-in trace log is off. Set it to Exception (Settings > Administration > System settings > Customization) to use this check.");

            var q = new QueryExpression("plugintracelog")
            {
                ColumnSet = new ColumnSet("typename", "messagename", "primaryentity", "createdon", "exceptiondetails", "depth", "performanceexecutionduration", "correlationid")
            };
            q.Criteria.AddCondition("exceptiondetails", ConditionOperator.NotNull);
            q.Criteria.AddCondition("createdon", ConditionOperator.GreaterEqual, ctx.SinceUtc);
            q.AddOrder("createdon", OrderType.Descending);
            var rows = Dv.RetrieveAll(ctx.Service, q, 5000, ctx.Worker, "Reading plug-in trace logs");

            var t = UiKit.NewTable("When", "Plug-in", "Message", "Table", "Depth", "Duration (ms)", "Exception", "Correlation id", "_url");
            foreach (var r in rows)
            {
                t.Rows.Add(UiKit.Local(r.GetAttributeValue<DateTime?>("createdon")),
                    r.GetAttributeValue<string>("typename"),
                    r.GetAttributeValue<string>("messagename"),
                    r.GetAttributeValue<string>("primaryentity"),
                    r.GetAttributeValue<int?>("depth"),
                    r.GetAttributeValue<int?>("performanceexecutionduration"),
                    UiKit.FirstLine(r.GetAttributeValue<string>("exceptiondetails"), 400),
                    r.GetAttributeValue<Guid?>("correlationid"),
                    ctx.Org?.RecordUrl("plugintracelog", r.Id));
            }

            var groups = t.Rows.Cast<DataRow>()
                .GroupBy(x => ShortType(Convert.ToString(x["Plug-in"])) + " on " + x["Message"] + " " + x["Table"])
                .OrderByDescending(g => g.Count()).ToList();

            var note = ctx.LookbackHours > 24 ? " Trace logs are normally deleted after 24 hours, so older errors may be missing." : "";
            return new CheckResult
            {
                Name = Name,
                Count = rows.Count,
                Severity = rows.Count == 0 ? Severity.Ok : Severity.Problem,
                Summary = rows.Count == 0
                    ? "No plug-in exceptions logged." + note
                    : CheckText.Plural(rows.Count, "exception") + " from " + CheckText.Plural(groups.Count, "plug-in step") + ". Most: " +
                      string.Join(", ", groups.Take(2).Select(g => g.Key.Trim() + " (" + g.Count() + ")")) + "." + note,
                Advice = "Open a row for the full trace. Repeated errors from one step usually point to bad data or a missing permission.",
                Details = t
            };
        }

        private static string ShortType(string typeName)
        {
            if (string.IsNullOrEmpty(typeName)) return "";
            var comma = typeName.IndexOf(',');
            var name = comma > 0 ? typeName.Substring(0, comma) : typeName;
            var dot = name.LastIndexOf('.');
            return dot >= 0 ? name.Substring(dot + 1) : name;
        }
    }

    /// <summary>Custom plug-in steps disabled inside the window.</summary>
    public sealed class DisabledPluginStepsCheck : ICheck
    {
        public string Name => "Plug-in steps disabled";

        public CheckResult Run(CheckContext ctx)
        {
            var q = new QueryExpression("sdkmessageprocessingstep")
            {
                ColumnSet = new ColumnSet("name", "modifiedon", "modifiedby", "sdkmessageid", "stage", "mode")
            };
            q.Criteria.AddCondition("statecode", ConditionOperator.Equal, 1);          // Disabled
            q.Criteria.AddCondition("customizationlevel", ConditionOperator.Equal, 1); // Custom steps only
            q.Criteria.AddCondition("modifiedon", ConditionOperator.GreaterEqual, ctx.SinceUtc);
            q.AddOrder("modifiedon", OrderType.Descending);
            var rows = Dv.RetrieveAll(ctx.Service, q, 2000, ctx.Worker, "Reading plug-in steps");

            var t = UiKit.NewTable("Step", "Message", "Stage", "Mode", "Disabled", "By", "_url");
            foreach (var r in rows)
                t.Rows.Add(r.GetAttributeValue<string>("name"),
                    r.GetAttributeValue<EntityReference>("sdkmessageid")?.Name,
                    Dv.Formatted(r, "stage"), Dv.Formatted(r, "mode"),
                    UiKit.Local(r.GetAttributeValue<DateTime?>("modifiedon")),
                    r.GetAttributeValue<EntityReference>("modifiedby")?.Name,
                    ctx.Org?.RecordUrl("sdkmessageprocessingstep", r.Id));

            return new CheckResult
            {
                Name = Name,
                Count = rows.Count,
                Severity = rows.Count == 0 ? Severity.Ok : Severity.Warning,
                Summary = rows.Count == 0 ? "No custom plug-in steps were disabled." : CheckText.Plural(rows.Count, "custom step") + " disabled in " + CheckText.Window(ctx) + ".",
                Advice = "Disabled steps silently stop business logic. Confirm each one was intentional.",
                Details = t
            };
        }
    }
}
