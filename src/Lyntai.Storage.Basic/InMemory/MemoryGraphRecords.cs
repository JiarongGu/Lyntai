using Lyntai.Memory;

namespace Lyntai.Storage.InMemory;

/// <summary>A memory's identity and text — what a person reads, and all a file store writes to the memory's
/// own file. Nothing here changes on a recall. Its valid time is here too: a claim about the world a person
/// may read or correct, changed only by a write, a supersession or an end, never by a recall. `Revision` moves with every such change.</summary>
internal sealed record GraphNodeRecord(
    long Id, string Engine, string TaskKey, string Scope, string Headline, string Content,
    MemoryGrade Grade, DateTimeOffset CreatedAt, IReadOnlyDictionary<string, string>? Metadata,
    DateTimeOffset? ValidFrom = null, DateTimeOffset? ValidTo = null, long? SupersededBy = null,
    DateTimeOffset? SupersededAt = null, string? EndedReason = null, long Revision = 0,
    string? Recheck = null, DateTimeOffset? ConfirmedAt = null);

/// <summary>A memory's decay bookkeeping — what the engine's arithmetic reads and writes, and what a file store
/// journals. <c>LastRecalledPosition</c> is the <c>Advance</c>-driven mark; the three <c>Encoding*</c> stamps are
/// the policy-independent primitives beside it (design §5.7).</summary>
internal sealed record GraphNodeState(
    int RecallCount, double Stability, double LastRecalledPosition, MemorySignals Signals,
    long EncodingOrdinal, long EncodingChars, DateTimeOffset EncodingAt,
    long ProvenanceRetrievability, long ProvenanceSalience, double Difficulty);

/// <summary>One stored memory: its record and its state.</summary>
internal sealed record GraphRow(GraphNodeRecord Record, GraphNodeState State)
{
    public long Id => Record.Id;
}

/// <summary>A directed edge's identity; an untyped association has the empty <see cref="Kind"/>.</summary>
internal readonly record struct GraphEdgeKey(long From, long To, string Kind);

/// <summary>An edge's RAW weight, which only grows, and the four marks of when it was last strengthened.</summary>
internal readonly record struct GraphEdgeState(double Weight, double Position, long Ordinal, long Chars, DateTimeOffset At,
    bool Connects = true);

/// <summary>One engine's position on every scale: the <c>Advance</c>-driven one and the three primitives that
/// advance unconditionally. Frozen between writes — a recall moves none of them.</summary>
internal readonly record struct GraphTotals(double Position, long Ordinal, long Chars, DateTimeOffset EncodedAt);

/// <summary>What one mutation WILL do, computed without doing it — so a durable store can write it first.
/// Every entry is a full resulting state, never a delta.</summary>
internal sealed class GraphChange
{
    public List<(string Engine, GraphTotals Totals)> Totals { get; } = [];

    /// <summary>Each memory written: its prior row (null when new) and its row after.</summary>
    public List<(GraphRow? Before, GraphRow After)> Nodes { get; } = [];

    public List<(GraphEdgeKey Key, GraphEdgeState Edge)> Edges { get; } = [];

    /// <summary>Edges removed by kind (<see cref="IMemoryGraphStore.RemoveEdgesAsync"/>); applied after <see cref="Edges"/>.</summary>
    public List<GraphEdgeKey> RemovedEdges { get; } = [];

    /// <summary>A memory's subjects as one engine recorded them; an empty list clears them.</summary>
    public List<(string Engine, long NodeId, IReadOnlyList<string> Subjects)> Subjects { get; } = [];

    public List<long> Removed { get; } = [];

    public List<MemoryReview> Reviews { get; } = [];

    public List<long> TrimmedReviews { get; } = [];

    public List<(string Engine, long Count)> ReviewCounters { get; } = [];

    /// <summary>Receipts a keyed call leaves, in the change that is the call's effect.</summary>
    public List<(string Engine, GraphReceipt Receipt)> Receipts { get; } = [];

    /// <summary>Receipts a keyed write found expired and purges, by (engine, task, key).</summary>
    public List<(string Engine, string TaskKey, string Key)> PurgedReceipts { get; } = [];
}
