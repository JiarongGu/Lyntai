using Lyntai.Memory;

namespace Lyntai.Storage.InMemory;

/// <summary>
/// The in-process memory graph BOTH in-process stores run, so their semantics are one copy
/// (<c>docs/DECISIONS.md</c> D174). Every mutation is a <c>Plan*</c> that computes a <see cref="GraphChange"/>
/// without mutating, then <see cref="Apply"/>: the in-memory store applies at once, and the file store writes
/// the change to disk first. Not thread-safe — each store holds its own lock around every call.
/// </summary>
internal sealed class MemoryGraphState(Func<DateTimeOffset> clock)
{
    private readonly Dictionary<long, GraphRow> _nodes = [];
    private readonly Dictionary<(string Engine, string TaskKey, string Scope, string Content), long> _identity = [];
    private readonly Dictionary<long, Dictionary<(long To, string Kind), GraphEdgeState>> _out = [];
    private readonly Dictionary<long, HashSet<long>> _in = [];
    // node → recording engine → subjects; a subject steers linking and seeding, never content recall
    private readonly Dictionary<long, Dictionary<string, IReadOnlyList<string>>> _subjects = [];
    private readonly Dictionary<string, GraphTotals> _totals = new(StringComparer.Ordinal);
    private readonly Dictionary<long, MemoryReview> _reviews = [];
    // MemoryReviewLogPacing's per-engine counters: in-process only, so a restart resets them (a SOFT cap)
    private readonly Dictionary<string, long> _reviewCounters = new(StringComparer.Ordinal);
    // a keyed call's answer, by (engine, task, key); expiry is judged by the caller's clock, never here, nor on a restore
    private readonly Dictionary<(string Engine, string TaskKey, string Key), GraphReceipt> _receipts = [];
    private long _nextId = 1;
    private long _nextReview = 1;

    public long NextId => _nextId;

    public long NextReviewId => _nextReview;

    public GraphTotals Totals(string engine) => _totals.GetValueOrDefault(engine);

    public GraphRow? Row(long id) => _nodes.GetValueOrDefault(id);

    public IEnumerable<GraphRow> Rows => _nodes.Values;

    public IEnumerable<(GraphEdgeKey Key, GraphEdgeState Edge)> EdgesFrom(long id) =>
        _out.TryGetValue(id, out var outs) ? outs.Select(e => (new GraphEdgeKey(id, e.Key.To, e.Key.Kind), e.Value)) : [];

    public IEnumerable<(string Engine, long NodeId, IReadOnlyList<string> Subjects)> SubjectSets =>
        _subjects.SelectMany(n => n.Value.Select(e => (e.Key, n.Key, e.Value)));

    public IEnumerable<MemoryReview> ReviewsOf(string engine) =>
        _reviews.Values.Where(r => r.Engine == engine).OrderBy(r => r.Id);

    /// <summary>Never hand out an id at or below these — ids are never reused, even after a delete.</summary>
    public void Reserve(long nodeHighWater, long reviewHighWater)
    {
        _nextId = Math.Max(_nextId, nodeHighWater + 1);
        _nextReview = Math.Max(_nextReview, reviewHighWater + 1);
    }

    /// <summary>Whether two versions of one memory read the same — metadata compared by content.</summary>
    public static bool SameRecord(GraphNodeRecord a, GraphNodeRecord b) =>
        a with { Metadata = null } == b with { Metadata = null } && SameMetadata(a.Metadata, b.Metadata);

    /// <summary>The store's own read-only copy of a caller's bag: one it wrote, imported or read back can never change stored
    /// memory outside the lock, nor leave the file store's copy on disk behind this one.</summary>
    public static IReadOnlyDictionary<string, string>? Own(IReadOnlyDictionary<string, string>? metadata) =>
        metadata is null ? null : new Dictionary<string, string>(metadata, StringComparer.Ordinal).AsReadOnly();

    /// <summary>The bag without its non-finite members, as the SQL stores keep it (<see cref="MemorySignalsJson.Serialize"/>
    /// skips them): every backend stores the same signals.</summary>
    public static MemorySignals Finite(MemorySignals signals) =>
        signals.Values.Values.All(double.IsFinite) ? signals
            : MemorySignals.From(signals.Values.Where(p => double.IsFinite(p.Value)));

    /// <summary>How far a write moves the position: its advance, where that is a finite number above zero, else nowhere — one
    /// <c>NaN</c> or infinity would make every age it measures non-finite for good.</summary>
    public static double Advance(double advance) => double.IsFinite(advance) ? Math.Max(0, advance) : 0;

    private static readonly GraphEdgeWrite UnstatedLink = new(0, 0);
    private static readonly GraphTouch UnstatedTouch = new(0, 0);

    /// <summary>A link's weight where finite, else <see cref="GraphEdgeWrite.Weight"/>'s default, as the SQL stores read it
    /// (<c>docs/DECISIONS.md</c> D408).</summary>
    public static double FiniteWeight(double weight) => double.IsFinite(weight) ? weight : UnstatedLink.Weight;

    /// <summary>A difficulty where finite, else <see cref="GraphTouch.Difficulty"/>'s default, the neutral one (D408).</summary>
    public static double FiniteDifficulty(double difficulty) => double.IsFinite(difficulty) ? difficulty : UnstatedTouch.Difficulty;

    private static bool SameMetadata(IReadOnlyDictionary<string, string>? a, IReadOnlyDictionary<string, string>? b) =>
        (a is null || a.Count == 0) ? (b is null || b.Count == 0)
        : b is not null && a.Count == b.Count && a.All(p => b.TryGetValue(p.Key, out var v) && v == p.Value);

    // ---- receipts --------------------------------------------------------------------------------------

    public IEnumerable<(string Engine, GraphReceipt Receipt)> ReceiptsOf(string engine) =>
        _receipts.Where(r => r.Key.Engine == engine).Select(r => (r.Key.Engine, r.Value));

    /// <summary>The key's receipt, or null when there is none or it expired at <paramref name="now"/>.</summary>
    public GraphReceipt? LiveReceipt(string engine, string taskKey, string key, DateTimeOffset now) =>
        _receipts.TryGetValue((engine, taskKey, key), out var r) && r.ExpiresAt > now ? r : null;

    /// <summary>The receipt that already answers <paramref name="key"/>, if any. One that answers a different call refuses:
    /// a key names one call.</summary>
    /// <exception cref="MemoryKeyConflictException">The key answered another kind or other content.</exception>
    public GraphReceipt? Replay(string engine, GraphOperationKey key)
    {
        if (LiveReceipt(engine, key.TaskKey, key.Key, key.At) is not { } held) return null;
        if (held.Kind != key.Kind || !string.Equals(held.Fingerprint, key.Fingerprint, StringComparison.Ordinal))
            throw new MemoryKeyConflictException(key.Key, key.TaskKey, held.Kind);
        return held;
    }

    /// <summary>Plan the purge of the engine's expired receipts into <paramref name="change"/>: every keyed call does, so the
    /// library runs no timer.</summary>
    public void PlanPurge(string engine, DateTimeOffset now, GraphChange change)
    {
        foreach (var (k, r) in _receipts)
            if (k.Engine == engine && r.ExpiresAt <= now) change.PurgedReceipts.Add(k);
    }

    /// <summary>Plan the key's receipt into <paramref name="change"/>, returning it.</summary>
    public GraphReceipt Stamp(GraphChange change, string engine, GraphOperationKey key, long nodeId, long revision,
        MemoryOperationOutcome outcome)
    {
        var receipt = new GraphReceipt(key.Key, key.TaskKey, key.Kind, key.Fingerprint, nodeId, revision, outcome, key.At.ToUniversalTime(),
            key.ExpiresAt.ToUniversalTime());
        change.Receipts.Add((engine, receipt));
        return receipt;
    }

    // ---- planners: compute, never mutate ---------------------------------------------------------------

    public GraphChange PlanUpsert(GraphNodeWrite write)
    {
        var now = clock();
        // advance FIRST, so the new entry's age is zero against what it is stamped with. The three primitives
        // advance unconditionally — never from write.Advance, which is the age policy's business.
        var prior = Totals(write.Engine);
        var totals = new GraphTotals(prior.Position + Advance(write.Advance), prior.Ordinal + 1,
            prior.Chars + write.Content.Length, now);
        var change = new GraphChange();
        change.Totals.Add((write.Engine, totals));

        if (_identity.TryGetValue((write.Engine, write.TaskKey, write.Scope, write.Content), out var id))
        {
            var existing = _nodes[id];
            change.Nodes.Add((existing, Refresh(existing, write, totals)));
        }
        else
            change.Nodes.Add((null, new GraphRow(
                new GraphNodeRecord(_nextId, write.Engine, write.TaskKey, write.Scope, write.Headline, write.Content,
                    write.Grade, now, Own(write.Metadata),
                    ValidFrom: Utc(write.ValidFrom ?? write.ValidFromIfUnset), ValidTo: Utc(write.ValidTo),
                    Recheck: write.Recheck),
                new GraphNodeState(0, write.InitialStability, totals.Position, Finite(write.Signals), totals.Ordinal,
                    totals.Chars, totals.EncodedAt, write.ProvenanceRetrievability, write.ProvenanceSalience,
                    MemorySignals.Difficulty(write.Signals)))));
        return change;
    }

    // identical content REFRESHES, matching IMemoryStore and ISemanticMemory
    private static GraphRow Refresh(GraphRow existing, GraphNodeWrite write, GraphTotals totals)
    {
        var (record, state) = (existing.Record, existing.State);
        var opinion = MemorySignalsJson.Serialize(write.Signals) is not null;
        // an entry an end recorded keeps the interval it closed: a restated claim lands on it and never reopens it
        var ended = record.EndedReason is not null;
        var refreshed = record with
            {
                // only a CALLER-NAMED grade overwrites, or a re-remember silently demotes an authoritative fact
                Grade = write.GradeStated ? write.Grade : record.Grade,
                // an AUTHORED headline survives a refresh that does not restate it (D91)
                Headline = write.HeadlineStated ? write.Headline : record.Headline,
                // an ABSENT bag is "no opinion" and keeps what is stored; a supplied one replaces it, unless it is for a new entry only
                Metadata = write.KeepStoredMetadata || write.Metadata is null || write.Metadata.Count == 0 ? record.Metadata : Own(write.Metadata),
                // a STATED bound replaces and an unstated one keeps what is stored; the start a superseding write
                // stamps goes only where none is held, so repeating it moves nothing
                ValidFrom = ended ? record.ValidFrom : Utc(write.ValidFrom) ?? record.ValidFrom ?? Utc(write.ValidFromIfUnset),
                ValidTo = ended ? record.ValidTo : Utc(write.ValidTo) ?? record.ValidTo,
                // an ABSENT re-check keeps the stored one; the confirmation stamp is not a write's to move
                Recheck = write.Recheck ?? record.Recheck,
            };
        return new GraphRow(
            // a write that changes the entry advances its revision; one that changes nothing leaves it where it was
            SameRecord(record, refreshed) ? refreshed : refreshed with { Revision = record.Revision + 1 },
            state with
            {
                LastRecalledPosition = totals.Position,
                // a bag with no FINITE value is no opinion either — SQL stores it as NULL — so it keeps what is stored, and its attribution with it
                Signals = opinion ? Finite(write.Signals) : state.Signals,
                ProvenanceSalience = opinion ? write.ProvenanceSalience : state.ProvenanceSalience,
                // difficulty has a second writer (TouchAsync): only a bag that NAMES it overwrites
                Difficulty = write.Signals.Values.ContainsKey(MemorySignals.WellKnown.Difficulty)
                    ? MemorySignals.Difficulty(write.Signals)
                    : state.Difficulty,
                EncodingOrdinal = totals.Ordinal,
                EncodingChars = totals.Chars,
                EncodingAt = totals.EncodedAt,
            });
    }

    public GraphChange PlanTouch(string engine, IReadOnlyCollection<GraphTouch> touches)
    {
        var change = new GraphChange();
        // a touch stamps each node to where the engine already is, on every scale — it advances nothing
        var totals = Totals(engine);
        var planned = new Dictionary<long, int>(); // id → its slot in change.Nodes, so a repeat compounds
        foreach (var touch in touches)
        {
            var at = planned.TryGetValue(touch.Id, out var i) ? i : -1;
            var node = at >= 0 ? change.Nodes[at].After : _nodes.GetValueOrDefault(touch.Id);
            if (node is null || node.Record.Engine != engine || StatesEnd(node)) continue;   // a read of history keeps nothing alive
            var next = node with
            {
                State = node.State with
                {
                    LastRecalledPosition = totals.Position,
                    Stability = touch.Stability,
                    Difficulty = FiniteDifficulty(touch.Difficulty),
                    ProvenanceRetrievability = touch.ProvenanceRetrievability,
                    RecallCount = node.State.RecallCount + 1,
                    EncodingOrdinal = totals.Ordinal,
                    EncodingChars = totals.Chars,
                    EncodingAt = totals.EncodedAt,
                },
            };
            if (at >= 0) change.Nodes[at] = (change.Nodes[at].Before, next);
            else
            {
                planned[touch.Id] = change.Nodes.Count;
                change.Nodes.Add((_nodes[touch.Id], next));
            }
        }
        return change;
    }

    /// <summary>Strengthen edges; <paramref name="into"/> lets a write-back carry its touches and edges as one change.</summary>
    public GraphChange PlanLink(string engine, IReadOnlyList<GraphEdgeWrite> edges, GraphChange? into = null)
    {
        var change = into ?? new GraphChange();
        // one position snapshot for the whole batch: every edge in it was strengthened by the same event
        var totals = Totals(engine);
        var planned = new Dictionary<GraphEdgeKey, int>();
        foreach (var e in edges)
        {
            if (e.From == e.To) continue; // a self-edge is never useful and would skew Degree
            // an endpoint that no longer exists (deleted mid-write-back) is skipped — the SQL foreign key's rule
            if (!_nodes.ContainsKey(e.From) || !_nodes.ContainsKey(e.To)) continue;
            Strengthen(e.From, e.To, e);
            if (e.Symmetric) Strengthen(e.To, e.From, e);
        }
        return change;

        void Strengthen(long from, long to, GraphEdgeWrite e)
        {
            var key = new GraphEdgeKey(from, to, e.Kind ?? "");
            var at = planned.TryGetValue(key, out var i) ? i : -1;
            GraphEdgeState? stored = at >= 0 ? change.Edges[at].Edge
                : _out.TryGetValue(from, out var outs) && outs.TryGetValue((to, key.Kind), out var edge) ? edge : null;
            // a repeat adds the weight only when it accumulates; a first write is the weight either way
            var weight = stored is { } held ? (e.Accumulate ? held.Weight + FiniteWeight(e.Weight) : held.Weight) : FiniteWeight(e.Weight);
            // a null flag keeps what the stored edge says; a new edge written with null connects
            var connects = e.Connects ?? stored?.Connects ?? true;
            var next = new GraphEdgeState(weight, totals.Position, totals.Ordinal, totals.Chars, totals.EncodedAt, connects);
            if (at >= 0) change.Edges[at] = (key, next);
            else
            {
                planned[key] = change.Edges.Count;
                change.Edges.Add((key, next));
            }
        }
    }

    public GraphChange PlanSubjects(string engine, long nodeId, IReadOnlyCollection<string> subjects)
    {
        var change = new GraphChange();
        // REPLACE, never accumulate; MemorySubject.Canonicalize is the ONE normalization. A node this engine
        // does not hold only clears, as the SQL insert joins the node on its engine.
        change.Subjects.Add((engine, nodeId, Holds(engine, nodeId) ? MemorySubject.Canonicalize(subjects) : []));
        return change;
    }

    private bool Holds(string engine, long id) => _nodes.TryGetValue(id, out var n) && n.Record.Engine == engine;

    public GraphChange PlanReviews(string engine, IReadOnlyCollection<MemoryReviewWrite> reviews, int cap)
    {
        var change = new GraphChange();
        if (reviews.Count == 0) return change;
        var now = clock();
        var id = _nextReview;
        foreach (var r in reviews)
            change.Reviews.Add(new MemoryReview(id++, engine, r.NodeId, r.BatchId, now, r.PreAge, r.PreStability,
                FiniteDifficulty(r.PreDifficulty), r.PreStrength, r.PreStrengthAge, r.ReviewGrade, r.PostStability,
                FiniteDifficulty(r.PostDifficulty), r.ProvenanceRetrievability, r.Verified));

        // MemoryReviewLogPacing decides from the in-process counter alone, never a per-write DELETE
        var effectiveCap = Math.Max(0, cap);
        var before = _reviewCounters.GetValueOrDefault(engine);
        change.ReviewCounters.Add((engine, before + reviews.Count));
        if (MemoryReviewLogPacing.CrossesBoundary(before, reviews.Count, effectiveCap))
            change.TrimmedReviews.AddRange(ReviewsOf(engine).Concat(change.Reviews)
                .OrderByDescending(r => r.Id).Skip(effectiveCap).Select(r => r.Id));
        return change;
    }

    /// <summary>End entries by a successor, by <see cref="ITemporalMemoryGraphStore.SupersedeAsync"/>'s rule: only the
    /// four valid-time fields of the record change, so no decay state moves. <paramref name="written"/> counts the
    /// entries written.</summary>
    public GraphChange PlanSupersede(string engine, IReadOnlyList<GraphSupersession> supersessions, out int written)
    {
        var change = new GraphChange();
        var planned = new Dictionary<long, int>(); // id → its slot in change.Nodes, so a repeat sees the first
        written = 0;
        foreach (var s in supersessions)
        {
            var at = planned.TryGetValue(s.Superseded, out var i) ? i : -1;
            var row = at >= 0 ? change.Nodes[at].After : _nodes.GetValueOrDefault(s.Superseded);
            if (row is null || row.Record.Engine != engine) continue;
            var held = row.Record;
            // a DIFFERENT live successor is never overwritten: an entry has one, and the count tells the caller. One
            // that was removed counts as none, so the entry it ended can be superseded again
            if (held.SupersededBy is { } existing && s.By is { } by && existing != by && _nodes.ContainsKey(existing))
                continue;
            var next = row with
            {
                Record = held with
                {
                    SupersededBy = s.By ?? held.SupersededBy, SupersededAt = Utc(s.At), Revision = held.Revision + 1,
                },
            };
            if (at >= 0) change.Nodes[at] = (change.Nodes[at].Before, next);
            else
            {
                planned[s.Superseded] = change.Nodes.Count;
                change.Nodes.Add((_nodes[s.Superseded], next));
            }
            written++;
        }
        return change;
    }

    /// <summary>End one entry by <see cref="IEndableMemoryGraphStore.EndAsync"/>'s rule, in the order a SQL store's one
    /// statement decides it: missing, changed, already ended, refused, else ended. Only the end fields and the revision
    /// change, so no decay state moves.</summary>
    public GraphChange PlanEnd(string engine, GraphEnd end, out GraphEndResult result)
    {
        var change = new GraphChange();
        if (!_nodes.TryGetValue(end.Id, out var row) || row.Record.Engine != engine)
        {
            result = new GraphEndResult(GraphEndOutcome.Missing, null);
            return change;
        }
        var held = row.Record;
        if (end.ExpectedRevision is { } expected && expected != held.Revision)
            result = new GraphEndResult(GraphEndOutcome.Changed, held.Revision);
        else if (end.By is { } by && held.SupersededBy is { } existing && existing != by && _nodes.ContainsKey(existing))
            result = new GraphEndResult(GraphEndOutcome.Refused, held.Revision);
        else if (held.EndedReason is not null)
            result = new GraphEndResult(GraphEndOutcome.AlreadyEnded, held.Revision);
        else
        {
            var at = Utc(end.At);
            var next = held with
            {
                EndedReason = end.Reason,
                // with no successor the entry's own end becomes the EARLIER of what it held and this one
                ValidTo = end.By is null && (held.ValidTo is null || held.ValidTo > at) ? at : held.ValidTo,
                SupersededBy = end.By ?? held.SupersededBy,
                SupersededAt = end.By is null ? held.SupersededAt : at,
                Revision = held.Revision + 1,
            };
            change.Nodes.Add((row, row with { Record = next }));
            result = new GraphEndResult(GraphEndOutcome.Ended, next.Revision);
        }
        return change;
    }

    /// <summary>Stamp an entry as confirmed, by <see cref="IConfirmableMemoryGraphStore.ConfirmAsync"/>'s rule: missing, changed,
    /// ended, unchanged (the stamp never moves backwards), else stamped. Only the stamp and the revision change.</summary>
    public GraphChange PlanConfirm(string engine, GraphConfirm confirm, out GraphConfirmResult result)
    {
        var change = new GraphChange();
        if (!_nodes.TryGetValue(confirm.Id, out var row) || row.Record.Engine != engine)
        {
            result = new GraphConfirmResult(GraphConfirmOutcome.Missing, null);
            return change;
        }
        var held = row.Record;
        var at = Utc(confirm.At);
        if (held.EndedReason is null && (held.ConfirmedAt is null || held.ConfirmedAt < at)
            && (confirm.ExpectedRevision is not { } expected || expected == held.Revision))
        {
            var next = held with { ConfirmedAt = at, Revision = held.Revision + 1 };
            change.Nodes.Add((row, row with { Record = next }));
            result = new GraphConfirmResult(GraphConfirmOutcome.Stamped, next.Revision);
        }
        else
            result = confirm.ExpectedRevision is { } e && e != held.Revision
                ? new GraphConfirmResult(GraphConfirmOutcome.Changed, held.Revision)
                : held.EndedReason is not null
                    ? new GraphConfirmResult(GraphConfirmOutcome.Ended, held.Revision)
                    : new GraphConfirmResult(GraphConfirmOutcome.Unchanged, held.Revision);
        return change;
    }

    // ---- keyed planners: the effect and its receipt are ONE change, so a store applies (or journals) both or neither ----

    public GraphChange PlanUpsertKeyed(GraphNodeWrite write, GraphOperationKey key, out GraphKeyed<long> result)
    {
        if (Replay(write.Engine, key) is { } held)
        {
            result = new GraphKeyed<long>(held.NodeId, true, held);
            return new GraphChange();
        }
        var change = PlanUpsert(write);
        PlanPurge(write.Engine, key.At, change);
        var (before, after) = change.Nodes[0];
        var receipt = Stamp(change, write.Engine, key, after.Id, after.Record.Revision,
            before is null ? MemoryOperationOutcome.Created : MemoryOperationOutcome.Refreshed);
        result = new GraphKeyed<long>(after.Id, false, receipt);
        return change;
    }

    public GraphChange PlanLinkKeyed(string engine, GraphEdgeWrite edge, GraphOperationKey key, out GraphKeyed<bool> result)
    {
        if (Replay(engine, key) is { } held)
        {
            result = new GraphKeyed<bool>(true, true, held);
            return new GraphChange();
        }
        // an endpoint another engine holds writes nothing, where the un-keyed PlanLink goes by id alone
        var within = HeldBy(engine, edge.From) && HeldBy(engine, edge.To);
        var change = within ? PlanLink(engine, [edge]) : new GraphChange();
        PlanPurge(engine, key.At, change);
        var written = change.Edges.Count > 0;
        result = new GraphKeyed<bool>(written, false,
            written ? Stamp(change, engine, key, edge.From, _nodes[edge.From].Record.Revision, MemoryOperationOutcome.Applied) : null);
        return change;
    }

    private bool HeldBy(string engine, long id) => _nodes.TryGetValue(id, out var node) && node.Record.Engine == engine;

    public GraphChange PlanConfirmKeyed(string engine, GraphConfirm confirm, GraphOperationKey key,
        out GraphKeyed<GraphConfirmResult> result)
    {
        if (Replay(engine, key) is { } held)
        {
            result = new GraphKeyed<GraphConfirmResult>(new GraphConfirmResult(GraphConfirmOutcome.Unchanged, held.Revision), true, held);
            return new GraphChange();
        }
        var change = PlanConfirm(engine, confirm, out var plain);
        PlanPurge(engine, key.At, change);
        result = new GraphKeyed<GraphConfirmResult>(plain, false,
            plain.Outcome == GraphConfirmOutcome.Stamped
                ? Stamp(change, engine, key, confirm.Id, plain.Revision!.Value, MemoryOperationOutcome.Applied)
                : null);
        return change;
    }

    public GraphChange PlanEndKeyed(string engine, GraphEnd end, GraphOperationKey key, out GraphKeyed<GraphEndResult> result)
    {
        if (Replay(engine, key) is { } held)
        {
            result = new GraphKeyed<GraphEndResult>(new GraphEndResult(GraphEndOutcome.AlreadyEnded, held.Revision), true, held);
            return new GraphChange();
        }
        var change = PlanEnd(engine, end, out var plain);
        PlanPurge(engine, key.At, change);
        result = new GraphKeyed<GraphEndResult>(plain, false,
            plain.Outcome == GraphEndOutcome.Ended
                ? Stamp(change, engine, key, end.Id, plain.Revision!.Value, MemoryOperationOutcome.Applied)
                : null);
        return change;
    }

    /// <summary>Store a successor and end every predecessor by it, as ONE change: the successor's upsert, each predecessor's end and
    /// the key's receipt, or nothing at all. Each predecessor is judged as <see cref="PlanEnd"/> judges one — missing, changed,
    /// refused — plus a successor that would start before it began, or that has itself ended. A change comes back only when every predecessor ends, so the
    /// caller applies (or journals) all of it or none, and a stale revision leaves the successor absent and the position where it was.</summary>
    public GraphChange PlanSupersedeWith(GraphNodeWrite successor, IReadOnlyList<GraphPredecessor> predecessors, string? reason,
        DateTimeOffset at, GraphOperationKey? key, out GraphSupersedeResult result)
    {
        var engine = successor.Engine;
        if (predecessors.Count == 0 || predecessors.Select(p => p.Id).Distinct().Count() != predecessors.Count)
            throw new ArgumentException("A supersession names at least one predecessor, and each only once.", nameof(predecessors));
        if (key is not null && Replay(engine, key) is { } held)
        {
            result = new GraphSupersedeResult(true, held.NodeId, held.Revision,
                [.. predecessors.Select(p => _nodes.TryGetValue(p.Id, out var row) && row.Record.Engine == engine
                    ? new GraphPredecessorResult(p.Id, row.Record.SupersededBy == held.NodeId ? GraphPredecessorStanding.Ended
                        : GraphPredecessorStanding.Changed, row.Record.Revision)
                    : new GraphPredecessorResult(p.Id, GraphPredecessorStanding.Missing, null))], true, held);
            return new GraphChange();
        }

        var change = PlanUpsert(successor);
        var (_, after) = change.Nodes[0];
        var start = after.Record.ValidFrom ?? Utc(at)!.Value;
        // the successor's content may name an entry that has ended; it takes nothing over, so every predecessor is refused
        var successorEnded = EndedBy(after.Record, start);
        var results = new List<GraphPredecessorResult>(predecessors.Count);
        var ended = new List<(GraphRow? Before, GraphRow After)>();
        foreach (var p in predecessors)
        {
            if (!_nodes.TryGetValue(p.Id, out var row) || row.Record.Engine != engine)
            {
                results.Add(new GraphPredecessorResult(p.Id, GraphPredecessorStanding.Missing, null));
                continue;
            }
            var held2 = row.Record;
            var standing =
                // an entry is never its own successor, whatever revision it holds, nor succeeded by an ended one
                p.Id == after.Id || successorEnded ? GraphPredecessorStanding.Refused
                // unjudged without an expected revision; with no reason, an end's reason it carries is kept, as SupersedeAsync keeps it
                : (p.ExpectedRevision is { } expected && expected != held2.Revision) || (reason is not null && held2.EndedReason is not null)
                    ? GraphPredecessorStanding.Changed
                : (held2.SupersededBy is { } existing && existing != after.Id && _nodes.ContainsKey(existing))
                    || (held2.ValidFrom is { } began && start < began) ? GraphPredecessorStanding.Refused
                : GraphPredecessorStanding.Ended;
            results.Add(new GraphPredecessorResult(p.Id, standing, held2.Revision));
            if (standing == GraphPredecessorStanding.Ended)
                ended.Add((row, row with
                {
                    Record = held2 with
                    {
                        EndedReason = reason ?? held2.EndedReason, SupersededBy = after.Id, SupersededAt = start, Revision = held2.Revision + 1,
                    },
                }));
        }

        if (results.Any(r => r.Standing != GraphPredecessorStanding.Ended))
        {
            result = new GraphSupersedeResult(false, null, null,
                [.. results.Select(r => r.Standing == GraphPredecessorStanding.Ended ? r with { Standing = GraphPredecessorStanding.Unmoved } : r)],
                false, null);
            return new GraphChange();
        }

        change.Nodes.AddRange(ended);
        results = [.. results.Select((r, i) => r with { Revision = ended[i].After.Record.Revision })];
        GraphReceipt? receipt = null;
        if (key is not null)
        {
            PlanPurge(engine, key.At, change);
            receipt = Stamp(change, engine, key, after.Id, after.Record.Revision, MemoryOperationOutcome.Applied);
        }
        result = new GraphSupersedeResult(true, after.Id, after.Record.Revision, results, false, receipt);
        return change;
    }

    // ended at or before the instant it would take over: an end recorded with a reason, or a supersession or stated end that has
    // come by then. GraphSupersedeSql holds the same predicate.
    private static bool EndedBy(GraphNodeRecord r, DateTimeOffset start) =>
        r.EndedReason is not null || r.SupersededAt <= start || r.ValidTo <= start;

    /// <summary>The entries that carry a re-check, are valid at <paramref name="now"/>, and were last confirmed before
    /// <paramref name="since"/> or never — never-confirmed first, then longest unconfirmed.</summary>
    public IReadOnlyList<GraphNode> Due(string engine, string taskKey, string? scope, DateTimeOffset since,
        DateTimeOffset now, int limit)
    {
        var totals = Totals(engine);
        var at = Utc(since)!.Value;
        return [.. InScope(engine, taskKey, scope)
            .Where(r => r.Record.Recheck is not null && r.Record.EndedReason is null
                && (r.Record.ConfirmedAt is null || r.Record.ConfirmedAt < at)
                && (r.Record.ValidTo is null || r.Record.ValidTo > now)
                && (r.Record.SupersededAt is null || r.Record.SupersededAt > now)
                && (r.Record.ValidFrom is null || r.Record.ValidFrom <= now))
            .OrderBy(r => r.Record.ConfirmedAt is not null).ThenBy(r => r.Record.ConfirmedAt).ThenBy(r => r.Id)
            .Take(limit)
            .Select(r => ToNode(r, totals))];
    }

    // one instant has one spelling in every record, so equal valid time compares equal whatever offset it came in
    private static DateTimeOffset? Utc(DateTimeOffset? at) => at?.ToUniversalTime();

    public GraphChange PlanRemove(IEnumerable<long> ids)
    {
        var change = new GraphChange();
        change.Removed.AddRange(ids);
        return change;
    }

    /// <summary>Insert nodes WITH their state, each age re-anchored to the engine's head (MemoryGraphAnchor); a held
    /// identity is left alone. Advances nothing — an engine with no head yet gets one at zero, stamped now.</summary>
    public (GraphChange Change, IReadOnlyList<GraphNodeImportResult> Results) PlanImportNodes(string engine,
        string taskKey, IReadOnlyList<GraphNodeImport> nodes)
    {
        var change = new GraphChange();
        var results = new List<GraphNodeImportResult>(nodes.Count);
        if (nodes.Count == 0) return (change, results);
        if (!_totals.TryGetValue(engine, out var head))
            change.Totals.Add((engine, head = new GraphTotals(0, 0, 0, clock())));
        var planned = new Dictionary<(string, string, string, string), long>();
        var next = _nextId;
        foreach (var node in nodes)
        {
            var identity = (engine, taskKey, node.Scope, node.Content);
            if (_identity.TryGetValue(identity, out var held) || planned.TryGetValue(identity, out held))
            {
                results.Add(new GraphNodeImportResult(held, false));
                continue;
            }
            var id = next++;
            planned[identity] = id;
            change.Nodes.Add((null, new GraphRow(
                new GraphNodeRecord(id, engine, taskKey, node.Scope, node.Headline, node.Content, node.Grade,
                    node.CreatedAt, node.Metadata is { Count: > 0 } ? Own(node.Metadata) : null,
                    ValidFrom: Utc(node.ValidFrom), ValidTo: Utc(node.ValidTo), SupersededAt: Utc(node.SupersededAt),
                    EndedReason: node.EndedReason, Recheck: node.Recheck, ConfirmedAt: Utc(node.ConfirmedAt)),
                new GraphNodeState(node.RecallCount, node.Stability, MemoryGraphAnchor.Behind(head.Position, node.Age),
                    Finite(node.Signals), MemoryGraphAnchor.Behind(head.Ordinal, node.OrdinalAge),
                    MemoryGraphAnchor.Behind(head.Chars, node.VolumeAge), MemoryGraphAnchor.Behind(head.EncodedAt, node.ElapsedAge),
                    node.ProvenanceRetrievability, node.ProvenanceSalience, FiniteDifficulty(node.Difficulty)))));
            if (MemorySubject.Canonicalize(node.Subjects) is { Count: > 0 } subjects) change.Subjects.Add((engine, id, subjects));
            results.Add(new GraphNodeImportResult(id, true));
        }
        return (change, results);
    }

    /// <summary>Insert links WITH their weight and re-anchored marks, only between two nodes the engine holds and never
    /// over one already held.</summary>
    public GraphChange PlanImportLinks(string engine, IReadOnlyList<GraphLink> links)
    {
        var change = new GraphChange();
        var head = Totals(engine);
        var planned = new HashSet<GraphEdgeKey>();
        foreach (var link in links)
        {
            var key = new GraphEdgeKey(link.From, link.To, link.Kind ?? "");
            if (link.From == link.To || !Holds(engine, link.From) || !Holds(engine, link.To)) continue;
            if (_out.TryGetValue(link.From, out var outs) && outs.ContainsKey((link.To, key.Kind))) continue;
            if (!planned.Add(key)) continue;
            change.Edges.Add((key, new GraphEdgeState(FiniteWeight(link.Weight), MemoryGraphAnchor.Behind(head.Position, link.Age),
                MemoryGraphAnchor.Behind(head.Ordinal, link.OrdinalAge), MemoryGraphAnchor.Behind(head.Chars, link.VolumeAge),
                MemoryGraphAnchor.Behind(head.EncodedAt, link.ElapsedAge), link.Connects)));
        }
        return change;
    }

    // ---- which ids a removal takes ------------------------------------------------------------------------

    public IReadOnlyList<long> PruneIds(string engine, string taskKey, string? scope, double? maxAgeOverStability,
        TimeSpan? olderThan)
    {
        var position = Totals(engine).Position;
        var createdBefore = olderThan is null ? (DateTimeOffset?)null : clock() - olderThan.Value;
        return [.. InScope(engine, taskKey, scope)
            // never eligible: an authoritative node's retrievability is fixed at 1
            .Where(n => n.Record.Grade != MemoryGrade.Authoritative)
            .Where(n => !StatesEnd(n))   // history: only a forget removes it
            .Where(n =>
                (maxAgeOverStability is double c &&
                 (position - n.State.LastRecalledPosition) /
                    Math.Max(n.State.Stability, MemoryGraphSql.MinimumStabilityValue) > c) ||
                (createdBefore is DateTimeOffset before && n.Record.CreatedAt < before))
            .Select(n => n.Id)];
    }

    // an entry that carries a successor, a ValidTo or an end with a reason, whether or not its instant has come
    public static bool StatesEnd(GraphRow n) =>
        n.Record.SupersededAt is not null || n.Record.ValidTo is not null || n.Record.EndedReason is not null;

    // scoped to the named engine: an id read from a DIFFERENT engine must not be removable through this one
    public IReadOnlyList<long> DeleteIds(string engine, IReadOnlyCollection<long> ids) =>
        [.. ids.Distinct().Where(id => _nodes.TryGetValue(id, out var n) && n.Record.Engine == engine)];

    /// <summary>The judged entries the engine holds that still read as judged (<see cref="IConditionalDeleteMemoryGraphStore.Unchanged"/>).</summary>
    public IReadOnlyList<long> UnchangedIds(string engine, IReadOnlyCollection<GraphNode> judged) =>
        [.. judged.DistinctBy(n => n.Id).Where(n => Get(engine, n.Id) is { } now && IConditionalDeleteMemoryGraphStore.Unchanged(n, now))
            .Select(n => n.Id)];

    public IReadOnlyList<long> ForgetIds(string engine, string taskKey, string? scope) =>
        [.. InScope(engine, taskKey, scope).Select(n => n.Id)];

    private IEnumerable<GraphRow> InScope(string engine, string taskKey, string? scope) =>
        _nodes.Values.Where(n => n.Record.Engine == engine && n.Record.TaskKey == taskKey
                                 && (scope is null || n.Record.Scope == scope));

    // ---- apply ---------------------------------------------------------------------------------------------

    public void Apply(GraphChange change)
    {
        foreach (var (engine, totals) in change.Totals) _totals[engine] = totals;
        foreach (var (_, row) in change.Nodes)
        {
            _nodes[row.Id] = row;
            _identity[Identity(row.Record)] = row.Id;
            _nextId = Math.Max(_nextId, row.Id + 1);
        }
        foreach (var (key, edge) in change.Edges)
        {
            if (!_out.TryGetValue(key.From, out var outs)) _out[key.From] = outs = [];
            outs[(key.To, key.Kind)] = edge;
            if (!_in.TryGetValue(key.To, out var sources)) _in[key.To] = sources = [];
            sources.Add(key.From);
        }
        foreach (var key in change.RemovedEdges)
        {
            if (!_out.TryGetValue(key.From, out var outs) || !outs.Remove((key.To, key.Kind))) continue;
            // the reverse index holds a source while ANY kind of edge from it still reaches the target
            if (!outs.Keys.Any(k => k.To == key.To) && _in.TryGetValue(key.To, out var sources)
                && sources.Remove(key.From) && sources.Count == 0) _in.Remove(key.To);
            if (outs.Count == 0) _out.Remove(key.From);
        }
        foreach (var (engine, nodeId, subjects) in change.Subjects)
        {
            if (!_subjects.TryGetValue(nodeId, out var byEngine)) _subjects[nodeId] = byEngine = new(StringComparer.Ordinal);
            if (subjects.Count > 0) byEngine[engine] = subjects;
            else byEngine.Remove(engine);
            if (byEngine.Count == 0) _subjects.Remove(nodeId);
        }
        foreach (var id in change.Removed) Remove(id);
        foreach (var review in change.Reviews)
        {
            _reviews[review.Id] = review;
            _nextReview = Math.Max(_nextReview, review.Id + 1);
        }
        foreach (var id in change.TrimmedReviews) _reviews.Remove(id);
        foreach (var (engine, count) in change.ReviewCounters) _reviewCounters[engine] = count;
        foreach (var purged in change.PurgedReceipts) _receipts.Remove(purged);
        foreach (var (engine, receipt) in change.Receipts) _receipts[(engine, receipt.TaskKey, receipt.Key)] = receipt;
    }

    /// <summary>Restore receipts read from disk. One whose entry is gone is dropped; one naming a revision its entry never reached is
    /// an effect that did not land (a journal written receipt-first, D364) and is dropped and RETURNED, so the caller can compact it away before
    /// a later write brings the entry to that revision. Expiry is not judged here: a receipt expires by the clock of the engine that
    /// asks (<see cref="LiveReceipt"/>, <see cref="PlanPurge"/>).</summary>
    public IReadOnlyList<(string Engine, GraphReceipt Receipt)> Restore(IEnumerable<(string Engine, GraphReceipt Receipt)> receipts)
    {
        var unlanded = new List<(string, GraphReceipt)>();
        foreach (var (engine, r) in receipts)
        {
            if (!Holds(engine, r.NodeId)) continue;
            if (r.Revision > _nodes[r.NodeId].Record.Revision) unlanded.Add((engine, r));
            else _receipts[(engine, r.TaskKey, r.Key)] = r;
        }
        return unlanded;
    }

    private static (string, string, string, string) Identity(GraphNodeRecord r) => (r.Engine, r.TaskKey, r.Scope, r.Content);

    // a node takes its edges and subjects with it — the SQL backends get this from ON DELETE CASCADE, and a
    // dangling edge would resurrect a deleted neighbour on the next traversal
    private void Remove(long id)
    {
        if (!_nodes.Remove(id, out var row)) return;
        // a duplicate identity (a repaired file beside a newer copy) may own the index entry; leave it alone
        if (_identity.TryGetValue(Identity(row.Record), out var owner) && owner == id) _identity.Remove(Identity(row.Record));
        if (_out.Remove(id, out var outs))
            foreach (var to in outs.Keys.Select(k => k.To).Distinct())
                if (_in.TryGetValue(to, out var sources) && sources.Remove(id) && sources.Count == 0) _in.Remove(to);
        if (_in.Remove(id, out var from))
            foreach (var source in from)
                if (_out.TryGetValue(source, out var edges))
                {
                    foreach (var key in edges.Keys.Where(k => k.To == id).ToList()) edges.Remove(key);
                    if (edges.Count == 0) _out.Remove(source);
                }
        _subjects.Remove(id);
        // a receipt names an entry, and answering for one that is gone would settle a lost reply with a reference to nothing
        foreach (var key in _receipts.Where(r => r.Value.NodeId == id && r.Key.Engine == row.Record.Engine).Select(r => r.Key).ToList())
            _receipts.Remove(key);
    }

    // ---- reads ---------------------------------------------------------------------------------------------

    public IReadOnlyList<GraphNode> Seed(string engine, string taskKey, string? scope, string? query, int limit)
    {
        if (limit <= 0) return [];
        var totals = Totals(engine);
        var asked = !string.IsNullOrWhiteSpace(query);
        var terms = SearchTerms.SubstringTerms(query);
        return [.. InScope(engine, taskKey, scope)
            // over content AND headline, a term counting once whichever holds it — the SQL LIKE clause's rule
            .Select(n => (Node: n, Count: asked ? SearchTerms.MatchCount([n.Record.Content, n.Record.Headline], terms, query) : 0))
            // authoritative material is admitted unconditionally; FAINTNESS excludes nothing — decay buries by rank
            .Where(x => !asked || x.Count > 0 || x.Node.Record.Grade == MemoryGrade.Authoritative)
            // exact facts first, or the limit cuts the quietest one; then how much of the query matched, as both
            // SQL substring paths order; then salience (MemorySignals.Salience, the one coercion); then recency
            .OrderByDescending(x => x.Node.Record.Grade == MemoryGrade.Authoritative)
            .ThenByDescending(x => x.Count)
            .ThenByDescending(x => MemorySignals.Salience(x.Node.State.Signals))
            .ThenByDescending(x => x.Node.State.LastRecalledPosition)
            .ThenByDescending(x => x.Node.Id) // unique tiebreaker: ties must not wobble
            .Take(limit)
            // a grade-admitted node the query never matched reports 0; this read asked, so it may answer (D97)
            .Select(x => ToNode(x.Node, totals) with
            {
                Relevance = !asked || x.Count > 0 ? 1 : 0,
                Matched = !asked || x.Count > 0,
            })];
    }

    public IReadOnlyList<GraphNeighbour> Neighbours(string engine, string taskKey, GraphNeighbourRequest request)
    {
        if (request.Ids.Count == 0 || request.LimitPerKind <= 0 || request.MaxNeighbours <= 0
            || request.IncludedKinds is { Count: 0 }) return [];
        var totals = Totals(engine);
        var frontier = request.Ids.ToHashSet();
        var kinds = request.IncludedKinds?.ToHashSet(StringComparer.Ordinal);
        var excluded = request.ExcludedKinds?.ToHashSet(StringComparer.Ordinal);
        var rows = frontier
            .Where(_out.ContainsKey)
            .SelectMany(from => _out[from]
                .Where(e => !frontier.Contains(e.Key.To))
                .Select(e => (From: from, e.Key.To, e.Key.Kind, Edge: e.Value)))
            .Where(e => (kinds is null || kinds.Contains(e.Kind)) && (excluded is null || !excluded.Contains(e.Kind)))
            // the walk stays inside the task, and an entry across the boundary costs the per-kind cut nothing
            .Where(e => _nodes.TryGetValue(e.To, out var n) && n.Record.Engine == engine && n.Record.TaskKey == taskKey)
            // the strongest edge of each kind reaching each entry, RAW — the engine applies the curve and re-ranks
            .GroupBy(e => (e.To, e.Kind))
            .Select(g => g.OrderByDescending(e => e.Edge.Weight).ThenByDescending(e => e.From).First())
            .GroupBy(e => e.Kind, StringComparer.Ordinal)
            .SelectMany(g => g.OrderByDescending(e => e.Edge.Weight).ThenByDescending(e => e.To).Take(request.LimitPerKind))
            .OrderByDescending(e => e.Edge.Weight).ThenByDescending(e => e.To).ThenBy(e => e.Kind, StringComparer.Ordinal);
        return [.. (request.MaxNeighbours is { } max ? rows.Take(max) : rows)
            .Select(e => new GraphNeighbour(ToNode(_nodes[e.To], totals), e.From, e.Kind, e.Edge.Weight,
                totals.Position - e.Edge.Position,
                EdgeOrdinalAge: totals.Ordinal - e.Edge.Ordinal,
                EdgeVolumeAge: totals.Chars - e.Edge.Chars,
                EdgeElapsedAge: (totals.EncodedAt - e.Edge.At).TotalDays)
            {
                KindDegree = _out.TryGetValue(e.To, out var outs) ? outs.Keys.Count(k => k.Item2 == e.Kind) : 0,
            })];
    }

    /// <summary>The links of the named kinds whose both ends are in <paramref name="ids"/> and in the task.</summary>
    public IReadOnlyList<GraphTypedLink> LinksAmong(string engine, string taskKey, IReadOnlyCollection<long> ids,
        IReadOnlyCollection<string> kinds)
    {
        var among = ids.ToHashSet();
        bool InTask(long id) => _nodes.TryGetValue(id, out var n) && n.Record.Engine == engine && n.Record.TaskKey == taskKey;
        return [.. among
            .Where(_out.ContainsKey)
            .SelectMany(from => _out[from].Keys.Select(k => new GraphTypedLink(from, k.To, k.Kind)))
            .Where(l => among.Contains(l.To) && kinds.Contains(l.Kind) && InTask(l.From) && InTask(l.To))
            .OrderBy(l => l.From).ThenBy(l => l.To).ThenBy(l => l.Kind, StringComparer.Ordinal)];
    }

    public GraphNode? Get(string engine, long id) =>
        _nodes.TryGetValue(id, out var node) && node.Record.Engine == engine ? ToNode(node, Totals(engine)) : null;

    // a scan rather than an index: the in-process stores hold what fits in memory, and ids are issued in write order
    public GraphNode? Preceding(string engine, string taskKey, GraphPrecedingRequest request)
    {
        GraphRow? best = null;
        foreach (var row in _nodes.Values)
        {
            var r = row.Record;
            if (row.Id >= request.BeforeId || r.Engine != engine || r.TaskKey != taskKey) continue;
            if (request.Scope is not null && r.Scope != request.Scope) continue;
            if (request.MetadataKey is not null
                && !(r.Metadata?.TryGetValue(request.MetadataKey, out var held) == true
                     && string.Equals(held, request.MetadataValue, StringComparison.Ordinal))) continue;
            if (best is null || row.Id > best.Id) best = row;
        }
        return best is null ? null : ToNode(best, Totals(engine));
    }

    public GraphChange PlanRemoveEdges(string engine, string taskKey, string? scope, IReadOnlyCollection<string> kinds)
    {
        var change = new GraphChange();
        var wanted = kinds.ToHashSet(StringComparer.Ordinal);
        foreach (var (from, outs) in _out)
        {
            if (!_nodes.TryGetValue(from, out var source) || source.Record.Engine != engine
                || source.Record.TaskKey != taskKey || (scope is not null && source.Record.Scope != scope)) continue;
            change.RemovedEdges.AddRange(outs.Keys.Where(k => wanted.Contains(k.Kind)).Select(k => new GraphEdgeKey(from, k.To, k.Kind)));
        }
        return change;
    }

    public IReadOnlyList<MemoryReview> Reviews(string engine) => [.. ReviewsOf(engine)];

    public MemoryGraphExport Export(string engine, string taskKey, string? scope)
    {
        var totals = Totals(engine);
        var rows = InScope(engine, taskKey, scope).OrderBy(r => r.Id).ToList();
        var links = rows
            .SelectMany(r => EdgesFrom(r.Id))
            .Where(e => _nodes.TryGetValue(e.Key.To, out var to) && to.Record.Engine == engine && to.Record.TaskKey == taskKey)
            .OrderBy(e => e.Key.From).ThenBy(e => e.Key.To).ThenBy(e => e.Key.Kind, StringComparer.Ordinal)
            .Select(e => new GraphLink(e.Key.From, e.Key.To, e.Key.Kind, e.Edge.Weight, totals.Position - e.Edge.Position,
                totals.Ordinal - e.Edge.Ordinal, totals.Chars - e.Edge.Chars, (totals.EncodedAt - e.Edge.At).TotalDays)
            {
                Connects = e.Edge.Connects,
            });
        var subjects = new Dictionary<long, IReadOnlyList<string>>();
        foreach (var row in rows)
            if (_subjects.TryGetValue(row.Id, out var byEngine) && byEngine.TryGetValue(engine, out var mine))
                subjects[row.Id] = mine;
        return new MemoryGraphExport([.. rows.Select(r => ToNode(r, totals))], [.. links], subjects);
    }

    public MemoryGraphCounts Count(string engine, string taskKey, string? scope)
    {
        var rows = InScope(engine, taskKey, scope).ToList();
        return new(rows.Count,
            rows.Count(r => r.Record.Grade == MemoryGrade.Authoritative),
            rows.Sum(r => _out.TryGetValue(r.Id, out var outs) ? outs.Count : 0),
            SubjectRows(engine, taskKey, scope).Select(s => s.Subject).Distinct(StringComparer.Ordinal).Count());
    }

    public IReadOnlyList<string> KnownSubjects(string engine, string taskKey, string? scope, int limit) =>
        limit <= 0 ? [] : [.. SubjectRows(engine, taskKey, scope)
            .GroupBy(s => s.Subject, StringComparer.Ordinal)
            .OrderByDescending(g => g.Count()) // most-used first: the handle worth reusing
            .ThenBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => g.Key)
            .Take(limit)];

    public IReadOnlyList<long> NodesBySubject(string engine, string taskKey, string? scope, string subject, int limit)
    {
        if (!MemorySubject.IsUsable(subject) || limit <= 0) return [];
        // the same normalization the write applied, so a lookup can never miss a handle it stored
        var needle = MemorySubject.Normalize(subject);
        return [.. SubjectRows(engine, taskKey, scope)
            .Where(s => s.Subject == needle)
            .Select(s => s.NodeId)
            .Distinct()
            .OrderByDescending(id => id) // newest first, matching the SQL backends
            .Take(limit)];
    }

    // every subject this engine recorded, for live nodes in the task and scope
    private IEnumerable<(long NodeId, string Subject)> SubjectRows(string engine, string taskKey, string? scope)
    {
        foreach (var (nodeId, byEngine) in _subjects)
            if (byEngine.TryGetValue(engine, out var subjects) && _nodes.TryGetValue(nodeId, out var node)
                && node.Record.Engine == engine
                && node.Record.TaskKey == taskKey && (scope is null || node.Record.Scope == scope))
                foreach (var subject in subjects)
                    yield return (nodeId, subject);
    }

    // graph-derived fields are plain aggregates over RAW weights — the curve is applied by the engine, never here
    private GraphNode ToNode(GraphRow row, GraphTotals totals)
    {
        var (r, s) = (row.Record, row.State);
        // only an edge that connects says how connected its source is — the SQL node columns' `connects = 1`
        IReadOnlyCollection<GraphEdgeState> edges = _out.TryGetValue(row.Id, out var outs)
            ? [.. outs.Values.Where(e => e.Connects)] : [];
        return new GraphNode(
            r.Id, r.Engine, r.TaskKey, r.Scope, r.Headline, r.Content, r.Grade, r.CreatedAt, s.RecallCount,
            s.Stability, totals.Position - s.LastRecalledPosition,
            // Relevance 0 with Matched null — "nobody asked"; Seed overwrites both (D97)
            0, edges.Count, r.Metadata,
            edges.Sum(e => e.Weight),
            edges.Count == 0 ? 0 : totals.Position - edges.Max(e => e.Position),
            s.Signals,
            OrdinalAge: totals.Ordinal - s.EncodingOrdinal,
            VolumeAge: totals.Chars - s.EncodingChars,
            ElapsedAge: (totals.EncodedAt - s.EncodingAt).TotalDays,
            ProvenanceRetrievability: s.ProvenanceRetrievability,
            ProvenanceSalience: s.ProvenanceSalience,
            Difficulty: s.Difficulty,
            StrengthOrdinalAge: edges.Count == 0 ? 0 : totals.Ordinal - edges.Max(e => e.Ordinal),
            StrengthVolumeAge: edges.Count == 0 ? 0 : totals.Chars - edges.Max(e => e.Chars),
            StrengthElapsedAge: edges.Count == 0 ? 0 : (totals.EncodedAt - edges.Max(e => e.At)).TotalDays,
            Matched: null)
        {
            ValidFrom = r.ValidFrom, ValidTo = r.ValidTo, SupersededBy = r.SupersededBy, SupersededAt = r.SupersededAt,
            EndedReason = r.EndedReason, Revision = r.Revision, Recheck = r.Recheck, ConfirmedAt = r.ConfirmedAt,
        };
    }
}
