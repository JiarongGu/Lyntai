using System.Collections.Concurrent;
using System.Data;
using Dapper;
using Lyntai.Memory;
using Lyntai.Storage.Relational;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Lyntai.Storage.Sqlite;

/// <summary>SQLite <see cref="IMemoryGraphStore"/> over <c>lyntai_memory_node</c> +
/// <c>lyntai_memory_edge</c>, with recall through the <c>lyntai_memory_node_fts</c> trigram index
/// (bm25-ranked, LIKE fallback) — the same machinery as <see cref="SqliteMemoryStore"/>.
/// <para><b>Seeding orders by GRADE first, then recency</b> — authoritative material is admitted
/// unconditionally, and leading with recency would let the candidate <c>LIMIT</c> cut the quietest exact
/// fact before the engine ranked anything (the same guarantee, reached by ordering rather than by predicate).</para>
/// <para><b>The FTS path is TWO queries merged</b>, alone among the backends: an FTS5 <c>MATCH</c> predicate
/// cannot carry the grade carve-out and keep its bm25 ordering, so the scope's exact facts are fetched
/// separately and combined by <c>Merge</c>, which reserves capacity for them rather than appending.</para>
/// <para><b>Age is a subtraction, not a duration</b>, and no date arithmetic appears in any query here — on
/// this backend that also avoids <c>julianday</c> returning NULL for an unparseable timestamp and silently
/// excluding every row. What the age marks mean is <see cref="MemoryNodeRow"/>'s, once.</para>
/// <para><b>What the Postgres twin can share, it does</b>: the row types, the projection to
/// <see cref="GraphNode"/> and every portable statement live once in <see cref="MemoryNodeRow"/> and
/// <see cref="MemoryGraphSql"/> (<c>docs/DECISIONS.md</c> D77); the FTS5 seed and this dialect's id lists stay
/// here.</para>
/// <para><b>The decay curve is never evaluated here</b> — the only faintness bound is <see cref="PruneAsync"/>'s
/// plain <c>age / stability &lt;= @cut</c>, supplied by <see cref="Lyntai.Memory.Forgetting.IMemoryRetrievabilityPolicy.CandidateCutoff"/>.
/// And <see cref="GraphNode.Relevance"/> is <b>this backend's own rank position, normalized</b> to the
/// contractual 0..1: <c>bm25()</c> returns an unbounded negative score, so rather than invent a
/// normalization the store reports a monotone transform of its own ordering.</para></summary>
/// <param name="factory">Connection factory — the ONLY way to open a connection here, because it applies
/// <c>foreign_keys=ON</c> per connection and the edge cascade depends on it.</param>
/// <param name="logger">Optional.</param>
/// <param name="clock">Time source for the audit timestamps; null takes the system clock.</param>
public sealed class SqliteMemoryGraphStore(
    IDbConnectionFactory factory,
    ILogger<SqliteMemoryGraphStore>? logger = null,
    Func<DateTimeOffset>? clock = null) : ICountableMemoryGraphStore, IPortableMemoryGraphStore, IConfirmableMemoryGraphStore,
    ITypedLinkMemoryGraphStore, ISupersedingMemoryGraphStore, IConditionalDeleteMemoryGraphStore
{
    private readonly ILogger _logger = logger ?? NullLogger<SqliteMemoryGraphStore>.Instance;
    private readonly Func<DateTimeOffset> _clock = clock ?? (() => DateTimeOffset.UtcNow);
    // Per-engine review-write counters for MemoryReviewLogPacing — in-process only, never persisted (a SOFT
    // cap; see that type). Concurrent because, unlike every other member here, this one is mutated OUTSIDE a
    // per-call connection/transaction and this store itself makes no single-writer guarantee.
    private readonly ConcurrentDictionary<string, long> _reviewCounters = new(StringComparer.Ordinal);

    // The MAX() guard is load-bearing: a zero stability divides by zero, SQLite evaluates that to NULL, and
    // a NULL predicate excludes the row SILENTLY — losing a memory rather than erroring. PruneAsync's alone:
    // seeding applies no faintness bound at all (IMemoryGraphStore.SeedAsync).
    private const string AgeOverStability =
        "(@position - n.last_recalled_position) / MAX(CAST(n.stability AS REAL), "
        + MemoryGraphSql.MinimumStability + ")";

    // Bound as a PARAMETER rather than written as a literal: MemoryGrade is Inherit=0, Associative=1,
    // Authoritative=2, so a hand-written "grade = 1" silently means the OPPOSITE of what it reads like.
    private static readonly int Authoritative = (int)MemoryGrade.Authoritative;

    /// <inheritdoc />
    public async Task<long> UpsertAsync(GraphNodeWrite write, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(write);
        await using var conn = await factory.OpenAsync(ct).ConfigureAwait(false);
        await using var tx = await conn.BeginTransactionAsync(ct).ConfigureAwait(false);
        var (id, _, _) = await UpsertInAsync(conn, tx, write, ct).ConfigureAwait(false);
        await tx.CommitAsync(ct).ConfigureAwait(false);
        return id;
    }

    // The upsert on a transaction the caller owns, so a keyed call lands its receipt in the SAME one, and whether it CREATED the
    // entry: a refresh that changes nothing keeps revision 0, so the revision cannot say.
    private async Task<(long Id, long Revision, bool Created)> UpsertInAsync(IDbConnection conn, IDbTransaction tx, GraphNodeWrite write,
        CancellationToken ct)
    {
        // lyntai_memory_position.engine is a TEXT PRIMARY KEY, which SQLite lets be NULL and Postgres refuses
        ArgumentNullException.ThrowIfNull(write.Engine);
        var hash = MemoryContentKey.Of(write.Content);
        var metadata = CuratedMetadataJson.Serialize(write.Metadata);
        // NULL, not "{}", for an empty bag — the DO UPDATE SET below reads NULL as "no opinion" and keeps
        // the stored signals. See GraphNodeWrite.Signals.
        var signals = MemorySignalsJson.Serialize(write.Signals);
        // The column is the COERCED salience the database sorts on; the bag above is stored VERBATIM, so the
        // two are deliberately not byte-for-byte equal — a bag holding 0.5 reads back 0.5 while the column
        // holds 1. They cannot DRIFT: one write.Signals, one statement, and MemorySignals.Salience is the
        // single definition of the coercion (and of the non-finite guard).
        var salience = MemorySignals.Salience(write.Signals);
        // The LIVE difficulty column — promoted from the bag, but NOT on the trigger salience uses: it has a
        // second writer (TouchAsync), so only a bag that NAMES a difficulty overwrites it. See
        // MemoryDecayState.Difficulty for the full rule.
        var hasDifficultySignal = write.Signals.Values.ContainsKey(MemorySignals.WellKnown.Difficulty);
        var difficulty = MemorySignals.Difficulty(write.Signals);
        var now = _clock();

        // Advance FIRST and atomically, position and the three primitives together.
        var totals = await conn.QuerySingleAsync<MemoryPositionRow>(new CommandDefinition(
            MemoryGraphSql.AdvancePosition, new
            {
                engine = write.Engine, advance = double.IsFinite(write.Advance) ? Math.Max(0, write.Advance) : 0,
                contentLength = write.Content.Length, now,
            }, transaction: tx, cancellationToken: ct)).ConfigureAwait(false);

        // the advance above took the write lock, so no writer can insert this identity between this read and the upsert
        var held = await conn.ExecuteScalarAsync<long?>(new CommandDefinition("""
            SELECT id FROM lyntai_memory_node
            WHERE engine = @engine AND task_key = @taskKey AND scope = @scope AND content_hash = @hash
            """, new { engine = write.Engine, taskKey = write.TaskKey, scope = write.Scope, hash },
            transaction: tx, cancellationToken: ct)).ConfigureAwait(false);

        // atomic on ux_lyntai_memory_node_dedup: identical content REFRESHES rather than duplicating.
        // RETURNING id, never last_insert_rowid() — that is per-connection and returns 0 on another
        // pooled connection.
        var (id, revision) = await conn.QuerySingleAsync<(long Id, long Revision)>(new CommandDefinition("""
            INSERT INTO lyntai_memory_node
                (engine, task_key, scope, headline, content, content_hash, grade, metadata, signals, salience,
                 created_at, last_recalled_position, recall_count, stability, difficulty,
                 encoding_ordinal, encoding_chars, encoding_at,
                 provenance_retrievability, provenance_salience, valid_from, valid_to, recheck)
            VALUES (@engine, @taskKey, @scope, @headline, @content, @hash, @grade, @metadata, @signals, @salience,
                    @now, @position, 0, @stability, @difficulty, @ordinal, @chars, @now,
                    @provenanceRetrievability, @provenanceSalience,
                    COALESCE(@validFrom, @validFromIfUnset), @validTo, @recheck)
            ON CONFLICT(engine, task_key, scope, content_hash)
                DO UPDATE SET last_recalled_position = @position,
                              -- an AUTHORED headline survives a refresh that does not restate it:
                              -- the engine derives one from the content when the caller supplies
                              -- none, and overwriting with that discards the caller's own text
                              headline = CASE WHEN @headlineStated THEN @headline ELSE lyntai_memory_node.headline END,
                              -- only a CALLER-NAMED grade overwrites: MemoryGrade.Inherit resolves to
                              -- the engine's role, so without this a re-remember that did not restate
                              -- the grade silently demoted an authoritative fact (GraphNodeWrite.GradeStated)
                              grade = CASE WHEN @gradeStated THEN @grade ELSE lyntai_memory_node.grade END,
                              signals = COALESCE(@signals, lyntai_memory_node.signals),
                              -- an ABSENT metadata bag is "no opinion" and keeps what is stored; a supplied
                              -- one REPLACES it (D91), unless the write keeps it for a new entry only
                              metadata = CASE WHEN @keepMetadata THEN lyntai_memory_node.metadata
                                              ELSE COALESCE(@metadata, lyntai_memory_node.metadata) END,
                              salience = CASE WHEN @signals IS NULL THEN lyntai_memory_node.salience ELSE @salience END,
                              difficulty = CASE WHEN @hasDifficultySignal THEN @difficulty ELSE lyntai_memory_node.difficulty END,
                              -- provenance_salience follows signals' own "empty incoming keeps what's
                              -- stored" rule exactly; provenance_retrievability is deliberately ABSENT from
                              -- this SET, same as stability itself: a plain re-remember never revisits either
                              provenance_salience = CASE WHEN @signals IS NULL THEN lyntai_memory_node.provenance_salience
                                                          ELSE @provenanceSalience END,
                              -- valid time follows the same rule: a STATED bound replaces, an unstated one keeps
                              -- what is stored, and a start only a superseding write offered never moves a held one;
                              -- an entry an end recorded keeps the interval it closed, so a restated claim never reopens it
                              valid_from = CASE WHEN lyntai_memory_node.ended_reason IS NULL
                                                THEN COALESCE(@validFrom, lyntai_memory_node.valid_from, @validFromIfUnset)
                                                ELSE lyntai_memory_node.valid_from END,
                              valid_to = CASE WHEN lyntai_memory_node.ended_reason IS NULL
                                              THEN COALESCE(@validTo, lyntai_memory_node.valid_to)
                                              ELSE lyntai_memory_node.valid_to END,
                              -- the revision moves only when a field of the entry does (IEndableMemoryGraphStore): each
                              -- term is the SET above it, judged against the stored value; signals are decay state
                              revision = lyntai_memory_node.revision + CASE WHEN
                                     (@headlineStated AND @headline IS NOT lyntai_memory_node.headline)
                                  OR (@gradeStated AND @grade IS NOT lyntai_memory_node.grade)
                                  OR (NOT @keepMetadata AND @metadata IS NOT NULL AND @metadata IS NOT lyntai_memory_node.metadata)
                                  OR (lyntai_memory_node.ended_reason IS NULL AND (
                                         COALESCE(@validFrom, lyntai_memory_node.valid_from, @validFromIfUnset)
                                             IS NOT lyntai_memory_node.valid_from
                                      OR COALESCE(@validTo, lyntai_memory_node.valid_to) IS NOT lyntai_memory_node.valid_to))
                                  OR (@recheck IS NOT NULL AND @recheck IS NOT lyntai_memory_node.recheck)
                                  THEN 1 ELSE 0 END,
                              -- an ABSENT re-check keeps the stored one, and the stamp is never touched by a refresh
                              recheck = COALESCE(@recheck, lyntai_memory_node.recheck),
                              encoding_ordinal = @ordinal, encoding_chars = @chars, encoding_at = @now
            RETURNING id, revision
            """, new
        {
            engine = write.Engine, taskKey = write.TaskKey, scope = write.Scope,
            headline = write.Headline, content = write.Content, hash, grade = (int)write.Grade,
            metadata, signals, salience, difficulty, hasDifficultySignal, now, position = totals.Position,
            gradeStated = write.GradeStated, headlineStated = write.HeadlineStated, keepMetadata = write.KeepStoredMetadata,
            validFrom = write.ValidFrom?.ToUniversalTime(), validTo = write.ValidTo?.ToUniversalTime(),
            validFromIfUnset = write.ValidFromIfUnset?.ToUniversalTime(), recheck = write.Recheck,
            stability = write.InitialStability, ordinal = totals.Ordinal, chars = totals.Chars,
            provenanceRetrievability = write.ProvenanceRetrievability, provenanceSalience = write.ProvenanceSalience,
        }, transaction: tx, cancellationToken: ct)).ConfigureAwait(false);
        return (id, revision, held is null);
    }

    /// <inheritdoc />
    public async Task<int> SupersedeAsync(string engine, IReadOnlyList<GraphSupersession> supersessions,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(supersessions);
        ct.ThrowIfCancellationRequested();
        if (supersessions.Count == 0) return 0;
        await using var conn = await factory.OpenAsync(ct).ConfigureAwait(false);
        await using var tx = await conn.BeginTransactionAsync(ct).ConfigureAwait(false);
        var written = await conn.ExecuteAsync(new CommandDefinition(MemoryGraphSql.Supersede,
            supersessions.Select(s => new { id = s.Superseded, engine, by = s.By, at = s.At.ToUniversalTime() }),
            transaction: tx, cancellationToken: ct)).ConfigureAwait(false);
        await tx.CommitAsync(ct).ConfigureAwait(false);
        return written;
    }

/// <inheritdoc />
    public async Task<GraphEndResult> EndAsync(string engine, GraphEnd end, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(end);
        ct.ThrowIfCancellationRequested();
        await using var conn = await factory.OpenAsync(ct).ConfigureAwait(false);
        await using var tx = await conn.BeginTransactionAsync(ct).ConfigureAwait(false);
        var result = await EndInAsync(conn, tx, engine, end, ct).ConfigureAwait(false);
        await tx.CommitAsync(ct).ConfigureAwait(false);
        return result;
    }

    private static async Task<GraphEndResult> EndInAsync(IDbConnection conn, IDbTransaction tx, string engine, GraphEnd end,
        CancellationToken ct)
    {
        var args = new
        {
            id = end.Id, engine, reason = end.Reason, by = end.By, at = end.At.ToUniversalTime(), expected = end.ExpectedRevision,
        };
        var revision = await conn.ExecuteScalarAsync<long?>(new CommandDefinition(MemoryGraphSql.End, args,
            transaction: tx, cancellationToken: ct)).ConfigureAwait(false);
        return revision is { } landed
            ? new GraphEndResult(GraphEndOutcome.Ended, landed)
            : MemoryGraphSql.Classify(await conn.QuerySingleOrDefaultAsync<EndStateRow>(new CommandDefinition(
                MemoryGraphSql.EndState, new { id = end.Id, engine }, transaction: tx, cancellationToken: ct))
                .ConfigureAwait(false), end.ExpectedRevision, end.By);
    }

    /// <inheritdoc />
    public async Task<GraphReceipt?> ReceiptAsync(string engine, string taskKey, string key, DateTimeOffset now,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        await using var conn = await factory.OpenAsync(ct).ConfigureAwait(false);
        return await GraphReceiptSql.ReadAsync(conn, null, engine, taskKey, key, now, ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public Task<GraphKeyed<long>> UpsertKeyedAsync(GraphNodeWrite write, GraphOperationKey key, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(write);
        ArgumentNullException.ThrowIfNull(key);
        return GraphReceiptSql.RunAsync(factory, write.Engine, key, held => held.NodeId, async (conn, tx) =>
        {
            var (id, revision, created) = await UpsertInAsync(conn, tx, write, ct).ConfigureAwait(false);
            return (id, new GraphReceiptSql.Effect(id, revision,
                created ? MemoryOperationOutcome.Created : MemoryOperationOutcome.Refreshed));
        }, ct);
    }

    /// <inheritdoc />
    public Task<GraphKeyed<bool>> LinkKeyedAsync(string engine, long from, long to, string kind, double weight,
        GraphOperationKey key, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(key);
        return GraphReceiptSql.RunAsync(factory, engine, key, _ => true, async (conn, tx) =>
        {
            if (from == to) return (false, null);   // a self-edge is never written, so it is never answered
            var totals = await TotalsAsync(conn, engine, ct, tx).ConfigureAwait(false);
            var written = await StrengthenWithinEngineAsync(conn, engine, from, to, kind, weight, totals, ct, tx).ConfigureAwait(false) > 0;
            if (!written) return (false, null);
            var revision = await conn.ExecuteScalarAsync<long>(new CommandDefinition(
                "SELECT revision FROM lyntai_memory_node WHERE id = @from AND engine = @engine", new { from, engine },
                transaction: tx, cancellationToken: ct)).ConfigureAwait(false);
            return (true, new GraphReceiptSql.Effect(from, revision, MemoryOperationOutcome.Applied));
        }, ct);
    }

    /// <inheritdoc />
    public Task<GraphKeyed<GraphConfirmResult>> ConfirmKeyedAsync(string engine, GraphConfirm confirm, GraphOperationKey key,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(confirm);
        ArgumentNullException.ThrowIfNull(key);
        return GraphReceiptSql.RunAsync(factory, engine, key,
            held => new GraphConfirmResult(GraphConfirmOutcome.Unchanged, held.Revision), async (conn, tx) =>
            {
                var result = await ConfirmInAsync(conn, tx, engine, confirm, ct).ConfigureAwait(false);
                return (result, result.Outcome == GraphConfirmOutcome.Stamped
                    ? new GraphReceiptSql.Effect(confirm.Id, result.Revision!.Value, MemoryOperationOutcome.Applied)
                    : (GraphReceiptSql.Effect?)null);
            }, ct);
    }

    /// <inheritdoc />
    public Task<GraphSupersedeResult> SupersedeWithAsync(GraphNodeWrite successor, IReadOnlyList<GraphPredecessor> predecessors,
        string? reason, DateTimeOffset at, GraphOperationKey? key, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(successor);
        ArgumentNullException.ThrowIfNull(predecessors);
        return GraphSupersedeSql.RunAsync(factory, successor, predecessors, reason, at, key,
            (conn, tx) => UpsertInAsync(conn, tx, successor, ct), ct);
    }

    /// <inheritdoc />
    public Task<GraphKeyed<GraphEndResult>> EndKeyedAsync(string engine, GraphEnd end, GraphOperationKey key,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(end);
        ArgumentNullException.ThrowIfNull(key);
        return GraphReceiptSql.RunAsync(factory, engine, key,
            held => new GraphEndResult(GraphEndOutcome.AlreadyEnded, held.Revision), async (conn, tx) =>
            {
                var result = await EndInAsync(conn, tx, engine, end, ct).ConfigureAwait(false);
                return (result, result.Outcome == GraphEndOutcome.Ended
                    ? new GraphReceiptSql.Effect(end.Id, result.Revision!.Value, MemoryOperationOutcome.Applied)
                    : (GraphReceiptSql.Effect?)null);
            }, ct);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<GraphNode>> SeedAsync(string engine, string taskKey, string? scope,
        string? query, int limit, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (limit <= 0) return []; // asks for nothing — never the dialect's opinion of a negative LIMIT
        await using var conn = await factory.OpenAsync(ct).ConfigureAwait(false);
        var totals = await TotalsAsync(conn, engine, ct).ConfigureAwait(false);
        var args = new
        {
            engine, taskKey, scope, position = totals.Position, ordinal = totals.Ordinal, chars = totals.Chars,
            limit, authoritative = Authoritative,
        };

        // UNCONFINED, matching either indexed column: this FTS table declares `headline, content`, and an
        // authored headline is a summary a caller wrote so the entry could be found by it — words that may
        // appear nowhere in the content. Never confine this to `content` to make the backends agree: the
        // portable guarantee is a MINIMUM, and the other two match headline too.
        var match = FtsQuery.Build(query);
        if (match is not null)
        {
            try
            {
                // Grade, then bm25, unlike every other branch: everything here already matched, so match quality
                // decides within a grade and salience is only a TIEBREAK — a salient POOR match must not displace
                // a strong one. Grade first, so a weak authoritative match is never cut below the slice.
                var fts = new DynamicParameters(args);
                fts.Add("match", match);
                var hits = await SeedQueryAsync(conn, $"""
                    SELECT {MemoryGraphSql.NodeColumns}
                    FROM lyntai_memory_node_fts f JOIN lyntai_memory_node n ON n.id = f.rowid
                    WHERE f.lyntai_memory_node_fts MATCH @match
                      AND n.engine = @engine AND n.task_key = @taskKey
                      AND (@scope IS NULL OR n.scope = @scope)
                    ORDER BY (n.grade = @authoritative) DESC, bm25(f.lyntai_memory_node_fts), n.salience DESC, n.id DESC
                    LIMIT @limit
                    """, fts, totals.EncodedAt, ct).ConfigureAwait(false);

                // The FTS predicate cannot carry the grade carve-out and keep bm25 ordering, so exact facts
                // are fetched separately and merged. Only when the trigram index matched something: with no
                // match we must still fall through to LIKE, and returning exact facts here would skip it.
                if (hits.Count > 0)
                {
                    var exact = await SeedQueryAsync(conn, $"""
                        SELECT {MemoryGraphSql.NodeColumns}
                        FROM lyntai_memory_node n
                        WHERE n.engine = @engine AND n.task_key = @taskKey
                          AND (@scope IS NULL OR n.scope = @scope)
                          AND n.grade = @authoritative
                        ORDER BY n.salience DESC, n.last_recalled_position DESC, n.id DESC
                        LIMIT @limit
                        """, args, totals.EncodedAt, ct).ConfigureAwait(false);

                    return Merge(hits, exact, limit);
                }
                // no trigram hit → fall through to LIKE (covers punctuation-heavy and short queries)
            }
            catch (SqliteException ex)
            {
                _logger.LogWarning(ex, "graph FTS seed failed for {Engine}/{Task}; falling back to LIKE",
                    engine, taskKey);
            }
        }

        if (string.IsNullOrWhiteSpace(query))
            return await SeedQueryAsync(conn, MemoryGraphSql.SeedRecent, args, totals.EncodedAt, ct).ConfigureAwait(false);

        // Term-wise, via the same split the FTS path above uses — so falling back to LIKE degrades the
        // RANKING (a term count instead of bm25) without changing which entries are found.
        var kw = SqliteLike.Clause(query, "n.content", "n.headline");
        var p = new DynamicParameters(args);
        foreach (var (name, value) in kw.Parameters) p.Add(name, value);
        return await SeedQueryAsync(conn, MemoryGraphSql.SeedMatching(kw), p, totals.EncodedAt, ct).ConfigureAwait(false);
    }

    /// <summary>Combine the query's matches with the scope's exact facts, without duplicating a node that is
    /// both.
    /// <para><b>Exact facts get RESERVED capacity, not an append.</b> <paramref name="matched"/> is itself
    /// <c>LIMIT</c>-bound, so appending exact facts after a full page of matches and truncating the tail
    /// would drop every one of them.</para>
    /// <para><b>The gradient is renormalized over the matches alone.</b> <see cref="GraphNode.Relevance"/> is a
    /// per-QUERY rank position, so each of the two queries arrives with its own 1.0-topped gradient; splicing
    /// them would report a fact that matched NOTHING as the best hit. A non-matching exact fact reports
    /// <b>0</b>, the contract's number on every backend.</para>
    /// <para><b>The page is the contract's order: matched exact facts, unmatched exact facts, then associative
    /// matches</b> (<see cref="IMemoryGraphStore.SeedAsync"/>), so a page of unmatched exact facts never displaces
    /// a matched one. <paramref name="matched"/> arrives grade-first, so an exact fact missing from it either
    /// matched nothing or lost its place to a page of exact facts that did.</para></summary>
    private static IReadOnlyList<GraphNode> Merge(IReadOnlyList<GraphNode> matched,
        IReadOnlyList<GraphNode> exact, int limit)
    {
        var matchedIds = matched.Select(n => n.Id).ToHashSet();
        var page = matched.Where(n => n.Grade == MemoryGrade.Authoritative)
            .Concat(exact.Where(n => !matchedIds.Contains(n.Id)))
            .Concat(matched.Where(n => n.Grade != MemoryGrade.Authoritative))
            .Take(limit).ToList();
        var matchCount = page.Count(n => matchedIds.Contains(n.Id));

        // Matched rides beside Relevance on both branches: this read DID ask, so it may answer (D97)
        var rank = 0;
        return
        [
            .. page.Select(node => matchedIds.Contains(node.Id)
                ? node with { Relevance = MemoryRelevance.ByRankPosition(rank++, matchCount), Matched = true }
                : node with { Relevance = MemoryRelevance.ByRankPosition(0, 1, matched: false), Matched = false }),
        ];
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<GraphNeighbour>> NeighboursAsync(string engine, string taskKey,
        GraphNeighbourRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.Ids);
        ct.ThrowIfCancellationRequested();
        if (request.Ids.Count == 0 || request.LimitPerKind <= 0 || request.MaxNeighbours <= 0
            || request.IncludedKinds is { Count: 0 }) return [];

        await using var conn = await factory.OpenAsync(ct).ConfigureAwait(false);
        var totals = await TotalsAsync(conn, engine, ct).ConfigureAwait(false);
        var idList = IdArray(request.Ids);
        var kinds = request.IncludedKinds?.ToList();
        var excluded = request.ExcludedKinds is { Count: > 0 } ex ? ex.ToList() : null;
        var kindFilter = (kinds is null ? "" : " AND e.kind IN @kinds") + (excluded is null ? "" : " AND e.kind NOT IN @excluded");
        // RAW weight and staleness — the engine applies the decay curve and re-ranks; ordering here is a cheap pre-sort.
        // The task filter sits INSIDE the per-kind ranking, so an entry across the boundary costs the cut nothing.
        var rows = await conn.QueryAsync<MemoryNodeRow, MemoryEdgeRow, GraphNeighbour>(
            new CommandDefinition($"""
                SELECT {MemoryGraphSql.NodeColumns},
                       x.from_id AS EdgeFrom, x.kind AS EdgeKind,
                       CAST(x.weight AS REAL) AS EdgeWeight,
                       CAST(@position - x.strengthened_position AS REAL) AS EdgeAge,
                       CAST(@ordinal - x.strengthened_ordinal AS REAL) AS EdgeOrdinalAge,
                       CAST(@chars - x.strengthened_chars AS REAL) AS EdgeVolumeAge,
                       x.strengthened_at AS EdgeStrengthenedAt,
                       (SELECT COUNT(*) FROM lyntai_memory_edge d WHERE d.from_id = x.to_id AND d.kind = x.kind) AS EdgeKindDegree
                FROM (SELECT p.*, ROW_NUMBER() OVER (PARTITION BY p.kind ORDER BY p.weight DESC, p.to_id DESC) AS kind_rank
                      FROM (SELECT e.from_id, e.to_id, e.kind, e.weight, e.strengthened_position, e.strengthened_ordinal,
                                   e.strengthened_chars, e.strengthened_at,
                                   ROW_NUMBER() OVER (PARTITION BY e.to_id, e.kind
                                                      ORDER BY e.weight DESC, e.from_id DESC) AS pair_rank
                            FROM lyntai_memory_edge e
                            JOIN lyntai_memory_node t ON t.id = e.to_id
                            WHERE e.from_id IN (SELECT value FROM json_each(@idList))
                              AND e.to_id NOT IN (SELECT value FROM json_each(@idList))
                              AND t.engine = @engine AND t.task_key = @taskKey{kindFilter}) p
                      WHERE p.pair_rank = 1) x
                JOIN lyntai_memory_node n ON n.id = x.to_id
                WHERE x.kind_rank <= @limitPerKind
                ORDER BY x.weight DESC, n.id DESC, x.kind
                LIMIT @max
                """, new
                {
                    idList, engine, taskKey, kinds, excluded, limitPerKind = request.LimitPerKind,
                    max = request.MaxNeighbours ?? -1, // SQLite reads a negative LIMIT as none
                    position = totals.Position, ordinal = totals.Ordinal, chars = totals.Chars,
                },
                cancellationToken: ct),
            (row, edge) => new GraphNeighbour(row.ToNode(totals.EncodedAt), edge.EdgeFrom, edge.EdgeKind,
                edge.EdgeWeight, edge.EdgeAge,
                EdgeOrdinalAge: edge.EdgeOrdinalAge, EdgeVolumeAge: edge.EdgeVolumeAge,
                EdgeElapsedAge: edge.EdgeStrengthenedAt is { } at
                    ? (totals.EncodedAt - at).TotalDays
                    : 0) { KindDegree = (int)edge.EdgeKindDegree },
            splitOn: "EdgeFrom").ConfigureAwait(false);
        return [.. rows];
    }

    /// <inheritdoc />
    public async Task<GraphConfirmResult> ConfirmAsync(string engine, GraphConfirm confirm, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(confirm);
        ct.ThrowIfCancellationRequested();
        await using var conn = await factory.OpenAsync(ct).ConfigureAwait(false);
        await using var tx = await conn.BeginTransactionAsync(ct).ConfigureAwait(false);
        var result = await ConfirmInAsync(conn, tx, engine, confirm, ct).ConfigureAwait(false);
        await tx.CommitAsync(ct).ConfigureAwait(false);
        return result;
    }

    private static async Task<GraphConfirmResult> ConfirmInAsync(IDbConnection conn, IDbTransaction tx, string engine,
        GraphConfirm confirm, CancellationToken ct)
    {
        var revision = await conn.ExecuteScalarAsync<long?>(new CommandDefinition(MemoryGraphSql.Confirm,
            new { id = confirm.Id, engine, at = confirm.At.ToUniversalTime(), expected = confirm.ExpectedRevision },
            transaction: tx, cancellationToken: ct)).ConfigureAwait(false);
        return revision is { } landed
            ? new GraphConfirmResult(GraphConfirmOutcome.Stamped, landed)
            : MemoryGraphSql.ClassifyConfirm(await conn.QuerySingleOrDefaultAsync<EndStateRow>(new CommandDefinition(
                MemoryGraphSql.EndState, new { id = confirm.Id, engine }, transaction: tx, cancellationToken: ct))
                .ConfigureAwait(false), confirm.ExpectedRevision);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<GraphNode>> DueAsync(string engine, string taskKey, string? scope,
        DateTimeOffset notConfirmedSince, DateTimeOffset now, int limit, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (limit <= 0) return [];
        await using var conn = await factory.OpenAsync(ct).ConfigureAwait(false);
        var totals = await TotalsAsync(conn, engine, ct).ConfigureAwait(false);
        var rows = await conn.QueryAsync<MemoryNodeRow>(new CommandDefinition(MemoryGraphSql.Due, new
        {
            engine, taskKey, scope, since = notConfirmedSince.ToUniversalTime(), now = now.ToUniversalTime(), limit,
            position = totals.Position, ordinal = totals.Ordinal, chars = totals.Chars,
        }, cancellationToken: ct)).ConfigureAwait(false);
        return [.. rows.Select(r => r.ToNode(totals.EncodedAt))];
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<GraphTypedLink>> LinksAmongAsync(string engine, string taskKey,
        IReadOnlyCollection<long> ids, IReadOnlyCollection<string> kinds, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(ids);
        ArgumentNullException.ThrowIfNull(kinds);
        ct.ThrowIfCancellationRequested();
        if (ids.Count == 0 || kinds.Count == 0) return [];
        await using var conn = await factory.OpenAsync(ct).ConfigureAwait(false);
        var idList = IdArray(ids);
        var kindList = kinds.ToList();
        // both ends are checked against the task, so an edge that crosses one is never reported
        var rows = await conn.QueryAsync<TypedLinkRow>(new CommandDefinition("""
            SELECT e.from_id AS FromId, e.to_id AS ToId, e.kind AS Kind
            FROM lyntai_memory_edge e
            JOIN lyntai_memory_node a ON a.id = e.from_id
            JOIN lyntai_memory_node b ON b.id = e.to_id
            WHERE e.from_id IN (SELECT value FROM json_each(@idList))
              AND e.to_id IN (SELECT value FROM json_each(@idList)) AND e.kind IN @kindList
              AND a.engine = @engine AND a.task_key = @taskKey AND b.engine = @engine AND b.task_key = @taskKey
            ORDER BY e.from_id, e.to_id, e.kind
            """, new { idList, kindList, engine, taskKey }, cancellationToken: ct)).ConfigureAwait(false);
        return [.. rows.Select(r => new GraphTypedLink(r.FromId, r.ToId, r.Kind))];
    }

    /// <inheritdoc />
    public async Task<GraphNode?> GetAsync(string engine, long id, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        await using var conn = await factory.OpenAsync(ct).ConfigureAwait(false);
        var totals = await TotalsAsync(conn, engine, ct).ConfigureAwait(false);
        // projected, never scored: a fetch by id asked no relevance question (D97)
        var row = await conn.QuerySingleOrDefaultAsync<MemoryNodeRow>(new CommandDefinition(MemoryGraphSql.NodeById,
            new { id, engine, position = totals.Position, ordinal = totals.Ordinal, chars = totals.Chars },
            cancellationToken: ct)).ConfigureAwait(false);
        return row?.ToNode(totals.EncodedAt);
    }

    /// <inheritdoc />
    public async Task<GraphNode?> PrecedingAsync(string engine, string taskKey, GraphPrecedingRequest request,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        request.ThrowIfIncoherent();
        ct.ThrowIfCancellationRequested();
        await using var conn = await factory.OpenAsync(ct).ConfigureAwait(false);
        var totals = await TotalsAsync(conn, engine, ct).ConfigureAwait(false);
        // by metadata, driven from the side index's (key, value, node_id) order; by scope, from the node scope index
        var pick = request.MetadataKey is null
            ? """
              SELECT MAX(x.id) FROM lyntai_memory_node x
              WHERE x.engine = @engine AND x.task_key = @taskKey AND x.id < @beforeId AND (@scope IS NULL OR x.scope = @scope)
              """
            : """
              SELECT MAX(m.node_id) FROM lyntai_memory_node_meta m JOIN lyntai_memory_node x ON x.id = m.node_id
              WHERE m.key = @key AND m.value = @value AND m.node_id < @beforeId
                AND x.engine = @engine AND x.task_key = @taskKey AND (@scope IS NULL OR x.scope = @scope)
              """;
        var row = await conn.QuerySingleOrDefaultAsync<MemoryNodeRow>(new CommandDefinition($"""
            SELECT {MemoryGraphSql.NodeColumns} FROM lyntai_memory_node n WHERE n.id = ({pick})
            """, new
            {
                engine, taskKey, beforeId = request.BeforeId, scope = request.Scope, key = request.MetadataKey,
                value = request.MetadataValue, position = totals.Position, ordinal = totals.Ordinal, chars = totals.Chars,
            }, cancellationToken: ct)).ConfigureAwait(false);
        return row?.ToNode(totals.EncodedAt);
    }

    /// <inheritdoc />
    public async Task<int> RemoveEdgesAsync(string engine, string taskKey, string? scope, IReadOnlyCollection<string> kinds,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(kinds);
        ct.ThrowIfCancellationRequested();
        if (kinds.Count == 0) return 0;
        await using var conn = await factory.OpenAsync(ct).ConfigureAwait(false);
        return await conn.ExecuteAsync(new CommandDefinition("""
            DELETE FROM lyntai_memory_edge
            WHERE kind IN @kinds
              AND from_id IN (SELECT id FROM lyntai_memory_node
                              WHERE engine = @engine AND task_key = @taskKey AND (@scope IS NULL OR scope = @scope))
            """, new { engine, taskKey, scope, kinds = kinds.ToList() }, cancellationToken: ct)).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task TouchAsync(string engine, IReadOnlyCollection<GraphTouch> touches,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(touches);
        ct.ThrowIfCancellationRequested();
        if (touches.Count == 0) return;

        await using var conn = await factory.OpenAsync(ct).ConfigureAwait(false);
        var totals = await TotalsAsync(conn, engine, ct).ConfigureAwait(false);
        // One transaction: Dapper runs one statement per row, and each autocommits on its own.
        await using var tx = await conn.BeginTransactionAsync(ct).ConfigureAwait(false);
        await TouchAsync(conn, engine, touches, totals, ct, tx).ConfigureAwait(false);
        await tx.CommitAsync(ct).ConfigureAwait(false);
    }

    // The statement itself, over a connection and a totals snapshot the caller owns — so the single-member
    // path and WriteBackAsync run identically and cannot drift into two spellings of one write.
    private static Task TouchAsync(IDbConnection conn, string engine,
        IReadOnlyCollection<GraphTouch> touches, MemoryPositionRow totals, CancellationToken ct,
        IDbTransaction? tx = null) =>
        conn.ExecuteAsync(new CommandDefinition(MemoryGraphSql.Touch, touches.Select(t => new
            {
                t.Id, t.Stability, Difficulty = GraphFinite.Difficulty(t.Difficulty), t.ProvenanceRetrievability, engine,
                position = totals.Position, ordinal = totals.Ordinal, chars = totals.Chars,
                encodedAt = totals.EncodedAt,
            }),
            transaction: tx, cancellationToken: ct));

    /// <inheritdoc />
    public async Task LinkAsync(string engine, long from, long to, string? kind, double weight,
        bool symmetric, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (from == to) return; // a self-edge is never useful and would skew Degree

        await using var conn = await factory.OpenAsync(ct).ConfigureAwait(false);
        var totals = await TotalsAsync(conn, engine, ct).ConfigureAwait(false);
        await using var tx = await conn.BeginTransactionAsync(ct).ConfigureAwait(false);
        await LinkManyAsync(conn, [new GraphEdgeWrite(from, to, kind, weight, symmetric)], totals, ct, tx)
            .ConfigureAwait(false);
        await tx.CommitAsync(ct).ConfigureAwait(false);
    }

    /// <summary>The batched form: ONE connection and ONE position-totals read for every edge, where the
    /// single-edge path pays both per call. Why it is worth overriding, and what an override must keep, is
    /// <see cref="IMemoryGraphStore.LinkManyAsync"/>'s own doc.</summary>
    public async Task LinkManyAsync(string engine, IReadOnlyList<GraphEdgeWrite> edges,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(edges);
        ct.ThrowIfCancellationRequested();
        if (edges.Count == 0) return;

        await using var conn = await factory.OpenAsync(ct).ConfigureAwait(false);
        // ONE snapshot for the whole batch — the correctness half of IMemoryGraphStore.LinkManyAsync.
        var totals = await TotalsAsync(conn, engine, ct).ConfigureAwait(false);
        // ONE transaction: each edge is a statement, and a statement of its own commits on its own — a
        // similarity-linked write of five symmetric edges paid ten commits, which on a corpus-sized graph was
        // most of what a write cost.
        await using var tx = await conn.BeginTransactionAsync(ct).ConfigureAwait(false);
        await LinkManyAsync(conn, edges, totals, ct, tx).ConfigureAwait(false);
        await tx.CommitAsync(ct).ConfigureAwait(false);
    }

    // As with TouchAsync above: the loop over a caller-owned connection and snapshot, so WriteBackAsync
    // reuses it rather than restating it.
    private static async Task LinkManyAsync(IDbConnection conn, IReadOnlyList<GraphEdgeWrite> edges,
        MemoryPositionRow totals, CancellationToken ct, IDbTransaction? tx = null)
    {
        foreach (var e in edges)
        {
            ct.ThrowIfCancellationRequested();
            if (e.From == e.To) continue;   // a self-edge is never useful and would skew Degree
            await StrengthenAsync(conn, e, e.From, e.To, totals, ct, tx).ConfigureAwait(false);
            if (e.Symmetric)
                await StrengthenAsync(conn, e, e.To, e.From, totals, ct, tx).ConfigureAwait(false);
        }
    }

    /// <summary>The whole write-back on ONE connection and ONE position-totals read, where the three
    /// separate calls paid three opens and two reads. Each part's SQL is the same statement its own member
    /// runs — the saving is the fixed costs, never the writes.</summary>
    public async Task WriteBackAsync(string engine, GraphWriteBack work, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(work);
        ct.ThrowIfCancellationRequested();
        if (work.Touches.Count == 0 && work.Edges.Count == 0 && work.Reviews.Count == 0) return;

        await using var conn = await factory.OpenAsync(ct).ConfigureAwait(false);
        // Scoped rather than hoisted: these two are the only parts that read the position, so a
        // reviews-only write-back pays for no totals read at all.
        if (work.Touches.Count > 0 || work.Edges.Count > 0)
        {
            var totals = await TotalsAsync(conn, engine, ct).ConfigureAwait(false);
            // The touches and the edges commit together: a recall's write-back was one commit per touched
            // row and per edge, and the reviews below stay outside it so a broken log costs neither.
            await using var tx = await conn.BeginTransactionAsync(ct).ConfigureAwait(false);
            if (work.Touches.Count > 0)
                await TouchAsync(conn, engine, work.Touches, totals, ct, tx).ConfigureAwait(false);
            if (work.Edges.Count > 0)
                await LinkManyAsync(conn, work.Edges, totals, ct, tx).ConfigureAwait(false);
            await tx.CommitAsync(ct).ConfigureAwait(false);
        }

        // LAST by contract — see IMemoryGraphStore.WriteBackAsync: a broken log must cost neither of the above
        if (work.Reviews.Count > 0)
            await RecordReviewsAsync(conn, engine, work.Reviews, work.ReviewLogCap, ct).ConfigureAwait(false);
    }

    private static Task<int> StrengthenAsync(IDbConnection conn, GraphEdgeWrite e, long from, long to,
        MemoryPositionRow totals, CancellationToken ct, IDbTransaction? tx = null) =>
        conn.ExecuteAsync(new CommandDefinition(MemoryGraphSql.StrengthenEdge,
            new
            {
                from, to, kind = e.Kind ?? "", weight = GraphFinite.Weight(e.Weight), accumulate = e.Accumulate ? 1 : 0,
                connects = e.Connects is { } c ? (c ? 1 : 0) : (int?)null, position = totals.Position, ordinal = totals.Ordinal,
                chars = totals.Chars, at = totals.EncodedAt,
            }, transaction: tx, cancellationToken: ct));

    private static Task<int> StrengthenWithinEngineAsync(IDbConnection conn, string engine, long from, long to, string kind,
        double weight, MemoryPositionRow totals, CancellationToken ct, IDbTransaction? tx = null) =>
        conn.ExecuteAsync(new CommandDefinition(MemoryGraphSql.StrengthenEdgeWithinEngine,
            new
            {
                engine, from, to, kind, weight = GraphFinite.Weight(weight), accumulate = 1, connects = 1, position = totals.Position,
                ordinal = totals.Ordinal, chars = totals.Chars, at = totals.EncodedAt,
            }, transaction: tx, cancellationToken: ct));

    /// <inheritdoc />
    public async Task<int> PruneAsync(string engine, string taskKey, string? scope,
        double? maxAgeOverStability, TimeSpan? olderThan, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var cut = maxAgeOverStability;
        var createdBefore = olderThan is null ? (DateTimeOffset?)null : _clock() - olderThan.Value;
        await using var conn = await factory.OpenAsync(ct).ConfigureAwait(false);
        var position = (await TotalsAsync(conn, engine, ct).ConfigureAwait(false)).Position;
        return await conn.ExecuteAsync(new CommandDefinition(MemoryGraphSql.Prune(AgeOverStability),
            new { engine, taskKey, scope, cut, createdBefore, position, authoritative = Authoritative },
            cancellationToken: ct)).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<int> DeleteAsync(string engine, IReadOnlyCollection<long> ids, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(ids);
        ct.ThrowIfCancellationRequested();
        if (ids.Count == 0) return 0;
        await using var conn = await factory.OpenAsync(ct).ConfigureAwait(false);
        // edges go with the nodes through ON DELETE CASCADE, as MemoryGraphSql.Prune says
        return await conn.ExecuteAsync(new CommandDefinition("""
            DELETE FROM lyntai_memory_node WHERE engine = @engine AND id IN (SELECT value FROM json_each(@ids))
            """, new { engine, ids = IdArray(ids) }, cancellationToken: ct)).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<long>> DeleteIfUnchangedAsync(string engine, IReadOnlyCollection<GraphNode> judged,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(judged);
        ct.ThrowIfCancellationRequested();
        if (judged.Count == 0) return [];
        await using var conn = await factory.OpenAsync(ct).ConfigureAwait(false);
        // BEGIN IMMEDIATE: the write lock is held from the first read, so nothing lands between the judgement and the delete
        await using var tx = await conn.BeginTransactionAsync(ct).ConfigureAwait(false);
        var totals = await TotalsAsync(conn, engine, ct, tx).ConfigureAwait(false);
        var ids = new List<long>();
        foreach (var node in judged.DistinctBy(n => n.Id))
        {
            var row = await conn.QuerySingleOrDefaultAsync<MemoryNodeRow>(new CommandDefinition(MemoryGraphSql.NodeById,
                new { id = node.Id, engine, position = totals.Position, ordinal = totals.Ordinal, chars = totals.Chars },
                transaction: tx, cancellationToken: ct)).ConfigureAwait(false);
            if (row?.ToNode(totals.EncodedAt) is { } now && IConditionalDeleteMemoryGraphStore.Unchanged(node, now)) ids.Add(node.Id);
        }
        if (ids.Count > 0)
            await conn.ExecuteAsync(new CommandDefinition("""
                DELETE FROM lyntai_memory_node WHERE engine = @engine AND id IN (SELECT value FROM json_each(@ids))
                """, new { engine, ids = IdArray(ids) }, transaction: tx, cancellationToken: ct)).ConfigureAwait(false);
        await tx.CommitAsync(ct).ConfigureAwait(false);
        return ids;
    }

    // An id list travels as ONE JSON parameter: `IN @ids` expands to a parameter per id, which SQLite refuses past
    // its bound-variable limit.
    private static string IdArray(IEnumerable<long> ids) =>
        "[" + string.Join(',', ids.Select(i => i.ToString(System.Globalization.CultureInfo.InvariantCulture))) + "]";

    /// <inheritdoc />
    public async Task ForgetAsync(string engine, string taskKey, string? scope,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        await using var conn = await factory.OpenAsync(ct).ConfigureAwait(false);
        await conn.ExecuteAsync(new CommandDefinition(MemoryGraphSql.Forget,
            new { engine, taskKey, scope }, cancellationToken: ct)).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task RecordReviewsAsync(string engine, IReadOnlyCollection<MemoryReviewWrite> reviews,
        int cap, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(reviews);
        ct.ThrowIfCancellationRequested();
        if (reviews.Count == 0) return;

        await using var conn = await factory.OpenAsync(ct).ConfigureAwait(false);
        await RecordReviewsAsync(conn, engine, reviews, cap, ct).ConfigureAwait(false);
    }

    // ONE call site on purpose: the pacing counter is INSTANCE state, so a second copy of the AddOrUpdate
    // would advance it twice and trim at double the cadence MemoryReviewLogPacing sets.
    private async Task RecordReviewsAsync(IDbConnection conn, string engine,
        IReadOnlyCollection<MemoryReviewWrite> reviews, int cap, CancellationToken ct)
    {
        var effectiveCap = Math.Max(0, cap);
        var now = _clock();
        await conn.ExecuteAsync(new CommandDefinition(MemoryGraphSql.InsertReview,
            reviews.Select(r => new
            {
                engine, now, r.NodeId, batchId = r.BatchId.ToString(), r.PreAge, r.PreStability,
                PreDifficulty = GraphFinite.Difficulty(r.PreDifficulty), r.PreStrength, r.PreStrengthAge, r.ReviewGrade, r.PostStability,
                PostDifficulty = GraphFinite.Difficulty(r.PostDifficulty),
                r.ProvenanceRetrievability,
                // a nullable bool must reach SQLite as 1/0/NULL — the three states are load-bearing, so
                // this is written out rather than left to the mapper's default handling
                Verified = r.Verified is null ? (long?)null : r.Verified.Value ? 1L : 0L,
            }),
            cancellationToken: ct)).ConfigureAwait(false);

        // the in-process counter alone decides whether THIS batch trims (MemoryReviewLogPacing), so the trim —
        // the one operation with a real cost — runs roughly once every TrimInterval rows
        var before = 0L;
        _reviewCounters.AddOrUpdate(engine, reviews.Count,
            (_, existing) => { before = existing; return existing + reviews.Count; });
        if (MemoryReviewLogPacing.CrossesBoundary(before, reviews.Count, effectiveCap))
            await conn.ExecuteAsync(new CommandDefinition(MemoryGraphSql.TrimReviews,
                new { engine, cap = effectiveCap }, cancellationToken: ct)).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<MemoryReview>> ReviewsAsync(string engine, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        await using var conn = await factory.OpenAsync(ct).ConfigureAwait(false);
        var rows = (await conn.QueryAsync<ReviewRow>(new CommandDefinition(MemoryGraphSql.Reviews,
            new { engine }, cancellationToken: ct)).ConfigureAwait(false)).AsList();
        return [.. rows.Select(r => r.ToReview(r.Verified is null ? null : r.Verified != 0))];
    }

    /// <inheritdoc />
    public async Task RecordSubjectsAsync(string engine, long nodeId, IReadOnlyCollection<string> subjects,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(subjects);
        ct.ThrowIfCancellationRequested();
        // MemorySubject.Canonicalize is the ONE normalization, shared with every backend and any BYO store
        var rows = MemorySubject.Canonicalize(subjects);
        await using var conn = await factory.OpenAsync(ct).ConfigureAwait(false);
        // one transaction: a replace is a delete and an insert, and a fault or a cancel between the two would
        // leave the node with no subjects at all
        await using var tx = await conn.BeginTransactionAsync(ct).ConfigureAwait(false);

        await conn.ExecuteAsync(new CommandDefinition(MemoryGraphSql.DeleteSubjects,
            new { engine, nodeId }, tx, cancellationToken: ct)).ConfigureAwait(false);
        if (rows.Count > 0)
            await conn.ExecuteAsync(new CommandDefinition(MemoryGraphSql.InsertSubject,
                rows.Select(subject => new { engine, nodeId, subject }), tx, cancellationToken: ct)).ConfigureAwait(false);
        await tx.CommitAsync(ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<MemoryGraphCounts> CountAsync(string engine, string taskKey, string? scope,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        await using var conn = await factory.OpenAsync(ct).ConfigureAwait(false);
        var (entries, authoritative, links, subjects) = await conn.QuerySingleAsync<(long, long, long, long)>(
            new CommandDefinition(MemoryGraphSql.Counts,
                new { engine, taskKey, scope, authoritative = Authoritative }, cancellationToken: ct))
            .ConfigureAwait(false);
        return new((int)entries, (int)authoritative, (int)links, (int)subjects);
    }

    /// <inheritdoc />
    public async Task<MemoryGraphExport> ExportAsync(string engine, string taskKey, string? scope,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        await using var conn = await factory.OpenAsync(ct).ConfigureAwait(false);
        // one transaction, so the three reads see one snapshot
        await using var tx = await conn.BeginTransactionAsync(ct).ConfigureAwait(false);
        var totals = await TotalsAsync(conn, engine, ct, tx).ConfigureAwait(false);
        var args = new { engine, taskKey, scope, position = totals.Position, ordinal = totals.Ordinal, chars = totals.Chars };
        var nodes = await conn.QueryAsync<MemoryNodeRow>(new CommandDefinition(MemoryGraphSql.ExportNodes, args,
            transaction: tx, cancellationToken: ct)).ConfigureAwait(false);
        var links = await conn.QueryAsync<MemoryLinkRow>(new CommandDefinition(MemoryGraphSql.ExportLinks, args,
            transaction: tx, cancellationToken: ct)).ConfigureAwait(false);
        var subjects = await conn.QueryAsync<(long NodeId, string Subject)>(new CommandDefinition(
            MemoryGraphSql.ExportSubjects, args, transaction: tx, cancellationToken: ct)).ConfigureAwait(false);
        await tx.CommitAsync(ct).ConfigureAwait(false);
        return new MemoryGraphExport([.. nodes.Select(n => n.ToNode(totals.EncodedAt))],
            [.. links.Select(l => l.ToLink(totals.EncodedAt))],
            subjects.GroupBy(s => s.NodeId).ToDictionary(g => g.Key, g => (IReadOnlyList<string>)g.Select(s => s.Subject).ToList()));
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<GraphNodeImportResult>> ImportNodesAsync(string engine, string taskKey,
        IReadOnlyList<GraphNodeImport> nodes, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(engine);
        ArgumentNullException.ThrowIfNull(nodes);
        ct.ThrowIfCancellationRequested();
        if (nodes.Count == 0) return [];
        var now = _clock();
        await using var conn = await factory.OpenAsync(ct).ConfigureAwait(false);
        await using var tx = await conn.BeginTransactionAsync(ct).ConfigureAwait(false);
        await conn.ExecuteAsync(new CommandDefinition(MemoryGraphSql.EnsurePosition, new { engine, now },
            transaction: tx, cancellationToken: ct)).ConfigureAwait(false);
        var head = await TotalsAsync(conn, engine, ct, tx).ConfigureAwait(false);

        var results = new List<GraphNodeImportResult>(nodes.Count);
        foreach (var node in nodes)
        {
            ct.ThrowIfCancellationRequested();
            var hash = MemoryContentKey.Of(node.Content);
            // DO NOTHING: a held identity keeps every column it has (IPortableMemoryGraphStore.ImportNodesAsync)
            var id = await conn.ExecuteScalarAsync<long?>(new CommandDefinition("""
                INSERT INTO lyntai_memory_node
                    (engine, task_key, scope, headline, content, content_hash, grade, metadata, signals, salience,
                     created_at, last_recalled_position, recall_count, stability, difficulty,
                     encoding_ordinal, encoding_chars, encoding_at,
                     provenance_retrievability, provenance_salience, valid_from, valid_to, superseded_at, ended_reason,
                     recheck, confirmed_at)
                VALUES (@engine, @taskKey, @scope, @headline, @content, @hash, @grade, @metadata, @signals, @salience,
                        @createdAt, @position, @recallCount, @stability, @difficulty, @ordinal, @chars, @at,
                        @provenanceRetrievability, @provenanceSalience, @validFrom, @validTo, @supersededAt, @endedReason,
                        @recheck, @confirmedAt)
                ON CONFLICT(engine, task_key, scope, content_hash) DO NOTHING
                RETURNING id
                """, ImportArgs(engine, taskKey, node, hash, head), transaction: tx, cancellationToken: ct)).ConfigureAwait(false);
            if (id is { } inserted)
            {
                await conn.ExecuteAsync(new CommandDefinition(MemoryGraphSql.InsertSubject,
                    MemorySubject.Canonicalize(node.Subjects).Select(subject => new { engine, nodeId = inserted, subject }),
                    transaction: tx, cancellationToken: ct)).ConfigureAwait(false);
                results.Add(new GraphNodeImportResult(inserted, true));
            }
            else
                results.Add(new GraphNodeImportResult(await conn.ExecuteScalarAsync<long>(new CommandDefinition(
                    MemoryGraphSql.NodeIdByIdentity, new { engine, taskKey, scope = node.Scope, hash },
                    transaction: tx, cancellationToken: ct)).ConfigureAwait(false), false));
        }
        await tx.CommitAsync(ct).ConfigureAwait(false);
        return results;
    }

    // the parameters both import statements bind, with every age re-anchored through the ONE shared rule
    private static object ImportArgs(string engine, string taskKey, GraphNodeImport node, string hash,
        MemoryPositionRow head) => new
    {
        engine, taskKey, scope = node.Scope, headline = node.Headline, content = node.Content, hash,
        grade = (int)node.Grade, metadata = CuratedMetadataJson.Serialize(node.Metadata),
        signals = MemorySignalsJson.Serialize(node.Signals), salience = MemorySignals.Salience(node.Signals),
        createdAt = node.CreatedAt.ToUniversalTime(), recallCount = node.RecallCount, stability = node.Stability,
        difficulty = GraphFinite.Difficulty(node.Difficulty),
        position = MemoryGraphAnchor.Behind(head.Position, node.Age),
        ordinal = MemoryGraphAnchor.Behind(head.Ordinal, node.OrdinalAge),
        chars = MemoryGraphAnchor.Behind(head.Chars, node.VolumeAge),
        at = MemoryGraphAnchor.Behind(head.EncodedAt, node.ElapsedAge),
        provenanceRetrievability = node.ProvenanceRetrievability, provenanceSalience = node.ProvenanceSalience,
        validFrom = node.ValidFrom?.ToUniversalTime(), validTo = node.ValidTo?.ToUniversalTime(),
        supersededAt = node.SupersededAt?.ToUniversalTime(), endedReason = node.EndedReason,
        recheck = node.Recheck, confirmedAt = node.ConfirmedAt?.ToUniversalTime(),
    };

    /// <inheritdoc />
    public async Task<int> ImportLinksAsync(string engine, IReadOnlyList<GraphLink> links,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(links);
        ct.ThrowIfCancellationRequested();
        if (links.Count == 0) return 0;
        await using var conn = await factory.OpenAsync(ct).ConfigureAwait(false);
        await using var tx = await conn.BeginTransactionAsync(ct).ConfigureAwait(false);
        var head = await TotalsAsync(conn, engine, ct, tx).ConfigureAwait(false);
        var written = await conn.ExecuteAsync(new CommandDefinition(MemoryGraphSql.ImportLink,
            links.Where(l => l.From != l.To).Select(l => new
            {
                engine, from = l.From, to = l.To, kind = l.Kind ?? "", weight = GraphFinite.Weight(l.Weight), connects = l.Connects ? 1 : 0,
                position = MemoryGraphAnchor.Behind(head.Position, l.Age),
                ordinal = MemoryGraphAnchor.Behind(head.Ordinal, l.OrdinalAge),
                chars = MemoryGraphAnchor.Behind(head.Chars, l.VolumeAge),
                at = MemoryGraphAnchor.Behind(head.EncodedAt, l.ElapsedAge),
            }), transaction: tx, cancellationToken: ct)).ConfigureAwait(false);
        await tx.CommitAsync(ct).ConfigureAwait(false);
        return written;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<string>> KnownSubjectsAsync(string engine, string taskKey, string? scope,
        int limit, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (limit <= 0) return [];

        await using var conn = await factory.OpenAsync(ct).ConfigureAwait(false);
        // most-used first: a handle several facts already share is the one worth reusing, and it is what a
        // bounded list should spend its room on
        var rows = await conn.QueryAsync<string>(new CommandDefinition("""
            SELECT subject FROM lyntai_memory_subject
            WHERE engine = @engine AND task_key = @taskKey AND (@scope IS NULL OR scope = @scope)
            GROUP BY subject ORDER BY COUNT(*) DESC, subject LIMIT @limit
            """, new { engine, taskKey, scope, limit }, cancellationToken: ct)).ConfigureAwait(false);
        return [.. rows];
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<long>> NodesBySubjectAsync(string engine, string taskKey, string? scope,
        string subject, int limit, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (!MemorySubject.IsUsable(subject) || limit <= 0) return [];

        await using var conn = await factory.OpenAsync(ct).ConfigureAwait(false);
        var rows = await conn.QueryAsync<long>(new CommandDefinition("""
            SELECT s.node_id
            FROM lyntai_memory_subject s
            JOIN lyntai_memory_node n ON n.id = s.node_id
            WHERE s.engine = @engine AND s.subject = @subject AND s.task_key = @taskKey
              AND (@scope IS NULL OR s.scope = @scope)
            ORDER BY s.node_id DESC
            LIMIT @limit
            """,
            // the same normalization the write applied, so a lookup can never miss a handle it stored
            new { engine, subject = MemorySubject.Normalize(subject), taskKey, scope, limit },
            cancellationToken: ct)).ConfigureAwait(false);
        return [.. rows];
    }

    private static async Task<MemoryPositionRow> TotalsAsync(IDbConnection conn, string engine, CancellationToken ct,
        IDbTransaction? tx = null) =>
        await conn.QuerySingleOrDefaultAsync<MemoryPositionRow>(new CommandDefinition(MemoryGraphSql.Totals,
            new { engine }, transaction: tx, cancellationToken: ct)).ConfigureAwait(false)
        ?? new MemoryPositionRow { EncodedAt = DateTimeOffset.UnixEpoch };

    // Every caller is a SEED, which asked: the substring query selects `Matched` per row, and a query that
    // does not select it matched everything it returned (D97). MemoryRelevance.ByRankPosition is the ONE
    // gradient rule, shared with the Postgres twin and with Merge.
    private static async Task<IReadOnlyList<GraphNode>> SeedQueryAsync(IDbConnection conn, string sql,
        object parameters, DateTimeOffset encodedAt, CancellationToken ct)
    {
        var rows = (await conn.QueryAsync<MemoryNodeRow>(
            new CommandDefinition(sql, parameters, cancellationToken: ct)).ConfigureAwait(false)).AsList();
        return [.. rows.Select((row, i) => row.ToNode(encodedAt) with
        {
            Relevance = MemoryRelevance.ByRankPosition(i, rows.Count, row.Matched),
            Matched = row.Matched ?? true,
        })];
    }

    /// <summary>This backend's half of a review row: the thirteen shared columns come from
    /// <see cref="MemoryReviewRow"/>, and only <see cref="Verified"/> is declared here — SQLite has no
    /// boolean, so the tri-state arrives as <c>1</c>/<c>0</c>/NULL and is typed <c>long?</c>. The distinction
    /// between "judged not relevant" and "never judged" is load-bearing (see
    /// <see cref="MemoryReviewWrite.Verified"/>).</summary>
    private sealed class ReviewRow : MemoryReviewRow
    {
        public long? Verified { get; set; }
    }
}
