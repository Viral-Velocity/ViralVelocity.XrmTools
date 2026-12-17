using System;
using System.Linq;
using System.Text.RegularExpressions;

namespace ViralVelocity.RecordXray
{
    /// <summary>Works out the table and id from whatever the user pasted.</summary>
    public sealed class RecordTarget
    {
        public string Table { get; private set; }
        public Guid Id { get; private set; }

        private static readonly Regex GuidPattern = new Regex(
            @"\{?([0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12})\}?", RegexOptions.Compiled);

        /// <summary>
        /// Accepts a model-driven app URL (…main.aspx?…etn=account&amp;id=…), "account 0000-…", "account,0000-…",
        /// "account/0000-…" or a bare GUID (table then comes from fallbackTable).
        /// </summary>
        public static RecordTarget Parse(string input, string fallbackTable, out string error)
        {
            error = null;
            input = (input ?? "").Trim();
            if (input.Length == 0) { error = "Paste a record URL or a table name and id."; return null; }

            string table = null;
            Guid id = Guid.Empty;

            if (input.StartsWith("http", StringComparison.OrdinalIgnoreCase) && Uri.TryCreate(input, UriKind.Absolute, out var uri))
            {
                var query = (uri.Query ?? "").TrimStart('?') + "&" + (uri.Fragment ?? "").TrimStart('#');
                foreach (var part in query.Split('&'))
                {
                    var kv = part.Split(new[] { '=' }, 2);
                    if (kv.Length != 2) continue;
                    var key = kv[0].ToLowerInvariant();
                    var value = Uri.UnescapeDataString(kv[1].Replace('+', ' '));
                    if (key == "etn" || key == "entityname" || key == "logicalname") table = value;
                    else if (key == "id" && Guid.TryParse(value.Trim('{', '}'), out var g)) id = g;
                }
                if (id == Guid.Empty)
                {
                    var m = GuidPattern.Matches(uri.AbsolutePath).Cast<Match>().LastOrDefault();
                    if (m != null) id = Guid.Parse(m.Groups[1].Value);
                }
            }
            else
            {
                var m = GuidPattern.Match(input);
                if (m.Success)
                {
                    id = Guid.Parse(m.Groups[1].Value);
                    var rest = input.Remove(m.Index, m.Length).Trim(' ', ',', '/', ';', ':', '\t');
                    if (rest.Length > 0) table = rest;
                }
            }

            if (string.IsNullOrWhiteSpace(table)) table = fallbackTable;
            if (id == Guid.Empty) { error = "Couldn't find a record id in what you pasted."; return null; }
            if (string.IsNullOrWhiteSpace(table)) { error = "NEED_TABLE"; return new RecordTarget { Id = id }; }

            return new RecordTarget { Table = table.Trim().ToLowerInvariant(), Id = id };
        }

        public RecordTarget WithTable(string table) => new RecordTarget { Table = table.Trim().ToLowerInvariant(), Id = Id };
    }
}
