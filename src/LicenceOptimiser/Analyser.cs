using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Globalization;
using System.Linq;
using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Messages;
using Microsoft.Xrm.Sdk.Metadata;
using Microsoft.Xrm.Sdk.Query;
using ViralVelocity.XrmTools.Shared;

namespace ViralVelocity.LicenceOptimiser
{
    public sealed class AnalysisResult
    {
        public DataTable Users { get; set; }
        public List<string> Notes { get; } = new List<string>();
        public int ActiveUsers { get; set; }
        public int Candidates { get; set; }
        public int ComplianceFlags { get; set; }
        public int TablesScanned { get; set; }
        public int ActivityDays { get; set; }
        public bool HadLicenceFile { get; set; }
    }

    /// <summary>Works out what each user does and suggests a licence review. Runs on a background thread.</summary>
    public sealed class Analyser
    {
        private readonly IOrganizationService svc;
        private readonly OrgInfo org;
        private readonly BackgroundWorker worker;
        private readonly LicenceOptimiserSettings settings;
        private readonly LicenceFile licences;
        private readonly RestrictedTables restricted;

        private static readonly string[] CoreTables =
        {
            "account", "contact", "lead", "opportunity", "incident", "task", "phonecall", "email", "appointment", "annotation",
            "quote", "salesorder", "invoice", "knowledgearticle", "product", "campaign", "contract", "entitlement", "queueitem", "letter", "fax"
        };

        private static readonly HashSet<string> SkipTables = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "asyncoperation", "plugintracelog", "workflowlog", "audit", "principalobjectaccess", "activitypointer", "activityparty",
            "systemuser", "team", "businessunit", "usersettings", "userquery", "userqueryvisualization", "duplicaterecord", "importlog",
            "bulkdeletefailure", "postfollow", "post", "processsession", "subscription", "subscriptionsyncinfo", "mailboxtrackingfolder"
        };

        private sealed class UserStats
        {
            public Entity User;
            public DateTime? LastAccess;
            public DateTime? LastChange;
            public readonly Dictionary<string, long> Changes = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            public long Created;
            public long LastChanged;
            public long TotalChanges => Changes.Values.Sum();
        }

        public Analyser(IOrganizationService svc, OrgInfo org, BackgroundWorker worker, LicenceOptimiserSettings settings, LicenceFile licences, RestrictedTables restricted)
        {
            this.svc = svc;
            this.org = org;
            this.worker = worker;
            this.settings = settings;
            this.licences = licences;
            this.restricted = restricted;
        }

        public AnalysisResult Run()
        {
            var result = new AnalysisResult { ActivityDays = settings.ActivityDays, HadLicenceFile = licences != null };
            var since = DateTime.UtcNow.AddDays(-settings.ActivityDays);

            Progress("Reading users");
            var users = ReadUsers();
            var stats = users.ToDictionary(u => u.Id, u => new UserStats { User = u });
            result.ActiveUsers = users.Count;

            ReadLastAccess(stats, since, result);
            ReadChanges(stats, since, result);

            result.Users = BuildTable(stats.Values.ToList(), result);
            return result;
        }

        private void Progress(string text) => worker?.ReportProgress(0, text);

        private List<Entity> ReadUsers()
        {
            var q = new QueryExpression("systemuser")
            {
                ColumnSet = new ColumnSet("fullname", "domainname", "internalemailaddress", "businessunitid", "accessmode", "islicensed", "createdon")
            };
            q.Criteria.AddCondition("isdisabled", ConditionOperator.Equal, false);
            q.Criteria.AddCondition("accessmode", ConditionOperator.In, 0, 1, 2); // Read-write, Administrative, Read
            q.Criteria.AddCondition("applicationid", ConditionOperator.Null);     // not application users
            q.Criteria.AddCondition("domainname", ConditionOperator.NotNull);
            q.AddOrder("fullname", OrderType.Ascending);
            return Dv.RetrieveAll(svc, q, 50000, worker, "Reading users")
                .Where(u => !string.IsNullOrWhiteSpace(u.GetAttributeValue<string>("domainname"))).ToList();
        }

        // ---- sign-ins from user access auditing ------------------------------------------------

        private void ReadLastAccess(Dictionary<Guid, UserStats> stats, DateTime since, AnalysisResult result)
        {
            if (org == null || !org.IsAuditEnabled || !org.IsUserAccessAuditEnabled)
            {
                result.Notes.Add("User access auditing is off, so sign-ins can't be seen. Activity is judged from record changes only. " +
                                 "Turn on auditing and \"Log access\" in the Power Platform admin centre for better results.");
                return;
            }
            Progress("Reading sign-ins from the audit log");
            var fetch = "<fetch aggregate='true'><entity name='audit'>" +
                        "<attribute name='userid' groupby='true' alias='u' /><attribute name='createdon' aggregate='max' alias='last' />" +
                        "<filter><condition attribute='action' operator='in'><value>64</value><value>65</value></condition>" +
                        "<condition attribute='createdon' operator='ge' value='" + since.ToString("o", CultureInfo.InvariantCulture) + "' /></filter>" +
                        "</entity></fetch>";
            try
            {
                foreach (var e in svc.RetrieveMultiple(new FetchExpression(fetch)).Entities)
                {
                    var user = Dv.Aliased<EntityReference>(e, "u");
                    if (user != null && stats.TryGetValue(user.Id, out var s)) s.LastAccess = Dv.Aliased<DateTime>(e, "last");
                }
            }
            catch (Exception)
            {
                // Aggregates over audit can hit limits on busy environments: ask per user instead, in batches.
                ReadLastAccessPerUser(stats, since);
            }
        }

        private void ReadLastAccessPerUser(Dictionary<Guid, UserStats> stats, DateTime since)
        {
            var ids = stats.Keys.ToList();
            for (var start = 0; start < ids.Count; start += 50)
            {
                if (worker != null && worker.CancellationPending) return;
                Progress("Reading sign-ins (" + Math.Min(start + 50, ids.Count) + " of " + ids.Count + " users)");
                var batch = ids.Skip(start).Take(50).ToList();
                var multi = new ExecuteMultipleRequest
                {
                    Settings = new ExecuteMultipleSettings { ContinueOnError = true, ReturnResponses = true },
                    Requests = new OrganizationRequestCollection()
                };
                foreach (var id in batch)
                {
                    var q = new QueryExpression("audit") { ColumnSet = new ColumnSet("createdon"), TopCount = 1 };
                    q.Criteria.AddCondition("userid", ConditionOperator.Equal, id);
                    q.Criteria.AddCondition("action", ConditionOperator.In, 64, 65);
                    q.Criteria.AddCondition("createdon", ConditionOperator.GreaterEqual, since);
                    q.AddOrder("createdon", OrderType.Descending);
                    multi.Requests.Add(new RetrieveMultipleRequest { Query = q });
                }
                var resp = (ExecuteMultipleResponse)svc.Execute(multi);
                foreach (var item in resp.Responses)
                {
                    if (item.Fault != null || !(item.Response is RetrieveMultipleResponse rm)) continue;
                    var last = rm.EntityCollection.Entities.FirstOrDefault()?.GetAttributeValue<DateTime?>("createdon");
                    if (last.HasValue) stats[batch[item.RequestIndex]].LastAccess = last;
                }
            }
        }

        // ---- record changes per table -----------------------------------------------------------

        private void ReadChanges(Dictionary<Guid, UserStats> stats, DateTime since, AnalysisResult result)
        {
            Progress("Choosing tables to scan");
            var all = Dv.AllTables(svc)
                .Where(t => Dv.IsStandardTable(t) && t.IsIntersect != true && !SkipTables.Contains(t.LogicalName) && !string.IsNullOrEmpty(t.PrimaryIdAttribute))
                .ToList();

            List<EntityMetadata> tables;
            if (settings.ScanAllTables)
                tables = all.Where(t => t.IsValidForAdvancedFind == true).ToList();
            else
            {
                var core = new HashSet<string>(CoreTables, StringComparer.OrdinalIgnoreCase);
                tables = all.Where(t => restricted.Contains(t.LogicalName) || core.Contains(t.LogicalName) ||
                                        (t.IsCustomEntity == true && t.IsValidForAdvancedFind == true)).ToList();
            }

            var skipped = new List<string>();
            for (var i = 0; i < tables.Count; i++)
            {
                if (worker != null && worker.CancellationPending) break;
                var t = tables[i];
                Progress("Reading changes: table " + (i + 1) + " of " + tables.Count + " (" + t.LogicalName + ")");
                foreach (var column in new[] { "createdby", "modifiedby" })
                {
                    var dateColumn = column == "createdby" ? "createdon" : "modifiedon";
                    try { CountChanges(t, column, dateColumn, since, DateTime.UtcNow, stats, 0); }
                    catch (Exception ex)
                    {
                        if (!Dv.IsMissingTable(ex) && !(Dv.Message(ex).IndexOf("attribute", StringComparison.OrdinalIgnoreCase) >= 0))
                            skipped.Add(t.LogicalName);
                        break;
                    }
                }
            }
            result.TablesScanned = tables.Count;
            result.Notes.Add("Changes are counted from who created or last changed each record in " + tables.Count + " tables" +
                             (settings.ScanAllTables ? "" : " (restricted, custom and core tables; turn on \"scan all tables\" for more)") +
                             ". Counts records each user created, plus records they were last to change, in the window.");
            if (skipped.Count > 0) result.Notes.Add("Couldn't count " + skipped.Count + " table(s), usually because they're too large to count in one go: " + string.Join(", ", skipped.Distinct().Take(8)) + ".");
        }

        /// <summary>Counts records per user for a time range; splits the range if Dataverse's aggregate limit is hit.</summary>
        private void CountChanges(EntityMetadata t, string userColumn, string dateColumn, DateTime from, DateTime to, Dictionary<Guid, UserStats> stats, int depth)
        {
            var fetch = "<fetch aggregate='true'><entity name='" + t.LogicalName + "'>" +
                        "<attribute name='" + userColumn + "' groupby='true' alias='u' />" +
                        "<attribute name='" + t.PrimaryIdAttribute + "' aggregate='count' alias='c' />" +
                        "<attribute name='" + dateColumn + "' aggregate='max' alias='last' />" +
                        "<filter><condition attribute='" + dateColumn + "' operator='ge' value='" + from.ToString("o", CultureInfo.InvariantCulture) + "' />" +
                        "<condition attribute='" + dateColumn + "' operator='lt' value='" + to.ToString("o", CultureInfo.InvariantCulture) + "' /></filter>" +
                        "</entity></fetch>";
            EntityCollection rows;
            try { rows = svc.RetrieveMultiple(new FetchExpression(fetch)); }
            catch (Exception ex) when (depth < 6 && Dv.Message(ex).IndexOf("AggregateQueryRecordLimit", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                var mid = from.AddTicks((to - from).Ticks / 2);
                CountChanges(t, userColumn, dateColumn, from, mid, stats, depth + 1);
                CountChanges(t, userColumn, dateColumn, mid, to, stats, depth + 1);
                return;
            }
            foreach (var e in rows.Entities)
            {
                var user = Dv.Aliased<EntityReference>(e, "u");
                if (user == null || !stats.TryGetValue(user.Id, out var s)) continue;
                var count = Convert.ToInt64(Dv.Aliased<object>(e, "c") ?? 0);
                s.Changes.TryGetValue(t.LogicalName, out var existing);
                s.Changes[t.LogicalName] = Math.Max(existing, 0) + count;
                if (userColumn == "createdby") s.Created += count; else s.LastChanged += count;
                var last = Dv.Aliased<DateTime>(e, "last");
                if (last != default(DateTime) && (!s.LastChange.HasValue || last > s.LastChange.Value)) s.LastChange = last;
            }
        }

        // ---- suggestions ------------------------------------------------------------------------

        private DataTable BuildTable(List<UserStats> stats, AnalysisResult result)
        {
            // What to do comes first; the evidence follows.
            var t = UiKit.NewTable("User", "Suggestion", "Why", "Licences", "Last sign-in", "Last change");
            t.Columns.Add("Records created", typeof(long));
            t.Columns.Add("Records last changed", typeof(long));
            t.Columns.Add("Restricted-table changes", typeof(long));
            t.Columns.Add("Main tables");
            t.Columns.Add("Sign-in name");
            t.Columns.Add("Business unit");
            t.Columns.Add("_candidate", typeof(bool));
            t.Columns.Add("_compliance", typeof(bool));
            t.Columns.Add("_url");

            var inactiveBefore = DateTime.UtcNow.AddDays(-settings.InactiveDays);
            var matchedUpns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var s in stats.OrderBy(x => x.User.GetAttributeValue<string>("fullname")))
            {
                var upn = s.User.GetAttributeValue<string>("domainname");
                UserLicences lic = null;
                if (licences != null && upn != null && licences.ByUpn.TryGetValue(upn, out lic)) matchedUpns.Add(upn);

                var restrictedChanges = s.Changes.Where(kv => restricted.Contains(kv.Key)).OrderByDescending(kv => kv.Value).ToList();
                var lastSeen = Max(s.LastAccess, s.LastChange);
                var accessAudited = org != null && org.IsAuditEnabled && org.IsUserAccessAuditEnabled;

                string suggestion, why;
                bool candidate = false, compliance = false;

                if (!lastSeen.HasValue || lastSeen.Value < inactiveBefore)
                {
                    candidate = true;
                    suggestion = accessAudited ? "Review: remove or reassign licence" : "Check sign-ins, then review licence";
                    why = (accessAudited ? "No sign-in or change in " : "No changes in ") + settings.InactiveDays + " days" +
                          (accessAudited ? "." : " (sign-ins aren't audited here).");
                }
                else if (s.TotalChanges == 0)
                {
                    candidate = lic == null || lic.HasDynamicsFull;
                    suggestion = lic != null && !lic.HasDynamicsFull ? "Read-only user" : "Read-only: a lighter licence may fit";
                    why = "Signs in but changed no records in " + settings.ActivityDays + " days. Reading Dynamics 365 data doesn't need a Dynamics 365 licence.";
                }
                else if (restrictedChanges.Count > 0)
                {
                    var apps = restrictedChanges.Select(kv => restricted.Apps[kv.Key]).Distinct().ToList();
                    if (lic != null && !lic.HasDynamicsFull)
                    {
                        compliance = true;
                        suggestion = "Check: may need a Dynamics 365 licence";
                        why = "Changes restricted tables (" + string.Join(", ", restrictedChanges.Take(3).Select(kv => restricted.Names[kv.Key])) +
                              ") but no full Dynamics 365 licence was found in the licence file.";
                    }
                    else
                    {
                        suggestion = "Keep Dynamics 365 licence";
                        why = "Changes restricted tables that need Dynamics 365 " + string.Join(" / ", apps.Take(3)) + ".";
                    }
                }
                else if (lic == null || lic.HasDynamicsFull)
                {
                    candidate = true;
                    var light = s.TotalChanges <= settings.LightUserMaxChanges;
                    suggestion = light ? "Light user: Team Members or Power Apps may fit" : "Power Apps Premium may fit";
                    why = "Only changes non-restricted tables" + (light ? ", and lightly: created " + s.Created + " and last changed " + s.LastChanged +
                          " records in " + settings.ActivityDays + " days" : "") + ". Check which apps they use before changing anything.";
                }
                else
                {
                    suggestion = "Looks right";
                    why = "Active, and doesn't change restricted tables.";
                }

                if (lic != null && lic.SignInBlocked)
                {
                    candidate = true;
                    suggestion = "Remove licence (sign-in blocked)";
                    why = "Sign-in is blocked in Microsoft 365 but the user still holds licences.";
                }

                if (candidate) result.Candidates++;
                if (compliance) result.ComplianceFlags++;

                t.Rows.Add(s.User.GetAttributeValue<string>("fullname"), suggestion, why,
                    lic == null ? (licences == null ? "(import licence file)" : "Not in licence file") : lic.Summary,
                    s.LastAccess.HasValue ? UiKit.Local(s.LastAccess).Substring(0, 10) : (accessAudited ? "None" : "Not audited"),
                    s.LastChange.HasValue ? UiKit.Local(s.LastChange).Substring(0, 10) : "None",
                    s.Created, s.LastChanged,
                    restrictedChanges.Sum(kv => kv.Value),
                    string.Join(", ", s.Changes.OrderByDescending(kv => kv.Value).Take(4).Select(kv => kv.Key + " (" + kv.Value + ")")),
                    upn, s.User.GetAttributeValue<EntityReference>("businessunitid")?.Name,
                    candidate, compliance, org?.RecordUrl("systemuser", s.User.Id));
            }

            // People licensed in Microsoft 365 for business apps who aren't active users of this environment.
            if (licences != null)
            {
                foreach (var lic in licences.ByUpn.Values.Where(l => l.HasAnyBusinessApp && !matchedUpns.Contains(l.Upn)).OrderBy(l => l.DisplayName))
                {
                    result.Candidates++;
                    t.Rows.Add(lic.DisplayName,
                        lic.SignInBlocked ? "Remove licence (sign-in blocked)" : "Check other environments",
                        lic.SignInBlocked
                            ? "Sign-in is blocked in Microsoft 365 but the user still holds licences."
                            : "Holds a Dynamics 365 or Power Apps licence but isn't an active user in this environment. They may use another environment.",
                        lic.Summary, "", "", 0L, 0L, 0L, "", lic.Upn, "", true, false, "");
                }
                result.Notes.Add("Licence file: " + System.IO.Path.GetFileName(licences.Path) + " (" + licences.ByUpn.Count + " people).");
            }
            else
            {
                result.Notes.Add("No licence file loaded. Import the Microsoft 365 \"Export users\" CSV to compare activity with assigned licences.");
            }
            return t;
        }

        private static DateTime? Max(DateTime? a, DateTime? b)
        {
            if (!a.HasValue) return b;
            if (!b.HasValue) return a;
            return a.Value > b.Value ? a : b;
        }
    }
}
