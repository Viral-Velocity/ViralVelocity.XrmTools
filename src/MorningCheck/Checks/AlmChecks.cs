using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Query;
using ViralVelocity.XrmTools.Shared;

namespace ViralVelocity.MorningCheck.Checks
{
    /// <summary>Solution imports and uninstalls in the window, from Solution History.</summary>
    public sealed class SolutionDeploymentsCheck : ICheck
    {
        public string Name => "Solution deployments";

        private static readonly ColumnSet Columns = new ColumnSet("msdyn_name", "msdyn_solutionversion", "msdyn_operation", "msdyn_suboperation",
            "msdyn_status", "msdyn_result", "msdyn_starttime", "msdyn_endtime", "msdyn_exceptionmessage", "msdyn_ismanaged", "msdyn_publishername");

        public CheckResult Run(CheckContext ctx)
        {
            List<Entity> rows;
            try
            {
                var q = new QueryExpression("msdyn_solutionhistory") { ColumnSet = Columns };
                q.Criteria.AddCondition("msdyn_starttime", ConditionOperator.GreaterEqual, ctx.SinceUtc);
                q.AddOrder("msdyn_starttime", OrderType.Descending);
                rows = Dv.RetrieveAll(ctx.Service, q, 1000, ctx.Worker, "Reading solution history");
            }
            catch (Exception ex) when (!Dv.IsMissingTable(ex))
            {
                // Solution History is a virtual table; fall back to the latest rows and filter here.
                var q = new QueryExpression("msdyn_solutionhistory") { ColumnSet = Columns, TopCount = 250 };
                q.AddOrder("msdyn_starttime", OrderType.Descending);
                rows = ctx.Service.RetrieveMultiple(q).Entities
                    .Where(r => (r.GetAttributeValue<DateTime?>("msdyn_starttime") ?? DateTime.MinValue) >= ctx.SinceUtc).ToList();
            }

            // Keep imports, uninstalls and translation imports; exports and publishes are noise here.
            var relevant = rows.Where(r =>
            {
                var op = r.GetAttributeValue<OptionSetValue>("msdyn_operation")?.Value ?? -1;
                return op == 0 || op == 1 || op == 6;
            }).ToList();

            var t = UiKit.NewTable("Solution", "Version", "Operation", "Type", "Status", "Result", "Started", "Finished", "Managed", "Publisher", "Error");
            var failed = 0;
            foreach (var r in relevant)
            {
                var completed = (r.GetAttributeValue<OptionSetValue>("msdyn_status")?.Value ?? -1) == 1;
                var success = r.GetAttributeValue<bool>("msdyn_result");
                if (completed && !success) failed++;
                t.Rows.Add(r.GetAttributeValue<string>("msdyn_name"), r.GetAttributeValue<string>("msdyn_solutionversion"),
                    Dv.Formatted(r, "msdyn_operation"), Dv.Formatted(r, "msdyn_suboperation"), Dv.Formatted(r, "msdyn_status"),
                    completed ? (success ? "Success" : "Failure") : "",
                    UiKit.Local(r.GetAttributeValue<DateTime?>("msdyn_starttime")), UiKit.Local(r.GetAttributeValue<DateTime?>("msdyn_endtime")),
                    r.GetAttributeValue<bool>("msdyn_ismanaged") ? "Yes" : "No", r.GetAttributeValue<string>("msdyn_publishername"),
                    UiKit.FirstLine(r.GetAttributeValue<string>("msdyn_exceptionmessage"), 400));
            }

            Severity sev = failed > 0 ? Severity.Problem : relevant.Count > 0 ? Severity.Info : Severity.Ok;
            return new CheckResult
            {
                Name = Name,
                Count = relevant.Count,
                Severity = sev,
                Summary = relevant.Count == 0
                    ? "No solutions were imported or removed."
                    : CheckText.Plural(relevant.Count, "deployment") + (failed > 0 ? ", " + failed + " failed" : ", all succeeded") + ". Latest: " +
                      t.Rows[0]["Solution"] + " " + t.Rows[0]["Version"] + ".",
                Advice = "Useful context for anything else that changed overnight.",
                Details = t
            };
        }
    }

    /// <summary>Environment variables with neither a default nor a current value.</summary>
    public sealed class EnvironmentVariablesCheck : ICheck
    {
        public string Name => "Environment variables without a value";

        public CheckResult Run(CheckContext ctx)
        {
            const string fetch = @"<fetch>
  <entity name='environmentvariabledefinition'>
    <attribute name='schemaname' />
    <attribute name='displayname' />
    <attribute name='type' />
    <filter>
      <condition attribute='statecode' operator='eq' value='0' />
      <condition attribute='defaultvalue' operator='null' />
      <condition entityname='v' attribute='environmentvariablevalueid' operator='null' />
    </filter>
    <link-entity name='environmentvariablevalue' from='environmentvariabledefinitionid' to='environmentvariabledefinitionid' link-type='outer' alias='v' />
  </entity>
</fetch>";
            var rows = Dv.RetrieveAllFetch(ctx.Service, fetch, 2000, ctx.Worker);
            var t = UiKit.NewTable("Variable", "Schema name", "Type", "_url");
            foreach (var r in rows)
                t.Rows.Add(r.GetAttributeValue<string>("displayname"), r.GetAttributeValue<string>("schemaname"), Dv.Formatted(r, "type"),
                    ctx.Org?.RecordUrl("environmentvariabledefinition", r.Id));

            return new CheckResult
            {
                Name = Name,
                Count = rows.Count,
                Severity = rows.Count == 0 ? Severity.Ok : Severity.Warning,
                Summary = rows.Count == 0 ? "Every environment variable has a value." : CheckText.Plural(rows.Count, "variable") + " with no default and no current value (current state).",
                Advice = "Flows and apps that read these get an empty value. Set a current value in this environment.",
                Details = t
            };
        }
    }
}
