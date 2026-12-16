using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Lyntai.Inference;
using Lyntai.Memory;
using Lyntai.Memory.Engines;
using Lyntai.Memory.Linking;
using Lyntai.Storage.InMemory;

namespace Lyntai.Dreaming;

/// <summary>One host-authorized selection. The thread, when supplied, is a separate grant to read its events.</summary>
public sealed record DreamScope(string TaskKey, string Scope, string? ThreadId = null, string? GraphEngine = null,
    bool IncludeLog = false);

/// <summary>Limit each prompt by record count and UTF-8 bytes (messages and schema), each answer by
/// requested tokens and the pass by named-client calls. Null uses 12 records or 1536 tokens.
/// The host's route and provider determine retries and billing.</summary>
public sealed record DreamOptions(string ClientName, int? WindowSize = null, int? MaxTokens = null,
    int MaxPromptBytes = 32768, int MaxCalls = 8);

public sealed record DreamSource(string Key, string Kind, string Text, DateTimeOffset CreatedAt, long? Revision,
    MemoryGrade Grade, long? Sequence = null);

public sealed record DreamEvidence(string Key, string Quote);

/// <summary>CallIndex names the proposing window in the generation's Calls. Null denotes an exact merge.</summary>
public sealed record DreamChange(string Kind, string Text, string Reason, ImmutableArray<DreamEvidence> Evidence,
    int? CallIndex = null);

/// <summary>A readable response may still have rejected candidates. Older records lack a status.</summary>
public enum DreamCallStatus { Unknown, Readable, InvalidResponse, Failed }

/// <summary>One model window. Provider and model name the observed attempt matching the returned verdict.</summary>
public sealed record DreamCall(string Client, string? Provider, string? Model, TextUsage? Usage, string? Issue,
    DreamCallStatus Status = DreamCallStatus.Unknown, int Rejected = 0);

public sealed record DreamGeneration(Guid Id, DateTimeOffset ProposedAt, ImmutableDictionary<string, string> Inputs,
    ImmutableArray<DreamChange> Changes, ImmutableArray<DreamCall> Calls)
{
    /// <summary>Sources omitted from model windows because of size, insufficient distinct evidence or call limits.</summary>
    public int SkippedSources { get; init; }

    /// <summary>Distinct observed provider/model pairs. A cache hit or a refusal before routing names no provider.</summary>
    [JsonIgnore]
    public ImmutableArray<string> Tiers => Calls.IsEmpty ? ["model-free"] :
        [.. Calls.Select(c => c.Provider is null ? "unobserved" : $"{c.Provider}/{c.Model ?? "(default)"}").Distinct()];
}

/// <summary>Only a proposal returned by this journal can be applied. Its before and after values are immutable.</summary>
public sealed class DreamPlan
{
    internal DreamPlan(DreamSnapshot before, DreamGeneration after) => (Before, After) = (before, after);
    public DreamSnapshot Before { get; }
    public DreamGeneration After { get; }
}

public sealed record DreamEntry(string Text, MemoryGrade Grade, ImmutableArray<string> Sources, DreamChange? Change);

/// <summary>A point-in-time reading. Reopen after a source edit or withdrawal.</summary>
public sealed class DreamSnapshot
{
    private readonly IReadOnlyList<GraphLink> _links;

    internal DreamSnapshot(long book, DreamState state, ImmutableArray<DreamSource> sources, IReadOnlyList<GraphLink> links)
    {
        Book = book;
        _links = links;
        State = state;
        Sources = sources;
        Fingerprints = sources.ToImmutableDictionary(s => s.Key, s => MemoryContentKey.Of(JsonSerializer.Serialize(s)));
        History = [.. state.History.Where(g =>
        {
            if (g.Inputs.Any(p => !Fingerprints.Contains(p))) return false;
            // A later original with the same content would silently absorb a derived node on graph insertion.
            var derived = g.Changes.Select(c => c.Text).ToHashSet();
            return !sources.Any(s => !g.Inputs.ContainsKey(s.Key) && derived.Contains(s.Text));
        })];
        Entries = [.. Project()];
    }

    internal DreamState State { get; }
    internal ImmutableDictionary<string, string> Fingerprints { get; }
    public long Book { get; }
    public long Revision => State.Revision;
    public DreamScope Selection => State.Selection;
    public ImmutableArray<DreamSource> Sources { get; }
    /// <summary>The stored head, even when its evidence no longer permits showing its contents.</summary>
    public Guid? HeadId => State.History.LastOrDefault()?.Id;
    public bool Stale => HeadId != History.LastOrDefault()?.Id;
    /// <summary>Only generations still supported by the selected originals, oldest first.</summary>
    public ImmutableArray<DreamGeneration> History { get; }
    public DreamGeneration? Active => Stale ? null : History.LastOrDefault();
    public ImmutableArray<DreamEntry> Entries { get; }

    private IEnumerable<DreamEntry> Project()
    {
        var changes = Active?.Changes ?? [];
        var merges = changes.Where(c => c.Kind == "merge")
            .SelectMany(c => c.Evidence.Select(e => (e.Key, Change: c))).ToDictionary(p => p.Key, p => p.Change);
        foreach (var source in Sources)
        {
            if (!merges.TryGetValue(source.Key, out var merge))
                yield return new(source.Text, source.Grade, [source.Key], null);
            else if (merge.Evidence[0].Key == source.Key)
                yield return new(merge.Text, source.Grade, [.. merge.Evidence.Select(e => e.Key)], merge);
        }
        foreach (var change in changes.Where(c => c.Kind != "merge"))
            yield return new(change.Text, MemoryGrade.Associative, [.. change.Evidence.Select(e => e.Key)], change);
    }

    // Model output order says nothing about which event followed which. Merges occupy a source's place.
    private sealed class SourceSequence : IMemoryLinkingPolicy
    {
        private readonly SequenceLinkingPolicy _sequence = new();
        public IReadOnlyCollection<string> EdgeKinds => _sequence.EdgeKinds;

        public ValueTask<IReadOnlyList<MemoryLink>> LinksAsync(MemoryLinkingContext context, CancellationToken ct) =>
            context.Write.Metadata?.GetValueOrDefault("dream.kind") is "rule" or "topic"
                ? ValueTask.FromResult<IReadOnlyList<MemoryLink>>([])
                : _sequence.LinksAsync(context, ct);
    }

    /// <summary>Build an isolated graph for recall and walks. A merge stands for each of its sources.
    /// The returned graph is disposable working state. Its writes never reach the journal or owner.</summary>
    public async Task<GraphMemoryEngine> BuildAsync(CancellationToken ct = default)
    {
        var store = new InMemoryMemoryGraphStore();
        var graph = new GraphMemoryEngine($"dream-{Guid.NewGuid():N}", store,
            seams: new() { Linking = [new SourceSequence()] });
        var targets = new Dictionary<string, MemoryRef>();
        // Content is identity in the graph. Even before a dream, equal strings share one node and retain all their keys.
        foreach (var group in Entries.GroupBy(e => e.Text))
        {
            var entry = group.First();
            var keys = group.SelectMany(e => e.Sources).ToArray();
            var metadata = new Dictionary<string, string>
            {
                ["sources"] = JsonSerializer.Serialize(keys),
                ["dream.projection"] = graph.Name,
            };
            if (entry.Change is { } change)
            {
                metadata["dream.id"] = Active!.Id.ToString();
                metadata["dream.kind"] = change.Kind;
                metadata["dream.reason"] = change.Reason;
            }
            var derived = entry.Change is { Kind: "rule" or "topic" };
            var edge = entry.Change?.Kind == "rule" ? "learns-from" : "groups";
            var grade = group.Any(e => e.Grade == MemoryGrade.Authoritative)
                ? MemoryGrade.Authoritative : MemoryGrade.Associative;
            var write = new MemoryWrite(Selection.TaskKey, Selection.Scope, entry.Text, Grade: grade, Metadata: metadata)
            {
                Links = derived ? [.. keys.Select(k => new MemoryDeclaredLink(targets[k], edge)).Distinct()] : null,
            };
            var stored = await graph.RememberAsync(write, ct);
            if (!derived)
                foreach (var key in keys) targets.Add(key, stored.Reference);
        }
        // An export can include edges to another scope. Only endpoints present in this reading travel.
        var links = new List<GraphLink>();
        foreach (var link in _links)
        {
            if (targets.TryGetValue($"graph/{link.From.ToString(CultureInfo.InvariantCulture)}", out var from) &&
                targets.TryGetValue($"graph/{link.To.ToString(CultureInfo.InvariantCulture)}", out var to) && from != to)
                links.Add(link with
                {
                    From = long.Parse(from.Id, CultureInfo.InvariantCulture),
                    To = long.Parse(to.Id, CultureInfo.InvariantCulture),
                });
        }
        await store.ImportLinksAsync(graph.Name, links, ct);
        return graph;
    }
}

internal sealed record DreamState(Guid Journal, DreamScope Selection, long Revision, ImmutableArray<DreamGeneration> History);
