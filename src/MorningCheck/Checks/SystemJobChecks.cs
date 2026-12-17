using System;
using System.Data;
using System.Linq;
using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Query;
using ViralVelocity.XrmTools.Shared;

namespace ViralVelocity.MorningCheck.Checks
{
    internal static class SystemJobs
    {
        public static readonly ColumnSet Columns = new ColumnSet("name", "operationtype", "statuscode", "message", "friendlymessage",
            "regardingobjectid", "createdon", "startedon", "completedon", "errorcode", "retrycount");

        public static DataTable ToTable(CheckContext ctx, System.Collections.Generic.IEnumerable<Entity> rows)
        {
            var t = UiKit.NewTable("Job", "Type", "Status", "Regarding", "Created", "Completed", "Retries", "Message", "_url");
            foreach (var r in rows)
            {
                var msg = r.GetAttributeValue<string>("friendlymessage");
                if (string.IsNullOrWhiteSpace(msg)) msg = r.GetAttributeValue<string>("message");
                var regarding = r.GetAttributeValue<EntityReference>("regardingobjectid");
                t.Rows.Add(r.GetAttributeValue<string>("name"), Dv.Formatted(r, "operationtype"), Dv.Formatted(r, "statuscode"),
                    regarding == null ? "" : (regarding.Name ?? regarding.LogicalName),
                    UiKit.Local(r.GetAttributeValue<DateTime?>("createdon")),
                    UiKit.Local(r.GetAttributeValue<DateTime?>("completedon")),
                    r.GetAttributeValue<int?>("retrycount"),
                    UiKit.FirstLine(msg, 400),
                    ctx.Org?.RecordUrl("asyncoperation", r.Id));
            }
            return t;
        }

        public static string Top(DataTable t, string column, int take = 3) =>
            string.Join(", ", t.Rows.Cast<DataRow>().GroupBy(x => Convert.ToString(x[column]))
                .OrderByDescending(g => g.Count()).Take(take).Select(g => g.Key + " (" + g.Count() + ")"));
    }

    public sealed class FailedSystemJobsCheck : ICheck
    {
        public string Name => "Failed system jobs";

        public CheckResult Run(CheckContext ctx)
        {
            var q = new QueryExpression("asyncoperation") { ColumnSet = SystemJobs.Columns };
            q.Criteria.AddCondition("statuscode", ConditionOperator.Equal, 31); // Failed
            q.Criteria.AddCondition("modifiedon", ConditionOperator.GreaterEqual, ctx.SinceUtc);
            q.AddOrder("modifiedon", OrderType.Descending);
            var rows = Dv.RetrieveAll(ctx.Service, q, 5000, ctx.Worker, "Reading failed system jobs");
            var t = SystemJobs.ToTable(ctx, rows);

            return new CheckResult
            {
                Name = Name,
                Count = rows.Count,
                Severity = rows.Count == 0 ? Severity.Ok : Severity.Problem,
                Summary = rows.Count == 0 ? "No system jobs failed." : CheckText.Plural(rows.Count, "failed job") + ". Most: " + SystemJobs.Top(t, "Job") + ".",
                Advice = "Covers classic workflows, async plug-ins, bulk deletes and imports. Double-click to open the job.",
                Details = t
            };
        }
    }

    public sealed class RetryingSystemJobsCheck : ICheck
    {
        public string Name => "System jobs waiting to retry after errors";

        public CheckResult Run(CheckContext ctx)
        {
            var q = new QueryExpression("asyncoperation") { ColumnSet = SystemJobs.Columns };
            q.Criteria.AddCondition("statecode", ConditionOperator.Equal, 1);   // Suspended
            q.Criteria.AddCondition("statuscode", ConditionOperator.Equal, 10); // Waiting
            q.Criteria.AddCondition("errorcode", ConditionOperator.NotNull);
            q.AddOrder("modifiedon", OrderType.Descending);
            var rows = Dv.RetrieveAll(ctx.Service, q, 5000, ctx.Worker, "Reading waiting system jobs");
            var t = SystemJobs.ToTable(ctx, rows);

            return new CheckResult
            {
                Name = Name,
                Count = rows.Count,
                Severity = rows.Count == 0 ? Severity.Ok : Severity.Warning,
                Summary = rows.Count == 0 ? "No jobs are stuck retrying." : CheckText.Plural(rows.Count, "job") + " waiting after an error (current state). Most: " + SystemJobs.Top(t, "Job") + ".",
                Advice = "These will keep retrying and then fail. Fix the cause, then resume or cancel them.",
                Details = t
            };
        }
    }

    public sealed class QueueBacklogCheck : ICheck
    {
        public string Name => "System job queue backlog";

        public CheckResult Run(CheckContext ctx)
        {
            var q = new QueryExpression("asyncoperation") { ColumnSet = SystemJobs.Columns };
            q.Criteria.AddCondition("statecode", ConditionOperator.Equal, 0); // Ready, not yet picked up
            q.Criteria.AddCondition("createdon", ConditionOperator.LessEqual, DateTime.UtcNow.AddHours(-1));
            q.AddOrder("createdon", OrderType.Ascending);
            var rows = Dv.RetrieveAll(ctx.Service, q, 5000, ctx.Worker, "Reading queued system jobs");
            var t = SystemJobs.ToTable(ctx, rows);

            var severity = rows.Count == 0 ? Severity.Ok : rows.Count >= 50 ? Severity.Warning : Severity.Info;
            return new CheckResult
            {
                Name = Name,
                Count = rows.Count,
                Severity = severity,
                Summary = rows.Count == 0 ? "Nothing has been queued for more than an hour." : CheckText.Plural(rows.Count, "job") + " queued for over an hour. Most: " + SystemJobs.Top(t, "Type") + ".",
                Advice = "A growing queue slows async plug-ins and workflows. Look for one job type flooding it.",
                Details = t
            };
        }
    }
}
