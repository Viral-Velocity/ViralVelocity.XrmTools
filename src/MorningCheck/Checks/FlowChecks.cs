using System;
using System.Linq;
using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Query;
using ViralVelocity.XrmTools.Shared;

namespace ViralVelocity.MorningCheck.Checks
{
    /// <summary>Failed runs of solution-aware cloud flows, from the Dataverse flowrun table.</summary>
    public sealed class FailedFlowRunsCheck : ICheck
    {
        public string Name => "Failed cloud flow runs";

        public CheckResult Run(CheckContext ctx)
        {
            var q = new QueryExpression("flowrun")
            {
                ColumnSet = new ColumnSet("name", "starttime", "status", "errorcode", "errormessage", "workflow", "workflowid", "triggertype")
            };
            q.Criteria.AddCondition("status", ConditionOperator.Equal, "Failed");
            q.Criteria.AddCondition("starttime", ConditionOperator.GreaterEqual, ctx.SinceUtc);

            var rows = Dv.RetrieveAll(ctx.Service, q, 5000, ctx.Worker, "Reading failed flow runs")
                .OrderByDescending(r => r.GetAttributeValue<DateTime?>("starttime")).ToList();

            var t = UiKit.NewTable("Flow", "Started", "Error code", "Error message", "Trigger", "Run id", "_url");
            foreach (var r in rows)
            {
                var flow = r.GetAttributeValue<EntityReference>("workflow");
                var flowId = flow?.Id ?? ParseGuid(r.GetAttributeValue<string>("workflowid"));
                var runName = r.GetAttributeValue<string>("name");
                t.Rows.Add(flow?.Name ?? r.GetAttributeValue<string>("workflowid"),
                    UiKit.Local(r.GetAttributeValue<DateTime?>("starttime")),
                    r.GetAttributeValue<string>("errorcode"),
                    UiKit.FirstLine(r.GetAttributeValue<string>("errormessage"), 400),
                    r.GetAttributeValue<string>("triggertype"),
                    runName,
                    ctx.Org?.FlowRunUrl(flowId, runName));
            }

            var byFlow = t.Rows.Cast<System.Data.DataRow>().GroupBy(x => Convert.ToString(x["Flow"]))
                .OrderByDescending(g => g.Count()).ToList();
            var top = string.Join(", ", byFlow.Take(3).Select(g => g.Key + " (" + g.Count() + ")"));

            return new CheckResult
            {
                Name = Name,
                Count = rows.Count,
                Severity = rows.Count == 0 ? Severity.Ok : Severity.Problem,
                Summary = rows.Count == 0
                    ? "No failed runs in " + CheckText.Window(ctx) + "."
                    : CheckText.Plural(rows.Count, "failed run") + " across " + CheckText.Plural(byFlow.Count, "flow") + ". Most: " + top + ".",
                Advice = "Only solution-aware flows record runs in Dataverse. In the tool, double-click a run to open it in Power Automate.",
                Details = t
            };
        }

        private static Guid ParseGuid(string s) => Guid.TryParse(s, out var g) ? g : Guid.Empty;
    }

    /// <summary>Cloud flows that were switched off (or saved as draft) inside the window.</summary>
    public sealed class FlowsTurnedOffCheck : ICheck
    {
        public string Name => "Cloud flows turned off";

        public CheckResult Run(CheckContext ctx)
        {
            var q = new QueryExpression("workflow") { ColumnSet = new ColumnSet("name", "modifiedon", "modifiedby", "workflowid") };
            q.Criteria.AddCondition("category", ConditionOperator.Equal, 5);   // Modern (cloud) flow
            q.Criteria.AddCondition("statecode", ConditionOperator.Equal, 0);  // Draft = off
            q.Criteria.AddCondition("type", ConditionOperator.Equal, 1);       // Definition, not activation copies
            q.Criteria.AddCondition("modifiedon", ConditionOperator.GreaterEqual, ctx.SinceUtc);
            q.AddOrder("modifiedon", OrderType.Descending);
            var rows = Dv.RetrieveAll(ctx.Service, q, 2000, ctx.Worker, "Reading flows");

            var t = UiKit.NewTable("Flow", "Changed", "Changed by", "_url");
            foreach (var r in rows)
                t.Rows.Add(r.GetAttributeValue<string>("name"), UiKit.Local(r.GetAttributeValue<DateTime?>("modifiedon")),
                    r.GetAttributeValue<EntityReference>("modifiedby")?.Name, ctx.Org?.FlowUrl(r.Id));

            return new CheckResult
            {
                Name = Name,
                Count = rows.Count,
                Severity = rows.Count == 0 ? Severity.Ok : Severity.Warning,
                Summary = rows.Count == 0 ? "No flows were turned off." : CheckText.Plural(rows.Count, "flow") + " turned off or saved as draft in " + CheckText.Window(ctx) + ".",
                Advice = "A flow can switch off after a solution import or when its connection breaks. Check it was intentional.",
                Details = t
            };
        }
    }

    /// <summary>Connection references with no connection: flows that use them can't run.</summary>
    public sealed class UnboundConnectionReferencesCheck : ICheck
    {
        public string Name => "Connection references without a connection";

        public CheckResult Run(CheckContext ctx)
        {
            var q = new QueryExpression("connectionreference")
            {
                ColumnSet = new ColumnSet("connectionreferencedisplayname", "connectionreferencelogicalname", "connectorid", "modifiedon")
            };
            q.Criteria.AddCondition("statecode", ConditionOperator.Equal, 0);
            q.Criteria.AddCondition("connectionid", ConditionOperator.Null);
            var rows = Dv.RetrieveAll(ctx.Service, q, 2000, ctx.Worker, "Reading connection references");

            var t = UiKit.NewTable("Connection reference", "Logical name", "Connector", "Last changed", "_url");
            foreach (var r in rows)
            {
                var connector = r.GetAttributeValue<string>("connectorid") ?? "";
                t.Rows.Add(r.GetAttributeValue<string>("connectionreferencedisplayname"),
                    r.GetAttributeValue<string>("connectionreferencelogicalname"),
                    connector.Split('/').LastOrDefault(),
                    UiKit.Local(r.GetAttributeValue<DateTime?>("modifiedon")),
                    ctx.Org?.RecordUrl("connectionreference", r.Id));
            }

            return new CheckResult
            {
                Name = Name,
                Count = rows.Count,
                Severity = rows.Count == 0 ? Severity.Ok : Severity.Warning,
                Summary = rows.Count == 0 ? "Every active connection reference has a connection." : CheckText.Plural(rows.Count, "connection reference") + " with no connection set (current state).",
                Advice = "Set a connection on each one, ideally a service account, so the flows that use them can run.",
                Details = t
            };
        }
    }
}
