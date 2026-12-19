using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Lyntai.Memory;

namespace Lyntai.Dreaming;

internal static class DreamWindows
{
    internal const string Rebuild = "\nRebuild a retired summary afresh from these originals only. Return one topic or rule. Keep who said what.";
    internal static readonly JsonSerializerOptions Unescaped = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    // The shared fields and the wrapper of a compact window.
    private const int CompactHeader = 128;

    internal static async IAsyncEnumerable<(DreamSource[] Sources, string Data, string? Rebuild)> Group(DreamSnapshot snapshot,
        Dictionary<string, DreamChange> previous, DreamOptions options, IMemoryGraphStore? index, int overhead,
        [EnumeratorCancellation] CancellationToken ct, Func<DreamSource, IEnumerable<string>>? relations = null)
    {
        var limit = options.WindowSize ?? 12;
        var compact = options.Recipe.HasFlag(DreamRecipe.CompactRows);
        var capacity = options.MaxPromptBytes - overhead - 2 - (compact ? CompactHeader : 0);
        var linked = compact && options.Recipe.HasFlag(DreamRecipe.LinkedRows) ? Linked(snapshot, relations) : null;
        // Each listed row costs at most its number and a comma.
        int RowSize(DreamSource s) => compact
            ? Size(Compact(s, limit, true, true).ToJsonString(Unescaped)) + (linked?.GetValueOrDefault(s.Key) is { Count: > 0 } l ? 12 + 4 * l.Count : 0)
            : Size(Row(s, limit));
        string Data(IReadOnlyList<DreamSource> rows)
        {
            if (!compact) return "[" + string.Join(',', rows.Select((s, i) => Row(s, i + 1))) + "]";
            var same = new JsonObject();
            var kind = rows.Select(s => s.Kind).Distinct().Count() == 1;
            var date = rows.Select(Date).Distinct().Count() == 1;
            if (kind) same["kind"] = rows[0].Kind;
            if (date) same["date"] = Date(rows[0]);
            var number = rows.Select((s, i) => (s.Key, i + 1)).ToDictionary();
            var body = new JsonArray([.. rows.Select((s, i) =>
            {
                var row = Compact(s, i + 1, !kind, !date);
                var near = linked?.GetValueOrDefault(s.Key)?.Where(number.ContainsKey).Select(k => number[k]).Where(n => n != i + 1).Order().ToArray() ?? [];
                if (near.Length > 0) row["linked"] = new JsonArray([.. near.Select(n => (JsonNode)n)]);
                return row;
            })]);
            return new JsonObject { ["same"] = same, ["rows"] = body }.ToJsonString(Unescaped);
        }
        if (capacity <= 0 || limit < 2) yield break;
        DreamSource Page(DreamChange c) => new(c.Key, "dream", c.DisplayText, c.OriginDate ?? snapshot.Active!.ProposedAt,
            null, MemoryGrade.Associative);
        var ordered = snapshot.Sources.OrderBy(s => s.CreatedAt)
            .Concat(previous.Values.Where(p => p.Evidence.All(e => e.Quote.Length == 0)).Select(Page)).ToList();
        var pending = ordered.Where(s => s.Text.Length <= capacity && s.Kind.Length <= capacity &&
            RowSize(s) <= capacity).ToDictionary(s => s.Key);
        var words = pending.Values.ToDictionary(s => s.Key, s => Words(s.Text));
        var frequency = words.Values.SelectMany(w => w).CountBy(w => w).ToDictionary();
        var edges = snapshot.Links.Where(l => l.Kind != MemoryEdgeKinds.Resembles)
            .SelectMany(l => new[] { (l.From, l.To, l.Kind), (l.To, l.From, l.Kind) })
            .ToLookup(l => FormattableString.Invariant($"graph/{l.Item1}"));
        var calls = 0;
        var rebuilds = options.DeleteOriginals ? [] : snapshot.Active?.Rebuilds ?? [];
        foreach (var job in rebuilds)
        {
            ct.ThrowIfCancellationRequested();
            if (calls >= options.MaxCalls) yield break;
            var sources = ordered.Where(s => job.Sources.Contains(s.Key)).ToArray();
            if (sources.Length != job.Sources.Length || sources.Length > limit ||
                sources.DistinctBy(s => s.Text).Count() < 2) continue;
            var data = Data(sources);
            if (Size(data) + Size(Rebuild) > capacity + 2) continue;
            calls++;
            yield return (sources, data, job.Key);
        }
        var deferred = snapshot.Active?.Deferred ?? [];
        var unread = options.Recipe.HasFlag(DreamRecipe.Increment) ? snapshot.Unread.ToHashSet() : null;
        var close = unread != null && options.Recipe.HasFlag(DreamRecipe.NearestOnly);
        const int Nearest = 3;
        var touch = close && options.Recipe.HasFlag(DreamRecipe.ReopenTouched);
        var reopened = new HashSet<string>();
        async Task<Dictionary<string, double>> Near(DreamSource anchor)
        {
            var near = new Dictionary<string, double>();
            void Boost(string key, double weight) => near[key] = near.GetValueOrDefault(key) + weight;
            foreach (var (_, to, kind) in edges[anchor.Key])
                Boost(FormattableString.Invariant($"graph/{to}"), kind switch
                {
                    MemoryEdgeKinds.Precedes or MemoryEdgeKinds.Follows => 0.05,
                    MemoryEdgeKinds.PrecedesInThread or MemoryEdgeKinds.FollowsInThread => 2,
                    _ => 1,
                });
            if (index != null && snapshot.Selection.GraphEngine is { } engine)
                foreach (var match in await index.SeedAsync(engine, snapshot.Selection.TaskKey, snapshot.Selection.Scope, anchor.Text, limit, ct))
                    if (match.Matched == true) Boost(FormattableString.Invariant($"graph/{match.Id}"), 1);
            return near;
        }
        double Close(DreamSource anchor, Dictionary<string, double> near, DreamSource s) => near.GetValueOrDefault(s.Key) +
            words[s.Key].Where(words[anchor.Key].Contains).Sum(w => 1d / frequency[w]) +
            (anchor.Sequence != null && s.Sequence != null ? 0.1 / (1 + Math.Abs(anchor.Sequence.Value - s.Sequence.Value)) : 0);
        while (pending.Count > 0 && calls < options.MaxCalls)
        {
            ct.ThrowIfCancellationRequested();
            var seed = unread != null
                ? pending.Values.FirstOrDefault(s => unread.Contains(s.Key))
                : pending.Values.FirstOrDefault(s => !previous.ContainsKey(s.Key) &&
                    snapshot.Active?.Inputs.ContainsKey(s.Key) == false)
                    ?? deferred.Select(k => pending.GetValueOrDefault(k)).FirstOrDefault(s => s != null)
                    ?? pending.Values.First();
            if (seed == null) yield break;
            var related = new Dictionary<string, double>();
            void Boost(string key, double weight) => related[key] = related.GetValueOrDefault(key) + weight;
            foreach (var (_, to, kind) in edges[seed.Key])
                Boost(FormattableString.Invariant($"graph/{to}"), kind switch
                {
                    MemoryEdgeKinds.Precedes or MemoryEdgeKinds.Follows => 0.05,
                    MemoryEdgeKinds.PrecedesInThread or MemoryEdgeKinds.FollowsInThread => 2,
                    _ => 1,
                });
            if (index != null && snapshot.Selection.GraphEngine is { } engine)
            {
                // Probe only the lexical index. The owner's update candidates may invoke an embedder.
                var selection = snapshot.Selection;
                foreach (var match in await index.SeedAsync(engine, selection.TaskKey, selection.Scope, seed.Text, limit, ct))
                    if (match.Matched == true) Boost(FormattableString.Invariant($"graph/{match.Id}"), 1);
            }
            double Affinity(DreamSource s) => related.GetValueOrDefault(s.Key) +
                words[s.Key].Where(words[seed.Key].Contains).Sum(w => 1d / frequency[w]) +
                (seed.Sequence != null && s.Sequence != null ? 0.1 / (1 + Math.Abs(seed.Sequence.Value - s.Sequence.Value)) : 0);

            var window = new List<DreamSource>();
            var remaining = capacity;
            bool Add(DreamSource source)
            {
                var bytes = RowSize(source);
                if (window.Count == limit || bytes > remaining) return false;
                remaining -= bytes + 1;
                window.Add(source);
                return true;
            }
            var parents = new List<DreamSource>();
            Add(seed);
            pending.Remove(seed.Key);
            foreach (var parent in previous.Values.Where(p => p.Evidence.Any(e => e.Quote.Length > 0))
                .OrderByDescending(c => Words(c.Text).Count(words[seed.Key].Contains))
                .Where(c => !close || Words(c.Text).Any(words[seed.Key].Contains)).Take(close ? Nearest : int.MaxValue))
            {
                if (touch && reopened.Contains(parent.Key)) continue;
                // Reopen the complete support together. A compacted parent has no surviving originals.
                var support = parent.Evidence.Where(e => e.Quote.Length > 0).Select(e => e.Key)
                    .Except(window.Select(s => s.Key)).ToArray();
                if (support.Any(k => !pending.ContainsKey(k))) continue;
                var page = Page(parent);
                var group = support.Select(k => pending[k]).Append(page).ToList();
                if (window.Count + group.Count > limit || group.Sum(s => RowSize(s) + 1) > remaining + 1) continue;
                foreach (var item in group) Add(item);
                foreach (var key in support) pending.Remove(key);
                parents.Add(page);
                reopened.Add(parent.Key);
            }
            if (close)
            {
                // Each new entry brings its nearest read neighbours; the next new entry is the one closest to the seed.
                for (var anchor = seed; ;)
                {
                    var near = await Near(anchor);
                    var brought = new HashSet<string> { anchor.Key };
                    foreach (var source in pending.Values.Where(s => !unread!.Contains(s.Key))
                        .Select(s => (Source: s, Score: Close(anchor, near, s))).Where(x => x.Score > 0)
                        .OrderByDescending(x => x.Score).Take(Nearest).Select(x => x.Source).ToArray())
                        if (Add(source))
                        {
                            pending.Remove(source.Key);
                            brought.Add(source.Key);
                        }
                    // An earlier dream on the same originals comes as its text alone, so it can be folded.
                    foreach (var parent in touch ? previous.Values.Where(p => !reopened.Contains(p.Key) &&
                        p.Evidence.Any(e => brought.Contains(e.Key))).Take(Nearest).ToArray() : [])
                    {
                        var page = Page(parent);
                        if (!Add(page)) continue;
                        reopened.Add(parent.Key);
                        parents.Add(page);
                    }
                    var next = pending.Values.Where(s => unread!.Contains(s.Key)).OrderByDescending(Affinity).FirstOrDefault();
                    if (next == null || !Add(next)) break;
                    pending.Remove(next.Key);
                    anchor = next;
                }
            }
            else
                foreach (var source in pending.Values.OrderByDescending(Affinity).ToArray())
                {
                    if (window.Count == limit) break;
                    if (Add(source)) pending.Remove(source.Key);
                }
            if (!window.Any(s => s.Text != seed.Text)) continue;
            var sorted = ordered.Where(window.Contains).Concat(parents).ToArray();
            var data = Data(sorted);
            calls++;
            yield return (sorted, data, null);
        }
    }

    private static int Size(string row) => Encoding.UTF8.GetByteCount(row);
    internal static HashSet<string> Words(string text) => Regex.Matches(text, @"[\p{L}\p{N}_]+")
        .Select(m => m.Value.ToUpperInvariant()).ToHashSet();
    // Symmetric: a link known from either end shows on both rows.
    private static Dictionary<string, HashSet<string>> Linked(DreamSnapshot snapshot, Func<DreamSource, IEnumerable<string>>? related)
    {
        var map = new Dictionary<string, HashSet<string>>();
        void Add(string a, string b)
        {
            if (a == b) return;
            (map.TryGetValue(a, out var x) ? x : map[a] = []).Add(b);
            (map.TryGetValue(b, out var y) ? y : map[b] = []).Add(a);
        }
        foreach (var l in snapshot.Links.Where(l => l.Kind != MemoryEdgeKinds.Resembles))
            Add(FormattableString.Invariant($"graph/{l.From}"), FormattableString.Invariant($"graph/{l.To}"));
        foreach (var c in snapshot.Active?.Outputs.Where(c => c.Kind == "link" && c.Evidence.Length == 2) ?? [])
            Add(c.Evidence[0].Key, c.Evidence[1].Key);
        if (related != null)
            foreach (var s in snapshot.Sources)
            foreach (var k in related(s)) Add(s.Key, k);
        return map;
    }

    private static string Date(DreamSource s) => s.CreatedAt.UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static JsonObject Compact(DreamSource s, int number, bool kind, bool date)
    {
        var row = new JsonObject { ["source"] = number };
        if (kind) row["kind"] = s.Kind;
        if (date) row["date"] = Date(s);
        row["text"] = s.Text;
        return row;
    }

    private static string Row(DreamSource s, int number) => JsonSerializer.Serialize(new
    {
        source = number, kind = s.Kind, createdAt = s.CreatedAt, sequence = s.Sequence, revision = s.Revision,
        grade = s.Grade.ToString(), text = s.Text,
    });
}
