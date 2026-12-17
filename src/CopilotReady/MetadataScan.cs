using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;
using Microsoft.Xrm.Sdk.Metadata;
using ViralVelocity.XrmTools.Shared;

namespace ViralVelocity.CopilotReady
{
    /// <summary>Decides which columns matter for Copilot, scores tables, and builds/parses the AI prompts.</summary>
    internal static class MetadataScan
    {
        public const string TableRowKey = "(table description)";

        private static readonly HashSet<string> SystemColumns = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "createdby", "createdon", "createdonbehalfby", "modifiedby", "modifiedon", "modifiedonbehalfby", "ownerid", "owneridtype",
            "owningbusinessunit", "owningteam", "owninguser", "versionnumber", "importsequencenumber", "overriddencreatedon",
            "timezoneruleversionnumber", "utcconversiontimezonecode", "exchangerate", "transactioncurrencyid", "processid", "stageid",
            "traversedpath", "entityimage", "entityimageid", "entityimage_timestamp", "entityimage_url", "statecode", "statuscode"
        };

        public static bool IsRelevant(AttributeMetadata a, EntityMetadata table, bool includeStandard)
        {
            if (a == null || string.IsNullOrEmpty(a.LogicalName)) return false;
            if (a.IsValidForRead == false || a.AttributeOf != null || a.IsLogical == true) return false;
            if (string.Equals(a.LogicalName, table.PrimaryIdAttribute, StringComparison.OrdinalIgnoreCase)) return false;
            if (SystemColumns.Contains(a.LogicalName) || a.LogicalName.EndsWith("_base", StringComparison.OrdinalIgnoreCase)) return false;

            switch (a.AttributeType)
            {
                case AttributeTypeCode.EntityName:
                case AttributeTypeCode.ManagedProperty:
                case AttributeTypeCode.CalendarRules:
                case AttributeTypeCode.Uniqueidentifier:
                    return false;
                case AttributeTypeCode.Virtual:
                    // Keep multi-select choices; other virtual columns are platform plumbing.
                    if (a.AttributeTypeName?.Value != "MultiSelectPicklistType") return false;
                    break;
            }

            if (a.IsCustomAttribute == true) return true;
            return includeStandard;
        }

        public static bool HasDescription(Microsoft.Xrm.Sdk.Label label) => !string.IsNullOrWhiteSpace(Dv.Label(label));

        public static int Score(bool tableDescribed, int relevant, int described)
        {
            var columnPart = relevant == 0 ? 1.0 : (double)described / relevant;
            return (int)Math.Round(30 * (tableDescribed ? 1 : 0) + 70 * columnPart);
        }

        /// <summary>Dataverse search inclusion; only readable on newer SDK versions, so read it by reflection.</summary>
        public static string InSearch(EntityMetadata em)
        {
            var v = Dv.GetProp(em, "SyncToExternalSearchIndex");
            if (v is bool b) return b ? "Yes" : "No";
            return "?";
        }

        public static string Describe(AttributeMetadata a)
        {
            switch (a)
            {
                case EnumAttributeMetadata e when e.OptionSet?.Options != null && e.OptionSet.Options.Count > 0:
                    var labels = e.OptionSet.Options.Select(o => Dv.Label(o.Label)).Where(l => l != "").Take(25).ToList();
                    return "options: " + string.Join(", ", labels) + (e.OptionSet.Options.Count > 25 ? ", …" : "");
                case BooleanAttributeMetadata b when b.OptionSet != null:
                    return "yes/no: " + Dv.Label(b.OptionSet.TrueOption?.Label) + " / " + Dv.Label(b.OptionSet.FalseOption?.Label);
                case LookupAttributeMetadata l when l.Targets != null && l.Targets.Length > 0:
                    return "points to: " + string.Join(", ", l.Targets);
                case StringAttributeMetadata s:
                    return "text, max " + s.MaxLength + (s.Format.HasValue && s.Format.Value != Microsoft.Xrm.Sdk.Metadata.StringFormat.Text ? ", format " + s.Format.Value : "");
                case MemoAttributeMetadata m:
                    return "long text, max " + m.MaxLength;
                case DateTimeAttributeMetadata d:
                    return d.Format == DateTimeFormat.DateOnly ? "date" : "date and time";
                default:
                    return "";
            }
        }

        public const string SystemPrompt =
            "You write metadata descriptions for Microsoft Dataverse tables and columns. Microsoft Copilot, Copilot Studio agents and " +
            "Dataverse search read these descriptions to understand the data, and makers read them in the Power Apps designer.\n" +
            "Rules:\n" +
            "- Plain UK English. One or two sentences, at most 300 characters.\n" +
            "- Say what the column holds and, for choices, what the values mean in practice.\n" +
            "- Where natural, mention other names a business user might use for it (for example: \"Also called the customer reference.\").\n" +
            "- Do not invent business rules, owners or processes that the names, types and organisation context don't support. " +
            "If the purpose is unclear, write a neutral description and set confidence to \"low\".\n" +
            "- Never include personal data or example values.\n" +
            "- If a current description is given and is good, keep its meaning and only improve the wording.\n" +
            "Return only JSON in this shape: {\"table\":{\"description\":\"...\",\"synonyms\":[\"...\"],\"confidence\":\"high|medium|low\"}," +
            "\"columns\":[{\"name\":\"logical name\",\"description\":\"...\",\"synonyms\":[\"...\"],\"confidence\":\"high|medium|low\"}]}. " +
            "Include \"table\" only when asked to describe the table. Give at most 4 synonyms each.";

        public static string BuildUserPrompt(EntityMetadata table, IEnumerable<AttributeMetadata> columns, bool includeTable, string orgContext)
        {
            var sb = new StringBuilder();
            sb.AppendLine("Organisation context: " + (string.IsNullOrWhiteSpace(orgContext) ? "none given." : orgContext.Trim()));
            sb.AppendLine("Table: " + Dv.Label(table.DisplayName) + " (" + table.LogicalName + "), " + (table.IsCustomEntity == true ? "custom" : "standard") + " table.");
            sb.AppendLine("Plural name: " + Dv.Label(table.DisplayCollectionName));
            sb.AppendLine("Primary name column: " + table.PrimaryNameAttribute);
            sb.AppendLine("Current table description: " + (HasDescription(table.Description) ? Dv.Label(table.Description) : "(none)"));
            sb.AppendLine(includeTable ? "Describe the table and the columns below." : "Describe only the columns below (not the table).");
            sb.AppendLine("Columns (logical name | display name | type | details | current description):");
            foreach (var a in columns)
            {
                sb.Append("- ").Append(a.LogicalName).Append(" | ").Append(Dv.Label(a.DisplayName)).Append(" | ")
                  .Append(a.AttributeTypeName?.Value ?? a.AttributeType?.ToString()).Append(" | ").Append(Describe(a)).Append(" | ")
                  .AppendLine(HasDescription(a.Description) ? Dv.Label(a.Description) : "(none)");
            }
            return sb.ToString();
        }

        public sealed class Suggestion
        {
            public string Name;          // logical name, or TableRowKey
            public string Description;
            public string Synonyms;
            public string Confidence;
        }

        public static List<Suggestion> Parse(string content)
        {
            var text = (content ?? "").Trim();
            // Some models wrap JSON in a code fence despite json mode.
            if (text.StartsWith("```"))
            {
                var firstBrace = text.IndexOf('{');
                var lastBrace = text.LastIndexOf('}');
                if (firstBrace >= 0 && lastBrace > firstBrace) text = text.Substring(firstBrace, lastBrace - firstBrace + 1);
            }
            var root = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Deserialize<Dictionary<string, object>>(text);
            var list = new List<Suggestion>();
            if (root.TryGetValue("table", out var t) && t is Dictionary<string, object> td)
                list.Add(ToSuggestion(TableRowKey, td));
            if (root.TryGetValue("columns", out var c) && c is ArrayList cols)
            {
                foreach (var item in cols.OfType<Dictionary<string, object>>())
                {
                    var name = item.TryGetValue("name", out var n) ? Convert.ToString(n) : "";
                    if (!string.IsNullOrWhiteSpace(name)) list.Add(ToSuggestion(name.Trim(), item));
                }
            }
            return list;
        }

        private static Suggestion ToSuggestion(string name, Dictionary<string, object> d)
        {
            var desc = d.TryGetValue("description", out var v) ? Convert.ToString(v)?.Trim() : "";
            if (desc != null && desc.Length > 500) desc = desc.Substring(0, 500);
            var syn = "";
            if (d.TryGetValue("synonyms", out var s) && s is ArrayList arr)
                syn = string.Join("; ", arr.Cast<object>().Select(Convert.ToString).Where(x => !string.IsNullOrWhiteSpace(x)).Take(4));
            var conf = d.TryGetValue("confidence", out var cf) ? Convert.ToString(cf)?.Trim().ToLowerInvariant() : "medium";
            return new Suggestion { Name = name, Description = desc, Synonyms = syn, Confidence = string.IsNullOrEmpty(conf) ? "medium" : conf };
        }
    }
}
