using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Lyntai.Inference;
using Lyntai.Memory;
using Lyntai.Memory.Engines;
using Lyntai.Memory.Linking;
using Lyntai.Memory.Ranking;
using Lyntai.Memory.Traversal;
using Lyntai.Storage.InMemory;

namespace Lyntai.Dreaming;

/// <summary>One host-authorized selection. The thread, when supplied, is a separate grant to read its events.</summary>
public sealed record DreamScope(string TaskKey, string Scope, string? ThreadId = null, string? GraphEngine = null,
    bool IncludeLog = false);

/// <summary>Limit each prompt by record count and UTF-8 bytes (messages and schema), each answer by
/// requested tokens and the pass by named-client calls. Null uses 12 records or 1536 tokens.
/// The host's route and provider determine retries and billing.</summary>
public sealed record DreamOptions(string ClientName, int? WindowSize = null, int? MaxTokens = null,
    int MaxPromptBytes = 32768, int MaxCalls = 8, bool DeleteOriginals = false)
{
    /// <summary>Recipe variants, alone or together. The default is <see cref="DreamRecipe.Incremental"/>.</summary>
    public DreamRecipe Recipe { get; init; } = DreamRecipe.Incremental;

    /// <summary>How hard the separate check is on each proposal. The default is Soft.</summary>
    public DreamCheck Check { get; init; } = DreamCheck.Soft;
}

/// <summary>How hard the separate check judges a proposal against its sources.</summary>
public enum DreamCheck
{
    /// <summary>Every claim is audited in detail, and a merge must keep every original it folds.</summary>
    Hard = 0,
    /// <summary>Only a contradiction or a misattribution rejects. A summary may leave details out unless it deletes
    /// the originals it folds. An unsupported statement becomes an intuition.</summary>
    Soft = 1,
    /// <summary>No separate check.</summary>
    Off = 2,
}

/// <summary>Switches a host turns on to measure a recipe variant against the checked default.</summary>
[Flags]
public enum DreamRecipe
{
    /// <summary>Full rows, and a separate check of every rule, topic and merge.</summary>
    Checked = 0,
    /// <summary>Rows carry only number, kind, date and text, unescaped. A field every row of a window shares is stated once.</summary>
    CompactRows = 1,
    /// <summary>Only a fold is checked separately. The model marks its own unsupported entries and links as hunches,
    /// which become intuitions.</summary>
    SelfMarked = 2,
    /// <summary>With CompactRows, a row lists the window rows already linked to it: graph links, the active
    /// generation's links and the host's own relations (DreamSourcePolicy.Related).</summary>
    LinkedRows = 4,
    /// <summary>A link must state the use it enables for an agent, and the instruction carries invented examples.</summary>
    LinkUse = 8,
    /// <summary>Seed windows only with sources the active generation has not read, changed or deferred; each still
    /// gathers its nearest neighbours and the dreams it touches. The rest keep the active generation.</summary>
    Increment = 16,
    /// <summary>With Increment, each new entry brings only its three nearest read neighbours and a window reopens
    /// at most three earlier dreams that share its seed's words, so one window holds many new entries.</summary>
    NearestOnly = 32,
    /// <summary>Review an earlier intuition only beside a new entry that touches it: one this window's dream cites
    /// with it or its sources, or one sharing a word that few rows of the window share. Only those entries are sent,
    /// and a window with none makes no review call.</summary>
    TouchedReview = 64,
    /// <summary>An entry that cites earlier dreams replaces them, so a dream folds what it reopens instead of
    /// adding beside it. The originals stay.</summary>
    Consolidate = 128,
    /// <summary>With NearestOnly, each new entry also reopens up to three earlier dreams that cite it or its nearest
    /// neighbours, as their text alone; the check reads such a dream in place of the originals left out.</summary>
    ReopenTouched = 256,
    /// <summary>The cost variant: compact rows, self-marked entries.</summary>
    Cost = CompactRows | SelfMarked,
    /// <summary>The understanding variant: Cost with linked rows and the link contract.</summary>
    Understanding = Cost | LinkedRows | LinkUse,
    /// <summary>The default: compact linked rows with the link contract, dreaming each increment beside its
    /// nearest neighbours, so a dream's cost follows what was added rather than the size of the memory.</summary>
    Incremental = CompactRows | LinkedRows | LinkUse | Increment | NearestOnly,
}

public sealed record DreamSource(string Key, string Kind, string Text, DateTimeOffset CreatedAt, long? Revision,
    MemoryGrade Grade, long? Sequence = null);

public sealed record DreamEvidence(string Key, string Quote, DateTimeOffset? CreatedAt = null, long? Revision = null);

/// <summary>CallIndex names the proposing window in the generation's Calls. Null denotes an exact merge.</summary>
public sealed record DreamChange(string Kind, string Text, string Reason, ImmutableArray<DreamEvidence> Evidence,
    int? CallIndex = null)
{
    [JsonIgnore] public string Key => "dream/" + MemoryContentKey.Of(Text);
    public ImmutableArray<string> Parents { get; init; } = [];
    public ImmutableDictionary<string, DateTimeOffset> ParentDates { get; init; } = ImmutableDictionary<string, DateTimeOffset>.Empty;
    public DateTimeOffset? OriginDate { get; init; }
    /// <summary>The UTC proposal time for an intuition. Null for entries without that mark.</summary>
    public DateTimeOffset? IntuitionAt { get; init; }
    internal string DisplayText => IntuitionAt.HasValue ? "[intuition] " + Text : Text;
    public string? Revises { get; init; }
    /// <summary>Earlier dreams this entry replaces without correcting them (DreamRecipe.Consolidate).</summary>
    public ImmutableArray<string> Absorbs { get; init; } = [];
    public string? Rebuilds { get; init; }
    public DreamFeedback? Feedback { get; init; }
    public bool Promote { get; init; }
    public bool Accepted { get; init; }
    public Guid? Origin { get; init; }
    public MemoryRelation? Relation { get; init; }
}

/// <summary>A readable response may still have rejected candidates. Older records lack a status.</summary>
public enum DreamCallStatus { Unknown, Readable, InvalidResponse, Failed }

/// <summary>One model window. Provider and model name the observed attempt matching the returned verdict.</summary>
public sealed record DreamCall(string Client, string? Provider, string? Model, TextUsage? Usage, string? Issue,
    DreamCallStatus Status = DreamCallStatus.Unknown, int Rejected = 0)
{
    public bool Checking { get; init; }
}

public sealed record DreamGeneration(Guid Id, DateTimeOffset ProposedAt, ImmutableDictionary<string, string> Inputs,
    ImmutableArray<DreamChange> Changes, ImmutableArray<DreamCall> Calls)
{
    /// <summary>Sources omitted from model windows because of size, insufficient distinct evidence or call limits.</summary>
    public int SkippedSources { get; init; }
    public ImmutableArray<string> Deferred { get; init; } = [];
    public bool DeleteOriginals { get; init; }
    public ImmutableArray<DreamChange> Retained { get; init; } = [];
    public ImmutableArray<DreamRebuild> Rebuilds { get; init; } = [];
    [JsonIgnore] public IEnumerable<DreamChange> Outputs => Retained.Concat(Changes.Where(c => c.Feedback is null));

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

    /// <summary>Mark a reviewed direct link as a dispute or amendment from its first citation to its second.
    /// Both sources stay current. The assertion exists only in the projection.</summary>
    public DreamPlan WithRelation(int index, MemoryRelation relation)
    {
        var change = After.Changes[index];
        if (change.Kind != "link" || !Enum.IsDefined(relation)) throw new ArgumentException("Expected a direct link and a known relation.");
        return new(Before, After with { Changes = After.Changes.SetItem(index, change with { Relation = relation }) });
    }

    /// <summary>Approve a subset by zero-based proposal index. Only proposed short rules may enter context.</summary>
    public DreamPlan Select(IEnumerable<int> approve, IEnumerable<int>? promote = null)
    {
        var keep = approve.ToHashSet();
        var accept = promote?.ToHashSet() ?? [];
        if (keep.Any(i => i < 0 || i >= After.Changes.Length) || !accept.IsSubsetOf(keep) ||
            accept.Any(i => !After.Changes[i].Promote)) throw new ArgumentException("Invalid dream selection.");
        var selected = After.Changes.Select((c, i) => c with { Accepted = accept.Contains(i) })
            .Where((_, i) => keep.Contains(i)).ToImmutableArray();
        return new(Before, After with { Changes = selected });
    }
}

public sealed record DreamEntry(string Text, MemoryGrade Grade, ImmutableArray<string> Sources, DreamChange? Change);

public enum DreamReading { Originals, Refinements, Links, Both }

/// <summary>A point-in-time reading. Reopen after a source edit or withdrawal.</summary>
public sealed partial class DreamSnapshot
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
            var cited = g.Retained.Concat(g.Changes).SelectMany(c => c.Evidence).Where(e => e.Quote.Length > 0).Select(e => e.Key);
            if (cited.Any(k => !Fingerprints.TryGetValue(k, out var hash) || hash != g.Inputs.GetValueOrDefault(k))) return false;
            // A later original with the same content would silently absorb a derived node on graph insertion.
            var derived = g.Outputs.Where(c => c.Kind != "link").SelectMany(c => new[] { c.Text, c.DisplayText }).ToHashSet();
            return !sources.Any(s => derived.Contains(s.Text) && g.Inputs.GetValueOrDefault(s.Key) != Fingerprints[s.Key]);
        })];
        Entries = [.. Project()];
    }

    internal DreamState State { get; }
    internal IReadOnlyList<GraphLink> Links => _links;
    internal ImmutableDictionary<string, string> Fingerprints { get; }

    /// <summary>Sources the active generation has not read as they are now, or deferred. All of them without one.</summary>
    internal IEnumerable<string> Unread => Active is { } head
        ? Sources.Where(s => head.Inputs.GetValueOrDefault(s.Key) != Fingerprints[s.Key] || head.Deferred.Contains(s.Key)).Select(s => s.Key)
        : Sources.Select(s => s.Key);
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
    public ImmutableArray<string> Context => [.. (Active?.Outputs ?? []).Where(c => c.Accepted).Select(c => c.DisplayText)];
    public ImmutableArray<DreamEntry> Entries { get; }

    private IEnumerable<DreamEntry> Project()
    {
        foreach (var source in Sources)
            yield return new(source.Text, source.Grade, [source.Key], null);
        foreach (var change in Active?.Outputs ?? [])
            if (change.Kind != "link" && !Sources.Any(s => s.Text == change.Text))
                yield return new(change.DisplayText, MemoryGrade.Associative, [.. change.Evidence.Select(e => e.Key)], change);
    }

    // Model output order says nothing about which event followed which.
    private sealed class SourceSequence : IMemoryLinkingPolicy
    {
        private readonly SequenceLinkingPolicy _sequence = new();
        public IReadOnlyCollection<string> EdgeKinds => _sequence.EdgeKinds;

        public ValueTask<IReadOnlyList<MemoryLink>> LinksAsync(MemoryLinkingContext context, CancellationToken ct) =>
            context.Write.Metadata?.ContainsKey("dream.kind") == true
                ? ValueTask.FromResult<IReadOnlyList<MemoryLink>>([])
                : _sequence.LinksAsync(context, ct);
    }

    public Task<DreamGraph> BuildAsync(CancellationToken ct = default) => BuildAsync(DreamReading.Both, ct: ct);

    /// <summary>Build a new graph in a separate partition. The host owns its disposal and withdrawal.</summary>
    public async Task<DreamGraph> BuildAsync(DreamReading reading, IPortableMemoryGraphStore? store = null,
        CancellationToken ct = default)
    {
        store ??= new InMemoryMemoryGraphStore();
        var prefer = new Dictionary<long, List<long>>();
        // The links contribute to rank. Open them explicitly so associations keep a separate allowance.
        var hidden = new[] { "dream.reminds-of", "dream.learns-from", "dream.groups", "dream.builds-on", "dream.refined-by" };
        var graph = new GraphMemoryEngine($"dream-{Guid.NewGuid():N}", store,
            seams: new()
            {
                Linking = [new SourceSequence()],
                Traversal = new KindWeightedTraversal(hidden.Concat(MemoryEdgeKinds.Adjacency).ToDictionary(k => k, _ => 0d), capTotal: true),
                Ranking = new RefinementRanking(prefer, new()),
                NamedRankingPolicies = new Dictionary<string, IMemoryRankingPolicy>
                {
                    [MemoryLenses.Lookup] = new RefinementRanking(prefer,
                        new(new() { RetrievabilityWeight = 0, HopWeight = 0 })),
                },
                Lenses = new Dictionary<string, MemoryLens>
                {
                    [DreamGraph.OpenLens] = new()
                    {
                        Traversal = new KindWeightedTraversal(hidden.Append(MemoryEdgeKinds.Resembles).ToDictionary(k => k, _ => 0d)),
                        Learning = new MemoryLearning(MemoryReinforcementActs.Expansion),
                    },
                },
            });
        var refinements = reading is DreamReading.Both or DreamReading.Refinements;
        var associations = reading is DreamReading.Both or DreamReading.Links;
        var targets = new Dictionary<string, MemoryRef>();
        // Content is identity in the graph. Even before a dream, equal strings share one node and retain all their keys.
        foreach (var group in Entries.Where(e => refinements || e.Change == null).GroupBy(e => e.Text))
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
                metadata["dream.key"] = change.Key;
                metadata["dream.reason"] = change.Reason;
                if (change.IntuitionAt is { } date) metadata["dream.intuitionAt"] = date.ToString("O", CultureInfo.InvariantCulture);
                metadata["dream.parents"] = JsonSerializer.Serialize(change.Parents);
                metadata["dream.parentDates"] = JsonSerializer.Serialize(change.ParentDates);
                metadata["dream.evidence"] = JsonSerializer.Serialize(change.Evidence.Select(e => new { e.Key, e.CreatedAt, e.Revision }));
            }
            var grade = group.Any(e => e.Grade == MemoryGrade.Authoritative)
                ? MemoryGrade.Authoritative : MemoryGrade.Associative;
            var write = new MemoryWrite(Selection.TaskKey, Selection.Scope, entry.Text, Grade: grade, Metadata: metadata);
            var stored = await graph.RememberAsync(write, ct);
            if (entry.Change is null)
                foreach (var key in keys) targets.Add(key, stored.Reference);
            else targets.Add(entry.Change.Key, stored.Reference);
        }
        // An export can include edges to another scope. Only endpoints present in this reading travel.
        var links = new List<GraphLink>();
        var additions = new List<DreamEdge>();
        void Connect(string from, string to, string forward, string reverse, MemoryRelation? relation = null, string? text = null)
        {
            if (!targets.TryGetValue(from, out var a) || !targets.TryGetValue(to, out var b) || a == b) return;
            var x = long.Parse(a.Id, CultureInfo.InvariantCulture);
            var y = long.Parse(b.Id, CultureInfo.InvariantCulture);
            if (forward != "reminds-of")
            {
                if (!prefer.TryGetValue(y, out var ahead)) prefer[y] = ahead = [];
                ahead.Add(x);
            }
            if (associations || forward is "learns-from" or "groups")
                additions.Add(new(a, b, forward, relation == null ? null : new(relation.Value, b, true), text));
            if (!associations) return;
            additions.Add(new(b, a, reverse, relation == null ? null : new(relation.Value, a, false), text));
            links.Add(new(x, y, "dream." + forward, 1, 0, 0, 0, 0));
            links.Add(new(y, x, "dream." + reverse, 1, 0, 0, 0, 0));
        }
        foreach (var output in Active?.Outputs ?? [])
        {
            if (output.Kind == "link")
            {
                if (associations)
                    Connect(output.Evidence[0].Key, output.Evidence[1].Key, "reminds-of", "reminds-of", output.Relation,
                        output.DisplayText);
                continue;
            }
            foreach (var source in output.Evidence)
                Connect(output.Key, source.Key, output.Kind == "rule" ? "learns-from" : "groups", "refined-by");
            foreach (var parent in output.Parents)
                Connect(output.Key, parent, "builds-on", "refined-by");
        }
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
        return new(graph, additions.ToLookup(edge => edge.From));
    }

    private sealed class RefinementRanking(Dictionary<long, List<long>> prefer, ReciprocalRankFusionPolicy basis)
        : IMemoryRankingPolicy
    {
        public IReadOnlyList<RankedMemory> Rank(IReadOnlyList<MemoryCandidate> candidates, in MemoryRankingContext context)
        {
            var page = basis.Rank(candidates, context);
            var pending = page.ToDictionary(r => r.Candidate.Node.Id);
            var result = new List<RankedMemory>();
            // Move only candidates that matched. Preserve the score at each rank and emit each hit once.
            void Emit(long id)
            {
                if (!pending.Remove(id, out var item)) return;
                if (prefer.TryGetValue(id, out var ahead))
                    foreach (var next in ahead) Emit(next);
                result.Add(item with { Score = page[result.Count].Score });
            }
            foreach (var hit in page) Emit(hit.Candidate.Node.Id);
            return result;
        }
    }
}

internal sealed record DreamState(Guid Journal, DreamScope Selection, long Revision, ImmutableArray<DreamGeneration> History)
{
    public ImmutableDictionary<string, string>? Pending { get; init; }
}
