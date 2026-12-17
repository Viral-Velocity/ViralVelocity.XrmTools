using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Web.Script.Serialization;

namespace ViralVelocity.LicenceOptimiser
{
    /// <summary>Licences per user, read from the Microsoft 365 admin centre "Export users" CSV.</summary>
    public sealed class LicenceFile
    {
        public string Path { get; private set; }
        public Dictionary<string, UserLicences> ByUpn { get; } = new Dictionary<string, UserLicences>(StringComparer.OrdinalIgnoreCase);

        public static LicenceFile Load(string path)
        {
            var rows = CsvReader.Read(File.ReadAllText(path, Encoding.UTF8));
            if (rows.Count < 2) throw new InvalidDataException("The file has no rows.");
            var header = rows[0].Select(h => h.Trim().Trim('﻿').ToLowerInvariant()).ToList();
            int Find(params string[] names) => header.FindIndex(h => names.Contains(h));

            var upnCol = Find("user principal name", "userprincipalname", "upn", "sign-in name");
            var licCol = Find("licenses", "licences", "assigned licenses", "assignedlicenses", "licence", "license");
            var nameCol = Find("display name", "displayname", "name");
            var blockCol = Find("block credential", "blockcredential", "sign-in blocked", "account enabled");
            if (upnCol < 0 || licCol < 0)
                throw new InvalidDataException("Couldn't find the \"User principal name\" and \"Licenses\" columns. Export users from the Microsoft 365 admin centre (Users > Active users > Export users).");

            var file = new LicenceFile { Path = path };
            foreach (var r in rows.Skip(1))
            {
                if (r.Count <= Math.Max(upnCol, licCol)) continue;
                var upn = r[upnCol].Trim();
                if (upn.Length == 0) continue;
                var lic = r[licCol].Trim();
                var names = lic.Length == 0 || lic.Equals("Unlicensed", StringComparison.OrdinalIgnoreCase)
                    ? new List<string>()
                    : lic.Split(new[] { '+', ';' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()).Where(x => x.Length > 0).ToList();
                var blocked = false;
                if (blockCol >= 0 && blockCol < r.Count)
                {
                    var v = r[blockCol].Trim().ToLowerInvariant();
                    blocked = header[blockCol] == "account enabled" ? v == "false" : v == "true";
                }
                file.ByUpn[upn] = new UserLicences(upn, nameCol >= 0 && nameCol < r.Count ? r[nameCol].Trim() : upn, names, blocked);
            }
            return file;
        }
    }

    public sealed class UserLicences
    {
        public string Upn { get; }
        public string DisplayName { get; }
        public List<string> Names { get; }
        public bool SignInBlocked { get; }

        public UserLicences(string upn, string displayName, List<string> names, bool blocked)
        {
            Upn = upn;
            DisplayName = displayName;
            Names = names;
            SignInBlocked = blocked;
        }

        private bool Any(Func<string, bool> test) => Names.Any(n => test(n.ToLowerInvariant()));

        /// <summary>A full Dynamics 365 app licence (Sales, Customer Service, Field Service and so on).</summary>
        public bool HasDynamicsFull => Any(n => n.Contains("dynamics 365") && !n.Contains("team member") && !n.Contains("business central")
                                                && !n.Contains("finance") && !n.Contains("supply chain") && !n.Contains("commerce") && !n.Contains("human resources"));
        public bool HasTeamMembers => Any(n => n.Contains("team member"));
        public bool HasPowerAppsPremium => Any(n => n.Contains("power apps premium") || n.Contains("power apps per user"));
        public bool HasPowerAppsPerApp => Any(n => n.Contains("power apps per app"));
        public bool HasAnyBusinessApp => HasDynamicsFull || HasTeamMembers || HasPowerAppsPremium || HasPowerAppsPerApp;

        public string Summary => Names.Count == 0 ? "None" : string.Join(" + ", Names.Where(n => IsBusinessApp(n)).DefaultIfEmpty("No Dynamics 365 or Power Apps licence"));

        private static bool IsBusinessApp(string n)
        {
            var l = n.ToLowerInvariant();
            return l.Contains("dynamics 365") || l.Contains("power apps") || l.Contains("power automate") || l.Contains("copilot studio");
        }
    }

    /// <summary>Restricted tables from the embedded rules file.</summary>
    public sealed class RestrictedTables
    {
        public string Checked { get; private set; }
        public string Rule { get; private set; }
        public Dictionary<string, string> Apps { get; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, string> Names { get; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, string> Notes { get; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public static RestrictedTables Load()
        {
            var asm = Assembly.GetExecutingAssembly();
            using (var s = asm.GetManifestResourceStream("ViralVelocity.LicenceOptimiser.restricted-tables.json"))
            using (var reader = new StreamReader(s ?? throw new InvalidOperationException("Rules file missing from the build."), Encoding.UTF8))
            {
                var root = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(reader.ReadToEnd());
                var r = new RestrictedTables { Checked = Convert.ToString(root["checked"]), Rule = Convert.ToString(root["rule"]) };
                foreach (var t in ((ArrayList)root["tables"]).OfType<Dictionary<string, object>>())
                {
                    var ln = Convert.ToString(t["logicalName"]);
                    r.Apps[ln] = string.Join(" or ", ((ArrayList)t["apps"]).Cast<object>().Select(Convert.ToString));
                    r.Names[ln] = Convert.ToString(t["name"]);
                    if (t.TryGetValue("note", out var note)) r.Notes[ln] = Convert.ToString(note);
                }
                return r;
            }
        }

        public bool Contains(string table) => Apps.ContainsKey(table);
    }

    /// <summary>Small RFC 4180 CSV reader (quoted fields, embedded commas and new lines).</summary>
    internal static class CsvReader
    {
        public static List<List<string>> Read(string text)
        {
            var rows = new List<List<string>>();
            var row = new List<string>();
            var field = new StringBuilder();
            var quoted = false;
            for (var i = 0; i < text.Length; i++)
            {
                var c = text[i];
                if (quoted)
                {
                    if (c == '"')
                    {
                        if (i + 1 < text.Length && text[i + 1] == '"') { field.Append('"'); i++; }
                        else quoted = false;
                    }
                    else field.Append(c);
                    continue;
                }
                switch (c)
                {
                    case '"': quoted = true; break;
                    case ',': row.Add(field.ToString()); field.Clear(); break;
                    case '\r': break;
                    case '\n':
                        row.Add(field.ToString()); field.Clear();
                        if (row.Count > 1 || row[0].Length > 0) rows.Add(row);
                        row = new List<string>();
                        break;
                    default: field.Append(c); break;
                }
            }
            if (field.Length > 0 || row.Count > 0) { row.Add(field.ToString()); rows.Add(row); }
            return rows;
        }
    }
}
