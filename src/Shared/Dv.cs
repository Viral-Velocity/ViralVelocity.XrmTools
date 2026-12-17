using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.ServiceModel;
using System.Xml.Linq;
using Microsoft.Crm.Sdk.Messages;
using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Messages;
using Microsoft.Xrm.Sdk.Metadata;
using Microsoft.Xrm.Sdk.Organization;
using Microsoft.Xrm.Sdk.Query;

namespace ViralVelocity.XrmTools.Shared
{
    /// <summary>Details of the connected environment, read once per connection.</summary>
    public sealed class OrgInfo
    {
        public Guid OrganizationId { get; private set; }
        public string FriendlyName { get; private set; }
        public string UniqueName { get; private set; }
        public string WebUrl { get; private set; }
        public string EnvironmentId { get; private set; }
        public int LanguageCode { get; private set; } = 1033;
        /// <summary>0 = Off, 1 = Exception, 2 = All.</summary>
        public int PluginTraceLogSetting { get; private set; } = -1;
        public bool IsAuditEnabled { get; private set; }
        public bool IsUserAccessAuditEnabled { get; private set; }

        public static OrgInfo Load(IOrganizationService svc)
        {
            var info = new OrgInfo();
            var resp = (RetrieveCurrentOrganizationResponse)svc.Execute(
                new RetrieveCurrentOrganizationRequest { AccessType = EndpointAccessType.Default });
            var d = resp.Detail;
            info.OrganizationId = d.OrganizationId;
            info.FriendlyName = d.FriendlyName;
            info.UniqueName = d.UniqueName;
            if (d.Endpoints != null && d.Endpoints.ContainsKey(EndpointType.WebApplication))
                info.WebUrl = d.Endpoints[EndpointType.WebApplication].TrimEnd('/');
            // EnvironmentId exists on newer SDK versions only; read it without a compile-time dependency.
            info.EnvironmentId = Convert.ToString(Dv.GetProp(d, "EnvironmentId"));

            var org = svc.Retrieve("organization", info.OrganizationId,
                new ColumnSet("languagecode", "plugintracelogsetting", "isauditenabled", "isuseraccessauditenabled"));
            info.LanguageCode = org.GetAttributeValue<int?>("languagecode") ?? 1033;
            info.PluginTraceLogSetting = org.GetAttributeValue<OptionSetValue>("plugintracelogsetting")?.Value ?? -1;
            info.IsAuditEnabled = org.GetAttributeValue<bool>("isauditenabled");
            info.IsUserAccessAuditEnabled = org.GetAttributeValue<bool>("isuseraccessauditenabled");
            return info;
        }

        public string RecordUrl(string table, Guid id)
        {
            if (string.IsNullOrEmpty(WebUrl) || id == Guid.Empty) return "";
            return WebUrl + "/main.aspx?etn=" + table + "&id=" + id + "&pagetype=entityrecord";
        }

        public string FlowUrl(Guid flowId)
        {
            if (string.IsNullOrEmpty(EnvironmentId) || flowId == Guid.Empty) return "";
            return "https://make.powerautomate.com/environments/" + EnvironmentId + "/flows/" + flowId + "/details";
        }

        public string FlowRunUrl(Guid flowId, string runName)
        {
            if (string.IsNullOrEmpty(EnvironmentId) || flowId == Guid.Empty || string.IsNullOrEmpty(runName)) return "";
            return "https://make.powerautomate.com/environments/" + EnvironmentId + "/flows/" + flowId + "/runs/" + runName;
        }
    }

    /// <summary>Small Dataverse helpers shared by the tools.</summary>
    public static class Dv
    {
        /// <summary>Retrieves every page of a QueryExpression, up to max rows.</summary>
        public static List<Entity> RetrieveAll(IOrganizationService svc, QueryExpression query, int max = 50000, BackgroundWorker worker = null, string progressLabel = null)
        {
            var all = new List<Entity>();
            query.PageInfo = new PagingInfo { Count = Math.Min(5000, max), PageNumber = 1 };
            while (true)
            {
                if (worker != null && worker.CancellationPending) break;
                var page = svc.RetrieveMultiple(query);
                all.AddRange(page.Entities);
                if (worker != null && progressLabel != null) worker.ReportProgress(0, progressLabel + " (" + all.Count + ")");
                if (!page.MoreRecords || all.Count >= max) break;
                query.PageInfo.PageNumber++;
                query.PageInfo.PagingCookie = page.PagingCookie;
            }
            return all.Count > max ? all.Take(max).ToList() : all;
        }

        /// <summary>Retrieves every page of a FetchXML query (non-aggregate), up to max rows.</summary>
        public static List<Entity> RetrieveAllFetch(IOrganizationService svc, string fetchXml, int max = 50000, BackgroundWorker worker = null)
        {
            var all = new List<Entity>();
            var doc = XDocument.Parse(fetchXml);
            var fetch = doc.Root;
            var page = 1;
            string cookie = null;
            while (true)
            {
                if (worker != null && worker.CancellationPending) break;
                fetch.SetAttributeValue("page", page);
                fetch.SetAttributeValue("count", Math.Min(5000, max));
                if (cookie != null) fetch.SetAttributeValue("paging-cookie", cookie);
                var result = svc.RetrieveMultiple(new FetchExpression(doc.ToString(SaveOptions.DisableFormatting)));
                all.AddRange(result.Entities);
                if (!result.MoreRecords || all.Count >= max) break;
                cookie = result.PagingCookie;
                page++;
            }
            return all.Count > max ? all.Take(max).ToList() : all;
        }

        /// <summary>True when the exception means the table (or a column) doesn't exist in this environment.</summary>
        public static bool IsMissingTable(Exception ex)
        {
            var msg = (ex?.Message ?? "").ToLowerInvariant();
            return msg.Contains("could not find") || msg.Contains("does not exist") || msg.Contains("entity with a name")
                   || msg.Contains("is not a valid entity") || msg.Contains("0x80040217") || msg.Contains("0x80041102");
        }

        public static string Message(Exception ex)
        {
            if (ex is FaultException<OrganizationServiceFault> f && f.Detail != null) return f.Detail.Message;
            return ex?.Message ?? "";
        }

        public static string Formatted(Entity e, string attribute)
        {
            if (e == null || !e.Contains(attribute)) return "";
            if (e.FormattedValues.ContainsKey(attribute)) return e.FormattedValues[attribute];
            return Display(e[attribute]);
        }

        public static string Display(object value)
        {
            switch (value)
            {
                case null: return "";
                case EntityReference r: return string.IsNullOrEmpty(r.Name) ? r.LogicalName + " " + r.Id : r.Name;
                case OptionSetValue o: return o.Value.ToString();
                case Money m: return m.Value.ToString("N2");
                case DateTime d: return UiKit.Local(d);
                case AliasedValue a: return Display(a.Value);
                case EntityCollection c: return string.Join("; ", c.Entities.Select(x => Display(x.Contains("partyid") ? x["partyid"] : x.Id)));
                case bool b: return b ? "Yes" : "No";
                default: return Convert.ToString(value);
            }
        }

        public static T Aliased<T>(Entity e, string alias)
        {
            if (e == null || !e.Contains(alias)) return default(T);
            var v = e[alias];
            if (v is AliasedValue a) v = a.Value;
            if (v is T t) return t;
            try { return (T)Convert.ChangeType(v, typeof(T)); } catch { return default(T); }
        }

        public static object GetProp(object o, string name)
        {
            if (o == null) return null;
            var p = o.GetType().GetProperty(name);
            return p?.GetValue(o, null);
        }

        public static string Label(Label label)
        {
            return label?.UserLocalizedLabel?.Label ?? label?.LocalizedLabels?.FirstOrDefault()?.Label ?? "";
        }

        public static EntityMetadata[] AllTables(IOrganizationService svc)
        {
            var resp = (RetrieveAllEntitiesResponse)svc.Execute(new RetrieveAllEntitiesRequest
            {
                EntityFilters = EntityFilters.Entity,
                RetrieveAsIfPublished = false
            });
            return resp.EntityMetadata;
        }

        public static EntityMetadata Table(IOrganizationService svc, string logicalName, EntityFilters filters = EntityFilters.Attributes)
        {
            var resp = (RetrieveEntityResponse)svc.Execute(new RetrieveEntityRequest
            {
                LogicalName = logicalName,
                EntityFilters = filters,
                RetrieveAsIfPublished = false
            });
            return resp.EntityMetadata;
        }

        /// <summary>Virtual and elastic tables can't be counted or aggregated like standard ones.</summary>
        public static bool IsStandardTable(EntityMetadata em)
        {
            var tableType = Convert.ToString(GetProp(em, "TableType"));
            if (!string.IsNullOrEmpty(tableType)) return string.Equals(tableType, "Standard", StringComparison.OrdinalIgnoreCase);
            var dataProvider = GetProp(em, "DataProviderId") as Guid?;
            return !dataProvider.HasValue || dataProvider.Value == Guid.Empty;
        }
    }
}
