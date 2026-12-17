using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Linq;
using Microsoft.Crm.Sdk.Messages;
using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Metadata;
using Microsoft.Xrm.Sdk.Query;
using ViralVelocity.XrmTools.Shared;

namespace ViralVelocity.RecordXray
{
    public sealed class XrayResult
    {
        public string Table { get; set; }
        public string TableDisplayName { get; set; }
        public Guid Id { get; set; }
        public string Title { get; set; }
        public string Subtitle { get; set; }
        public string Url { get; set; }
        public DataTable Timeline { get; set; }
        public DataTable Fields { get; set; }
        public DataTable Access { get; set; }
        public List<string> Notes { get; } = new List<string>();
    }

    /// <summary>Collects everything about one record. Runs on a background thread.</summary>
    public sealed class XrayEngine
    {
        private readonly IOrganizationService svc;
        private readonly OrgInfo org;
        private readonly BackgroundWorker worker;
        private EntityMetadata meta;
        private Dictionary<string, AttributeMetadata> attrs;

        // Moments when the record changed: used to link plug-in traces and flow runs to it.
        private readonly List<DateTime> changeTimes = new List<DateTime>();

        public XrayEngine(IOrganizationService svc, OrgInfo org, BackgroundWorker worker)
        {
            this.svc = svc;
            this.org = org;
            this.worker = worker;
        }

        public XrayResult Run(RecordTarget target)
        {
            Progress("Reading table definition");
            meta = Dv.Table(svc, target.Table, EntityFilters.Attributes);
            attrs = meta.Attributes.Where(a => !string.IsNullOrEmpty(a.LogicalName))
                .GroupBy(a => a.LogicalName).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

            Progress("Reading the record");
            var record = svc.Retrieve(target.Table, target.Id, new ColumnSet(true));

            var result = new XrayResult
            {
                Table = target.Table,
                TableDisplayName = Dv.Label(meta.DisplayName),
                Id = target.Id,
                Url = org?.RecordUrl(target.Table, target.Id)
            };
            var name = !string.IsNullOrEmpty(meta.PrimaryNameAttribute) ? record.GetAttributeValue<object>(meta.PrimaryNameAttribute) : null;
            result.Title = (string.IsNullOrEmpty(result.TableDisplayName) ? target.Table : result.TableDisplayName) + ": " +
                           (name == null ? target.Id.ToString() : Dv.Display(name));
            result.Subtitle = BuildSubtitle(record);
            result.Fields = BuildFields(record);

            var timeline = UiKit.NewTable("When", "Source", "What", "Who", "Details", "_url");
            timeline.Columns.Add("_sort", typeof(DateTime));

            var created = record.GetAttributeValue<DateTime?>("createdon");
            var modified = record.GetAttributeValue<DateTime?>("modifiedon");
            if (created.HasValue) changeTimes.Add(created.Value);
            if (modified.HasValue) changeTimes.Add(modified.Value);

            AddAudit(target, timeline, result, created);
            AddSystemJobs(target, timeline, result);
            AddPluginTraces(target, timeline, result);
            AddFlowRuns(target, timeline, result, created);

            var sorted = timeline.Clone();
            foreach (var row in timeline.Rows.Cast<DataRow>().OrderByDescending(r => (DateTime)r["_sort"])) sorted.ImportRow(row);
            result.Timeline = sorted;

            Progress("Reading sharing");
            result.Access = BuildAccess(target, record, result);
            return result;
        }

        private void Progress(string text) => worker?.ReportProgress(0, text);

        // ---- header ------------------------------------------------------------------------

        private string BuildSubtitle(Entity record)
        {
            var parts = new List<string>();
            var owner = record.GetAttributeValue<EntityReference>("ownerid");
            if (owner != null) parts.Add("Owner: " + owner.Name);
            if (record.Contains("statecode")) parts.Add("Status: " + Dv.Formatted(record, "statecode") +
                                                        (record.Contains("statuscode") ? " (" + Dv.Formatted(record, "statuscode") + ")" : ""));
            var created = record.GetAttributeValue<DateTime?>("createdon");
            if (created.HasValue) parts.Add("Created " + UiKit.Local(created) + " by " + record.GetAttributeValue<EntityReference>("createdby")?.Name);
            var modified = record.GetAttributeValue<DateTime?>("modifiedon");
            if (modified.HasValue) parts.Add("Modified " + UiKit.Local(modified) + " by " + record.GetAttributeValue<EntityReference>("modifiedby")?.Name);
            return string.Join("  ·  ", parts);
        }

        private DataTable BuildFields(Entity record)
        {
            var t = UiKit.NewTable("Column", "Logical name", "Type", "Value", "Raw value", "Custom");
            t.Columns.Add("_empty", typeof(bool));
            foreach (var a in attrs.Values
                         .Where(a => a.IsValidForRead != false && a.AttributeOf == null)
                         .OrderBy(a => Dv.Label(a.DisplayName) == "" ? a.LogicalName : Dv.Label(a.DisplayName)))
            {
                var has = record.Contains(a.LogicalName) && record[a.LogicalName] != null;
                var raw = has ? RawText(record[a.LogicalName]) : "";
                t.Rows.Add(Dv.Label(a.DisplayName), a.LogicalName, a.AttributeType?.ToString() ?? "",
                    has ? Dv.Formatted(record, a.LogicalName) : "", raw, a.IsCustomAttribute == true ? "Yes" : "", !has);
            }
            return t;
        }

        private static string RawText(object v)
        {
            switch (v)
            {
                case EntityReference r: return r.LogicalName + " " + r.Id;
                case OptionSetValue o: return o.Value.ToString();
                case Money m: return m.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
                case DateTime d: return d.ToString("o");
                default: return Convert.ToString(v);
            }
        }

        // ---- audit -----------------------------------------------------------------------------

        private void AddAudit(RecordTarget target, DataTable timeline, XrayResult result, DateTime? created)
        {
            var tableAudited = meta.IsAuditEnabled?.Value == true;
            if (org != null && !org.IsAuditEnabled)
                result.Notes.Add("Auditing is off for this environment, so field-by-field history isn't available.");
            else if (!tableAudited)
                result.Notes.Add("Auditing is off for the " + target.Table + " table, so field-by-field history isn't available.");

            var gotCreate = false;
            if (tableAudited && (org == null || org.IsAuditEnabled))
            {
                Progress("Reading audit history");
                try
                {
                    var page = 1;
                    string cookie = null;
                    var total = 0;
                    while (page <= 4)
                    {
                        var resp = (RetrieveRecordChangeHistoryResponse)svc.Execute(new RetrieveRecordChangeHistoryRequest
                        {
                            Target = new EntityReference(target.Table, target.Id),
                            PagingInfo = new PagingInfo { Count = 500, PageNumber = page, PagingCookie = cookie }
                        });
                        var details = resp.AuditDetailCollection;
                        foreach (var d in details.AuditDetails)
                        {
                            AddAuditRow(d, timeline, ref gotCreate);
                            total++;
                        }
                        if (!details.MoreRecords) break;
                        cookie = details.PagingCookie;
                        page++;
                    }
                    if (total >= 2000) result.Notes.Add("Showing the latest 2,000 audit entries.");
                }
                catch (Exception ex)
                {
                    result.Notes.Add("Couldn't read audit history: " + UiKit.FirstLine(Dv.Message(ex), 200));
                }
            }

            if (!gotCreate && created.HasValue)
                AddRow(timeline, created.Value, "Record", "Created", null, "From the record's Created On value.", null);
        }

        private void AddAuditRow(AuditDetail d, DataTable timeline, ref bool gotCreate)
        {
            var a = d.AuditRecord;
            if (a == null) return;
            var when = a.GetAttributeValue<DateTime?>("createdon") ?? DateTime.MinValue;
            var who = a.GetAttributeValue<EntityReference>("userid")?.Name;
            var callingUser = a.GetAttributeValue<EntityReference>("callinguserid")?.Name;
            if (!string.IsNullOrEmpty(callingUser) && callingUser != who) who += " (via " + callingUser + ")";
            var action = Dv.Formatted(a, "action");
            var operation = a.GetAttributeValue<OptionSetValue>("operation")?.Value ?? 0;
            if (operation == 1) gotCreate = true;
            if (operation == 1 || operation == 2 || operation == 5) changeTimes.Add(when);

            string what = action, details = "";
            switch (d)
            {
                case AttributeAuditDetail ad:
                    var changes = DescribeChanges(ad.OldValue, ad.NewValue);
                    what = action + (changes.Count > 0 ? ": " + string.Join("; ", changes.Take(4).Select(c => c.Short)) + (changes.Count > 4 ? "; +" + (changes.Count - 4) + " more" : "") : "");
                    details = string.Join("\r\n", changes.Select(c => c.Long));
                    break;
                case ShareAuditDetail sd:
                    what = action + ": " + (sd.Principal?.Name ?? sd.Principal?.LogicalName);
                    details = "Before: " + sd.OldPrivileges + " · After: " + sd.NewPrivileges;
                    break;
                case RelationshipAuditDetail rd:
                    var count = rd.TargetRecords?.Count ?? 0;
                    what = action + ": " + rd.RelationshipName + " (" + count + " record" + (count == 1 ? "" : "s") + ")";
                    details = rd.TargetRecords == null ? "" : string.Join("; ", rd.TargetRecords.Take(20).Select(r => r.Name ?? (r.LogicalName + " " + r.Id)));
                    break;
            }
            AddRow(timeline, when, "Audit", what, who, details, null);
        }

        private sealed class Change { public string Short; public string Long; }

        private List<Change> DescribeChanges(Entity oldValue, Entity newValue)
        {
            var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (oldValue != null) foreach (var k in oldValue.Attributes.Keys) keys.Add(k);
            if (newValue != null) foreach (var k in newValue.Attributes.Keys) keys.Add(k);
            var list = new List<Change>();
            foreach (var k in keys.Where(k => !k.EndsWith("_base") && k != "modifiedon" && k != "modifiedby" && k != "versionnumber"))
            {
                attrs.TryGetValue(k, out var am);
                var label = am != null && Dv.Label(am.DisplayName) != "" ? Dv.Label(am.DisplayName) : k;
                var before = FormatValue(am, oldValue != null && oldValue.Contains(k) ? oldValue[k] : null, oldValue, k);
                var after = FormatValue(am, newValue != null && newValue.Contains(k) ? newValue[k] : null, newValue, k);
                if (before == after) continue;
                list.Add(new Change
                {
                    Short = label + " → " + Trim(after, 40),
                    Long = label + ": " + (before == "" ? "(empty)" : before) + " → " + (after == "" ? "(empty)" : after)
                });
            }
            return list;
        }

        private static string Trim(string s, int max) => string.IsNullOrEmpty(s) ? "(empty)" : s.Length > max ? s.Substring(0, max) + "…" : s;

        /// <summary>Turns an audit value into readable text using the column's metadata (choice labels etc.).</summary>
        private static string FormatValue(AttributeMetadata am, object value, Entity holder, string key)
        {
            if (value == null) return "";
            if (holder != null && holder.FormattedValues.ContainsKey(key)) return holder.FormattedValues[key];
            switch (value)
            {
                case OptionSetValue o:
                    var options = (am as EnumAttributeMetadata)?.OptionSet?.Options;
                    var match = options?.FirstOrDefault(x => x.Value == o.Value);
                    return match != null ? Dv.Label(match.Label) : o.Value.ToString();
                case bool b when am is BooleanAttributeMetadata bm:
                    var opt = b ? bm.OptionSet?.TrueOption : bm.OptionSet?.FalseOption;
                    return opt != null ? Dv.Label(opt.Label) : (b ? "Yes" : "No");
                case IEnumerable<OptionSetValue> many:
                    // Multi-select choice; works on every SDK version without naming the newer collection type.
                    var all = (am as EnumAttributeMetadata)?.OptionSet?.Options;
                    return string.Join(", ", many.Select(v =>
                    {
                        var hit = all?.FirstOrDefault(x => x.Value == v.Value);
                        return hit != null ? Dv.Label(hit.Label) : v.Value.ToString();
                    }));
                default:
                    return Dv.Display(value);
            }
        }

        // ---- system jobs ---------------------------------------------------------------------

        private void AddSystemJobs(RecordTarget target, DataTable timeline, XrayResult result)
        {
            Progress("Reading system jobs");
            try
            {
                var q = new QueryExpression("asyncoperation")
                {
                    ColumnSet = new ColumnSet("name", "operationtype", "statuscode", "createdon", "completedon", "message", "friendlymessage", "owningextensionid"),
                    TopCount = 500
                };
                q.Criteria.AddCondition("regardingobjectid", ConditionOperator.Equal, target.Id);
                q.AddOrder("createdon", OrderType.Descending);
                var jobs = svc.RetrieveMultiple(q).Entities;
                foreach (var j in jobs)
                {
                    var status = Dv.Formatted(j, "statuscode");
                    var msg = j.GetAttributeValue<string>("friendlymessage");
                    if (string.IsNullOrWhiteSpace(msg)) msg = j.GetAttributeValue<string>("message");
                    AddRow(timeline, j.GetAttributeValue<DateTime?>("createdon") ?? DateTime.MinValue, "System job",
                        Dv.Formatted(j, "operationtype") + ": " + j.GetAttributeValue<string>("name") + " (" + status + ")",
                        null, UiKit.FirstLine(msg, 500), org?.RecordUrl("asyncoperation", j.Id));
                }
                if (jobs.Count >= 500) result.Notes.Add("Showing the latest 500 system jobs for this record.");
            }
            catch (Exception ex)
            {
                result.Notes.Add("Couldn't read system jobs: " + UiKit.FirstLine(Dv.Message(ex), 200));
            }
        }

        // ---- plug-in traces --------------------------------------------------------------------

        private void AddPluginTraces(RecordTarget target, DataTable timeline, XrayResult result)
        {
            if (org != null && org.PluginTraceLogSetting == 0)
            {
                result.Notes.Add("The plug-in trace log is off, so plug-in activity can't be shown.");
                return;
            }
            Progress("Reading plug-in trace logs");
            try
            {
                var q = new QueryExpression("plugintracelog")
                {
                    ColumnSet = new ColumnSet("typename", "messagename", "createdon", "exceptiondetails", "messageblock", "depth", "performanceexecutionduration", "mode"),
                };
                q.Criteria.AddCondition("primaryentity", ConditionOperator.Equal, target.Table);
                q.Criteria.AddCondition("createdon", ConditionOperator.GreaterEqual, DateTime.UtcNow.AddDays(-7));
                q.AddOrder("createdon", OrderType.Descending);
                var logs = Dv.RetrieveAll(svc, q, 3000, worker, "Reading plug-in trace logs");

                var idText = target.Id.ToString("D");
                var shown = 0;
                foreach (var l in logs)
                {
                    var when = l.GetAttributeValue<DateTime?>("createdon") ?? DateTime.MinValue;
                    var text = (l.GetAttributeValue<string>("messageblock") ?? "") + "\n" + (l.GetAttributeValue<string>("exceptiondetails") ?? "");
                    var mentions = text.IndexOf(idText, StringComparison.OrdinalIgnoreCase) >= 0;
                    var near = changeTimes.Any(t => Math.Abs((t - when).TotalSeconds) <= 3);
                    if (!mentions && !near) continue;

                    var failed = !string.IsNullOrWhiteSpace(l.GetAttributeValue<string>("exceptiondetails"));
                    var type = l.GetAttributeValue<string>("typename") ?? "";
                    var comma = type.IndexOf(',');
                    if (comma > 0) type = type.Substring(0, comma);
                    AddRow(timeline, when, failed ? "Plug-in error" : "Plug-in",
                        type + " on " + l.GetAttributeValue<string>("messagename") + " (" + (mentions ? "mentions this record" : "same moment as a change, likely") + ")",
                        null,
                        failed ? UiKit.FirstLine(l.GetAttributeValue<string>("exceptiondetails"), 600) : UiKit.FirstLine(l.GetAttributeValue<string>("messageblock"), 600),
                        org?.RecordUrl("plugintracelog", l.Id));
                    shown++;
                }
                result.Notes.Add("Plug-in trace logs are usually deleted after 24 hours, so only recent plug-in activity appears." +
                                 (shown == 0 ? " None matched this record." : ""));
            }
            catch (Exception ex)
            {
                result.Notes.Add("Couldn't read plug-in trace logs: " + UiKit.FirstLine(Dv.Message(ex), 200));
            }
        }

        // ---- flow runs -----------------------------------------------------------------------------

        private void AddFlowRuns(RecordTarget target, DataTable timeline, XrayResult result, DateTime? created)
        {
            Progress("Finding flows that trigger on " + target.Table);
            try
            {
                // Dataverse-triggered cloud flows store the table in the trigger's subscription request.
                var fq = new QueryExpression("workflow") { ColumnSet = new ColumnSet("name", "workflowid") };
                fq.Criteria.AddCondition("category", ConditionOperator.Equal, 5);
                fq.Criteria.AddCondition("type", ConditionOperator.Equal, 1);
                fq.Criteria.AddCondition("clientdata", ConditionOperator.Like, "%subscriptionRequest/entityname\":\"" + target.Table + "\"%");
                var flows = Dv.RetrieveAll(svc, fq, 500);
                if (flows.Count == 0)
                {
                    result.Notes.Add("No cloud flows trigger on the " + target.Table + " table.");
                    return;
                }

                Progress("Reading runs for " + flows.Count + " flow(s)");
                var since = created.HasValue && created.Value > DateTime.UtcNow.AddDays(-28) ? created.Value.AddMinutes(-1) : DateTime.UtcNow.AddDays(-28);
                var rq = new QueryExpression("flowrun") { ColumnSet = new ColumnSet("name", "starttime", "status", "errormessage", "workflow") };
                rq.Criteria.AddCondition("workflow", ConditionOperator.In, flows.Select(f => (object)f.Id).ToArray());
                rq.Criteria.AddCondition("starttime", ConditionOperator.GreaterEqual, since);
                var runs = Dv.RetrieveAll(svc, rq, 20000, worker, "Reading flow runs");

                // Link each change to at most one run per flow: the first run that started within three minutes after it.
                // On busy tables other records' runs land in the same window, so taking every run would over-match.
                var matched = 0;
                var used = new HashSet<Guid>();
                var byFlow = runs.GroupBy(r => r.GetAttributeValue<EntityReference>("workflow")?.Id ?? Guid.Empty).ToList();
                foreach (var change in changeTimes.Distinct().OrderBy(t => t))
                {
                    foreach (var flowRuns in byFlow)
                    {
                        var hit = flowRuns
                            .Select(r => new { Run = r, Start = r.GetAttributeValue<DateTime?>("starttime") ?? DateTime.MinValue })
                            .Where(x => !used.Contains(x.Run.Id) && (x.Start - change).TotalSeconds >= -5 && (x.Start - change).TotalSeconds <= 180)
                            .OrderBy(x => x.Start).FirstOrDefault();
                        if (hit == null) continue;
                        used.Add(hit.Run.Id);
                        var flow = hit.Run.GetAttributeValue<EntityReference>("workflow");
                        var status = hit.Run.GetAttributeValue<string>("status");
                        AddRow(timeline, hit.Start, status == "Failed" ? "Flow run failed" : "Flow run",
                            (flow?.Name ?? "Flow") + " (" + status + "), likely triggered by the change at " + When(change),
                            null, UiKit.FirstLine(hit.Run.GetAttributeValue<string>("errormessage"), 500),
                            org?.FlowRunUrl(flow?.Id ?? Guid.Empty, hit.Run.GetAttributeValue<string>("name")));
                        matched++;
                    }
                }
                result.Notes.Add(flows.Count + " cloud flow(s) trigger on " + target.Table + ": " + string.Join(", ", flows.Take(6).Select(f => f.GetAttributeValue<string>("name"))) +
                                 ". Runs are matched to this record by timing, so treat them as likely, not certain." + (matched == 0 ? " None matched." : ""));
            }
            catch (Exception ex)
            {
                result.Notes.Add(Dv.IsMissingTable(ex)
                    ? "Flow run history isn't available in this environment."
                    : "Couldn't read flow runs: " + UiKit.FirstLine(Dv.Message(ex), 200));
            }
        }

        // ---- access ---------------------------------------------------------------------------

        private DataTable BuildAccess(RecordTarget target, Entity record, XrayResult result)
        {
            var t = UiKit.NewTable("Who", "Type", "How", "Access");
            var owner = record.GetAttributeValue<EntityReference>("ownerid");
            if (owner != null) t.Rows.Add(owner.Name, owner.LogicalName == "team" ? "Team" : "User", "Owner", "Full (owner)");
            var bu = record.GetAttributeValue<EntityReference>("owningbusinessunit");
            if (bu != null) t.Rows.Add(bu.Name, "Business unit", "Owning business unit", "Depends on each user's role");
            if (meta.OwnershipType == OwnershipTypes.OrganizationOwned)
                t.Rows.Add("Everyone with read access to " + target.Table, "Organisation", "Organisation-owned table", "Depends on each user's role");

            try
            {
                var resp = (RetrieveSharedPrincipalsAndAccessResponse)svc.Execute(new RetrieveSharedPrincipalsAndAccessRequest
                {
                    Target = new EntityReference(target.Table, target.Id)
                });
                foreach (var pa in resp.PrincipalAccesses)
                    t.Rows.Add(ResolveName(pa.Principal), pa.Principal.LogicalName == "team" ? "Team" : "User", "Shared", pa.AccessMask.ToString().Replace("Access", ""));
                if (resp.PrincipalAccesses.Length == 0) result.Notes.Add("This record isn't shared with anyone directly.");
            }
            catch (Exception ex)
            {
                result.Notes.Add("Couldn't read sharing: " + UiKit.FirstLine(Dv.Message(ex), 200));
            }
            return t;
        }

        private string ResolveName(EntityReference r)
        {
            if (!string.IsNullOrEmpty(r.Name)) return r.Name;
            try
            {
                var field = r.LogicalName == "team" ? "name" : "fullname";
                return svc.Retrieve(r.LogicalName, r.Id, new ColumnSet(field)).GetAttributeValue<string>(field) ?? r.Id.ToString();
            }
            catch { return r.Id.ToString(); }
        }

        private static string When(DateTime utc)
        {
            var local = utc.Kind == DateTimeKind.Local ? utc : utc.ToLocalTime();
            return local.Date == DateTime.Now.Date ? local.ToString("HH:mm:ss") : local.ToString("d MMM HH:mm:ss");
        }

        private static void AddRow(DataTable t, DateTime when, string source, string what, string who, string details, string url)
        {
            t.Rows.Add(UiKit.Local(when), source, what, who ?? "", details ?? "", url ?? "", when);
        }
    }
}
