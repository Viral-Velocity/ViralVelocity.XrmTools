using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Metadata;
using ViralVelocity.XrmTools.Shared;

namespace ViralVelocity.MorningCheck.Checks
{
    /// <summary>
    /// Record counts per table compared with an earlier snapshot saved on this PC.
    /// Dataverse refreshes these counts at most once a day, so growth shows from the second day onwards.
    /// </summary>
    public sealed class RecordGrowthCheck : ICheck
    {
        public string Name => "Record growth since last check";

        private static readonly HashSet<string> LogTables = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "asyncoperation", "plugintracelog", "workflowlog", "bulkdeletefailure", "importlog", "importdata", "duplicaterecord",
            "activitymimeattachment", "annotation", "email", "processsession", "msdyn_solutionhistorydata", "tracelog", "postfollow", "post"
        };

        public CheckResult Run(CheckContext ctx)
        {
            ctx.Worker?.ReportProgress(0, "Reading table list");
            var tables = Dv.AllTables(ctx.Service)
                .Where(t => Dv.IsStandardTable(t) && t.IsIntersect != true && !string.IsNullOrEmpty(t.LogicalName))
                .ToDictionary(t => t.LogicalName, t => t, StringComparer.OrdinalIgnoreCase);

            var now = CountAll(ctx, tables.Keys.ToList());
            if (now.Count == 0)
                return CheckResult.Skipped(Name, "Dataverse didn't return record counts for this environment.");

            var folder = Path.Combine(ctx.DataFolder, ctx.Org?.OrganizationId.ToString() ?? "unknown");
            Directory.CreateDirectory(folder);
            var previous = LoadBaseline(folder, out var baselineTime);
            SaveSnapshot(folder, now);

            if (previous == null)
            {
                return new CheckResult
                {
                    Name = Name,
                    Severity = Severity.Info,
                    Count = 0,
                    Summary = "Baseline saved for " + now.Count + " tables (" + now.Values.Sum().ToString("N0") + " records). Growth shows from your next check tomorrow.",
                    Advice = "Counts come from a daily Dataverse snapshot and are saved on this PC only.",
                    Details = Table(tables, now, new Dictionary<string, long>(), 30)
                };
            }

            var details = Table(tables, now, previous, 40);
            var flagged = new List<string>();
            foreach (var kv in now)
            {
                previous.TryGetValue(kv.Key, out var before);
                var delta = kv.Value - before;
                if (delta >= 100000 || (before >= 10000 && delta >= before / 2)) flagged.Add(kv.Key);
            }

            var totalDelta = now.Values.Sum() - previous.Where(p => now.ContainsKey(p.Key)).Sum(p => p.Value);
            var since = baselineTime.HasValue ? baselineTime.Value.ToLocalTime().ToString("d MMM HH:mm") : "the last check";
            return new CheckResult
            {
                Name = Name,
                Count = flagged.Count,
                Severity = flagged.Count > 0 ? Severity.Warning : Severity.Info,
                Summary = (totalDelta >= 0 ? "+" : "") + totalDelta.ToString("N0") + " records since " + since + "." +
                          (flagged.Count > 0 ? " Fast growth in: " + string.Join(", ", flagged.Take(4)) + "." : " No unusual growth."),
                Advice = "Fast growth in log tables (system jobs, trace logs) usually means a runaway process and costs storage.",
                Details = details
            };
        }

        private static Dictionary<string, long> CountAll(CheckContext ctx, List<string> names)
        {
            var result = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            var chunks = names.Select((n, i) => new { n, i }).GroupBy(x => x.i / 100).Select(g => g.Select(x => x.n).ToList()).ToList();
            var done = 0;
            foreach (var chunk in chunks)
            {
                if (ctx.Worker != null && ctx.Worker.CancellationPending) break;
                CountChunk(ctx.Service, chunk, result);
                done += chunk.Count;
                ctx.Worker?.ReportProgress(0, "Counting records (" + done + " of " + names.Count + " tables)");
            }
            return result;
        }

        /// <summary>Counts a batch; if Dataverse rejects it, splits the batch to skip only the tables it can't count.</summary>
        private static void CountChunk(IOrganizationService svc, List<string> chunk, Dictionary<string, long> into)
        {
            try
            {
                // Generic request so this compiles against any SDK version; the response is EntityRecordCountCollection.
                var req = new OrganizationRequest("RetrieveTotalRecordCount");
                req.Parameters["EntityNames"] = chunk.ToArray();
                var resp = svc.Execute(req);
                if (resp.Results.Contains("EntityRecordCountCollection") &&
                    resp.Results["EntityRecordCountCollection"] is IEnumerable<KeyValuePair<string, long>> counts)
                {
                    foreach (var kv in counts) into[kv.Key] = kv.Value;
                }
            }
            catch
            {
                if (chunk.Count == 1) return;
                var half = chunk.Count / 2;
                CountChunk(svc, chunk.Take(half).ToList(), into);
                CountChunk(svc, chunk.Skip(half).ToList(), into);
            }
        }

        private static System.Data.DataTable Table(Dictionary<string, EntityMetadata> tables, Dictionary<string, long> now,
            Dictionary<string, long> previous, int take)
        {
            var t = UiKit.NewTable("Table", "Display name", "Records now", "Change", "Change %", "Previous", "Note");
            var rows = now.Select(kv =>
            {
                var had = previous.TryGetValue(kv.Key, out var before);
                return new { Name = kv.Key, Now = kv.Value, Before = had ? before : (long?)null, Delta = had ? kv.Value - before : 0L };
            });
            var ordered = previous.Count == 0 ? rows.OrderByDescending(r => r.Now) : rows.OrderByDescending(r => r.Delta).ThenByDescending(r => r.Now);
            foreach (var r in ordered.Take(take))
            {
                tables.TryGetValue(r.Name, out var md);
                var pct = r.Before.HasValue && r.Before.Value > 0 ? ((double)r.Delta / r.Before.Value).ToString("P0") : "";
                t.Rows.Add(r.Name, md == null ? "" : Dv.Label(md.DisplayName), r.Now.ToString("N0"),
                    r.Before.HasValue ? (r.Delta >= 0 ? "+" : "") + r.Delta.ToString("N0") : "",
                    pct, r.Before?.ToString("N0") ?? "", LogTables.Contains(r.Name) ? "Log or attachment table" : "");
            }
            return t;
        }

        // ---- snapshots: one tab-separated file per day, kept for 30 days ---------------------------

        private static void SaveSnapshot(string folder, Dictionary<string, long> counts)
        {
            var file = Path.Combine(folder, DateTime.UtcNow.ToString("yyyy-MM-dd") + ".tsv");
            var lines = new List<string> { DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture) };
            lines.AddRange(counts.OrderBy(k => k.Key).Select(k => k.Key + "\t" + k.Value.ToString(CultureInfo.InvariantCulture)));
            File.WriteAllLines(file, lines);
            foreach (var old in Directory.GetFiles(folder, "*.tsv").Where(f => File.GetLastWriteTimeUtc(f) < DateTime.UtcNow.AddDays(-30)))
            {
                try { File.Delete(old); } catch { /* ignore */ }
            }
        }

        /// <summary>The newest snapshot at least 20 hours old, or else the oldest one from an earlier day.</summary>
        private static Dictionary<string, long> LoadBaseline(string folder, out DateTime? takenUtc)
        {
            takenUtc = null;
            var today = DateTime.UtcNow.ToString("yyyy-MM-dd") + ".tsv";
            var snapshots = Directory.GetFiles(folder, "*.tsv")
                .Where(f => !string.Equals(Path.GetFileName(f), today, StringComparison.OrdinalIgnoreCase))
                .Select(f => new { File = f, Time = ReadTime(f) })
                .Where(s => s.Time.HasValue)
                .OrderByDescending(s => s.Time.Value).ToList();
            if (snapshots.Count == 0) return null;
            var pick = snapshots.FirstOrDefault(s => s.Time.Value <= DateTime.UtcNow.AddHours(-20)) ?? snapshots.Last();
            takenUtc = pick.Time;
            var dict = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            foreach (var line in File.ReadAllLines(pick.File).Skip(1))
            {
                var parts = line.Split('\t');
                if (parts.Length == 2 && long.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var n)) dict[parts[0]] = n;
            }
            return dict;
        }

        private static DateTime? ReadTime(string file)
        {
            try
            {
                var first = File.ReadLines(file).FirstOrDefault();
                return DateTime.TryParse(first, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var t) ? t.ToUniversalTime() : (DateTime?)null;
            }
            catch { return null; }
        }
    }
}
