using System.Collections.Concurrent;
using System.Data;
using Dapper;
using Lyntai.Memory;
using Lyntai.Storage.Relational;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Lyntai.Storage.Postgres;

/// <summary>PostgreSQL <see cref="IMemoryGraphStore"/> over <c>lyntai_memory_node</c> +
/// <c>lyntai_memory_edge</c>, with substring recall through the <c>pg_trgm</c> GIN index.
/// <para><b>What the SQLite twin can share, it does</b>: the row types, the projection to
/// <see cref="GraphNode"/> and every portable statement live once in <see cref="MemoryNodeRow"/> and
/// <see cref="MemoryGraphSql"/> (<c>docs/DECISIONS.md</c> D77). What stays here is what the dialect forces:
/// <c>GREATEST</c>, <c>= ANY(@ids)</c>, <c>::jsonb</c>, <c>COLLATE "C"</c> and the two-pass <c>ILIKE</c> seed.</para>
/// <para><b>Age is a subtraction, not a duration</b>, and <b>the decay curve is never evaluated here</b>.
/// What the age marks mean is <see cref="MemoryNodeRow"/>'s, once.</para>
/// <para>Recall matches the query term-wise through <see cref="SearchTerms"/> and orders by GRADE, then by
/// how many terms matched, then by recency; the RANKING within that is backend-specific (a term count here),
/// WHICH entries are found is not. <b>Grade leads</b> because authoritative material is admitted
/// unconditionally: a recency-led ordering would let the candidate <c>LIMIT</c> cut the quietest exact fact
/// before the engine ranked anything, so an admitted non-match lands near the HEAD of this store's row ORDER
/// — backend-specific by <see cref="IMemoryGraphStore.SeedAsync"/>, and a different thing from the
/// <see cref="GraphNode.Relevance"/> reported for it (<see cref="MemoryRelevance.ByRankPosition"/>).</para></summary>
/// <param name="factory">Connection factory.</param>
/// <param name="logger">Optional.</param>
/// <param name="clock">Time source for the audit timestamps; null takes the system clock.</param>
public sealed class PostgresMemoryGraphStore(
    IDbConnectionFactory factory,
    ILogger<PostgresMemoryGraphStore>? logger = null,
    Func<DateTimeOffset>? clock = null) : ICountableMemoryGraphStore, IPortableMemoryGraphStore, IConfirmableMemoryGraphStore,
    ITypedLinkMemoryGraphStore, ISupersedingMemoryGraphStore, IConditionalDeleteMemoryGraphStore
{
    private readonly ILogger _logger = logger ?? NullLogger<PostgresMemoryGraphStore>.Instance;
    private readonly Func<DateTimeOffset> _clock = clock ?? (() => DateTimeOffset.UtcNow);
    // Per-engine review-write counters for MemoryReviewLogPacing — in-process only, never persisted (a SOFT
    // cap). Concurrent: this store makes no single-writer guarantee across calls.
    private readonly ConcurrentDictionary<string, long> _reviewCounters = new(StringComparer.Ordinal);

    // GREATEST guards a zero stability: dividing by zero raises here rather than yielding NULL as it does
    // on SQLite, but the guard is what keeps both backends agreeing instead of one erroring. PruneAsync's
    // alone: seeding applies no faintness bound at all (IMemoryGraphStore.SeedAsync).
    private const string AgeOverStability =
        "(@position - n.last_recalled_position) / GREATEST(n.stability, "
        + MemoryGraphSql.MinimumStability + ")";

    // Bound as a parameter, never a literal: MemoryGrade is Inherit=0, Associative=1, Authoritative=2, so
    // a hand-written "grade = 1" silently means the OPPOSITE of what it reads like.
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
    // entry: a refresh that changes nothing keeps revision 0, so the revision cannot say. A refreshed row carries this transaction
    // as its xmax, which is how the RETURNING tells the two apart.
    private async Task<(long Id, long Revision, bool Created)> UpsertInAsync(IDbConnection conn, IDbTransaction tx, GraphNodeWrite write,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(write.Engine); // the same refusal on every backend: SQLite would store a NULL engine
        var hash = MemoryContentKey.Of(write.Content);
        var metadata = CuratedMetadataJson.Serialize(write.Metadata);
        // NULL, not "{}", for an empty bag — the DO UPDATE SET below reads NULL as "no opinion" and keeps
        // the stored signals. See GraphNodeWrite.Signals.
        var signals = MemorySignalsJson.Serialize(write.Signals);
        // The COERCED salience the database sorts on — MemorySignals.Salience also carries the non-finite
        // guard, and on this backend an unguarded NaN is bound silently and then sorts ABOVE every number.
        var salience = MemorySignals.Salience(write.Signals);
        // Difficulty has a second writer (TouchAsync), so only a bag that NAMES one overwrites it —
        // MemoryDecayState.Difficulty.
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

        // The SET clauses are the SQLite twin's, commented there; ::jsonb is this dialect's own (Npgsql binds
        // a string as text, which a jsonb column refuses).
        return await conn.QuerySingleAsync<(long Id, long Revision, bool Created)>(new CommandDefinition("""
            INSERT INTO lyntai_memory_node
                (engine, task_key, scope, headline, content, content_hash, grade, metadata, signals, salience,
                 created_at, last_recalled_position, recall_count, stability, difficulty,
                 encoding_ordinal, encoding_chars, encoding_at,
                 provenance_retrievability, provenance_salience, valid_from, valid_to, recheck)
            VALUES (@engine, @taskKey, @scope, @headline, @content, @hash, @grade, @metadata, @signals::jsonb, @salience,
                    @now, @position, 0, @stability, @difficulty, @ordinal, @chars, @now,
                    @provenanceRetrievability, @provenanceSalience,
                    COALESCE(@validFrom::timestamptz, @validFromIfUnset::timestamptz), @validTo::timestamptz, @recheck)
            ON CONFLICT (engine, task_key, scope, content_hash)
                DO UPDATE SET last_recalled_position = @position,
                              headline = CASE WHEN @headlineStated THEN @headline ELSE lyntai_memory_node.headline END,
                              grade = CASE WHEN @gradeStated THEN @grade ELSE lyntai_memory_node.grade END,
                              signals = COALESCE(@signals::jsonb, lyntai_memory_node.signals),
                              metadata = CASE WHEN @keepMetadata THEN lyntai_memory_node.metadata
                                              ELSE COALESCE(@metadata, lyntai_memory_node.metadata) END,
                              salience = CASE WHEN @signals::jsonb IS NULL THEN lyntai_memory_node.salience ELSE @salience END,
                              difficulty = CASE WHEN @hasDifficultySignal THEN @difficulty ELSE lyntai_memory_node.difficulty END,
                              provenance_salience = CASE WHEN @signals::jsonb IS NULL THEN lyntai_memory_node.provenance_salience
                                                          ELSE @provenanceSalience END,
                              valid_from = CASE WHEN lyntai_memory_node.ended_reason IS NULL
                                                THEN COALESCE(@validFrom::timestamptz, lyntai_memory_node.valid_from,
                                                              @validFromIfUnset::timestamptz)
                                                ELSE lyntai_memory_node.valid_from END,
                              valid_to = CASE WHEN lyntai_memory_node.ended_reason IS NULL
                                              THEN COALESCE(@validTo::timestamptz, lyntai_memory_node.valid_to)
                                              ELSE lyntai_memory_node.valid_to END,
                              revision = lyntai_memory_node.revision + CASE WHEN
                                     (@headlineStated AND @headline IS DISTINCT FROM lyntai_memory_node.headline)
                                  OR (@gradeStated AND @grade IS DISTINCT FROM lyntai_memory_node.grade)
                                  OR (NOT @keepMetadata AND @metadata IS NOT NULL
                                      AND @metadata IS DISTINCT FROM lyntai_memory_node.metadata)
                                  OR (lyntai_memory_node.ended_reason IS NULL AND (
                                         COALESCE(@validFrom::timestamptz, lyntai_memory_node.valid_from, @validFromIfUnset::timestamptz)
                                             IS DISTINCT FROM lyntai_memory_node.valid_from
                                      OR COALESCE(@validTo::timestamptz, lyntai_memory_node.valid_to)
                                             IS DISTINCT FROM lyntai_memory_node.valid_to))
                                  OR (@recheck IS NOT NULL AND @recheck IS DISTINCT FROM lyntai_memory_node.recheck)
                                  THEN 1 ELSE 0 END,
                              -- an ABSENT re-check keeps the stored one, and the stamp is never touched by a refresh
                              recheck = COALESCE(@recheck, lyntai_memory_node.recheck),
                              encoding_ordinal = @ordinal, encoding_chars = @chars, encoding_at = @now
            RETURNING id, revision, (xmax = 0) AS created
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

        if (string.IsNullOrWhiteSpace(query))
            return await SeedQueryAsync(conn, MemoryGraphSql.SeedRecent, args, totals.EncodedAt, ct).ConfigureAwait(false);

        // TWO PASSES, and the second is where the whole cost of CJK correctness is contained. Pass 1 keeps
        // every ILIKE pattern at three characters or more, so pg_trgm's GIN index can serve it; pass 2 adds
        // the two-character terms of a spaceless script, which the index cannot serve — a sequential scan,
        // paid only when the fast pass MATCHED nothing (D55). Most Chinese content words are two characters,
        // so pass 2 is the reason a CJK consumer gets an answer at all.
        // A query with no index-friendly term goes wide at once: pass 1 would match its whole text as one literal,
        // and a node holding that phrase would hide the nodes holding one word.
        var narrow = await SeedByTermsAsync(conn, query, args, totals,
            includeShortTerms: SearchTerms.Extract(query).Count == 0, ct).ConfigureAwait(false);

        // a seed carrying only grade-admitted non-matches is exactly the miss pass 2 is for
        if (narrow.Any(n => n.Matched == true) || !SearchTerms.HasShortSpacelessTerms(query)) return narrow;

        return await SeedByTermsAsync(conn, query, args, totals, includeShortTerms: true, ct).ConfigureAwait(false);
    }

    // One pass of the shared term-wise seed, so both passes are the SAME query differing in one argument.
    private static async Task<IReadOnlyList<GraphNode>> SeedByTermsAsync(IDbConnection conn, string query,
        object args, MemoryPositionRow totals, bool includeShortTerms, CancellationToken ct)
    {
        var kw = SearchTerms.LikeClause(query, ["n.content", "n.headline"], "ILIKE", includeShortTerms: includeShortTerms);
        var p = new DynamicParameters(args);
        foreach (var (name, value) in kw.Parameters) p.Add(name, value);
        return await SeedQueryAsync(conn, MemoryGraphSql.SeedMatching(kw), p, totals.EncodedAt, ct).ConfigureAwait(false);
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
        var idArray = request.Ids.ToArray();
        var kinds = request.IncludedKinds?.ToArray();
        var excluded = request.ExcludedKinds is { Count: > 0 } ex ? ex.ToArray() : null;
        var kindFilter = (kinds is null ? "" : " AND e.kind = ANY(@kinds)") + (excluded is null ? "" : " AND e.kind <> ALL(@excluded)");
        // = ANY / <> ALL over a bound array rather than Dapper's IN expansion: Npgsql binds an array natively. The task
        // filter sits INSIDE the per-kind ranking, so an entry across the boundary costs the cut nothing.
        var rows = await conn.QueryAsync<MemoryNodeRow, MemoryEdgeRow, GraphNeighbour>(
            new CommandDefinition($"""
                SELECT {MemoryGraphSql.NodeColumns},
                       x.from_id AS EdgeFrom, x.kind AS EdgeKind, x.weight AS EdgeWeight,
                       (@position - x.strengthened_position) AS EdgeAge,
                       (@ordinal - x.strengthened_ordinal) AS EdgeOrdinalAge,
                       (@chars - x.strengthened_chars) AS EdgeVolumeAge,
                       x.strengthened_at AS EdgeStrengthenedAt,
                       (SELECT COUNT(*) FROM lyntai_memory_edge d WHERE d.from_id = x.to_id AND d.kind = x.kind) AS EdgeKindDegree
                FROM (SELECT p.*, ROW_NUMBER() OVER (PARTITION BY p.kind ORDER BY p.weight DESC, p.to_id DESC) AS kind_rank
                      FROM (SELECT e.from_id, e.to_id, e.kind, e.weight, e.strengthened_position, e.strengthened_ordinal,
                                   e.strengthened_chars, e.strengthened_at,
                                   ROW_NUMBER() OVER (PARTITION BY e.to_id, e.kind
                                                      ORDER BY e.weight DESC, e.from_id DESC) AS pair_rank
                            FROM lyntai_memory_edge e
                            JOIN lyntai_memory_node t ON t.id = e.to_id
                            WHERE e.from_id = ANY(@idArray) AND e.to_id <> ALL(@idArray)
                              AND t.engine = @engine AND t.task_key = @taskKey{kindFilter}) p
                      WHERE p.pair_rank = 1) x
                JOIN lyntai_memory_node n ON n.id = x.to_id
                WHERE x.kind_rank <= @limitPerKind
                ORDER BY x.weight DESC, n.id DESC, x.kind COLLATE "C"
                LIMIT @max
                """, new
                {
                    idArray, engine, taskKey, kinds, excluded, limitPerKind = (long)request.LimitPerKind,
                    max = (long?)request.MaxNeighbours, // LIMIT NULL is no limit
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
        var idArray = ids.ToArray();
        var kindArray = kinds.ToArray();
        var rows = await conn.QueryAsync<TypedLinkRow>(new CommandDefinition("""
            SELECT e.from_id AS FromId, e.to_id AS ToId, e.kind AS Kind
            FROM lyntai_memory_edge e
            JOIN lyntai_memory_node a ON a.id = e.from_id
            JOIN lyntai_memory_node b ON b.id = e.to_id
            WHERE e.from_id = ANY(@idArray) AND e.to_id = ANY(@idArray) AND e.kind = ANY(@kindArray)
              AND a.engine = @engine AND a.task_key = @taskKey AND b.engine = @engine AND b.task_key = @taskKey
            ORDER BY e.from_id, e.to_id, e.kind
            """, new { idArray, kindArray, engine, taskKey }, cancellationToken: ct)).ConfigureAwait(false);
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
        // by metadata, driven from the side index's (key, left(value, 256), node_id) order; by scope, from the scope index
        var pick = request.MetadataKey is null
            ? """
              SELECT MAX(x.id) FROM lyntai_memory_node x
              WHERE x.engine = @engine AND x.task_key = @taskKey AND x.id < @beforeId AND (@scope IS NULL OR x.scope = @scope)
              """
            : """
              SELECT MAX(m.node_id) FROM lyntai_memory_node_meta m JOIN lyntai_memory_node x ON x.id = m.node_id
              WHERE m.key = @key AND left(m.value, 256) = left(@value, 256) AND m.value = @value AND m.node_id < @beforeId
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
            WHERE kind = ANY(@kinds)
              AND from_id IN (SELECT id FROM lyntai_memory_node
                              WHERE engine = @engine AND task_key = @taskKey AND (@scope IS NULL OR scope = @scope))
            """, new { engine, taskKey, scope, kinds = kinds.ToArray() }, cancellationToken: ct)).ConfigureAwait(false);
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
        // OrderBy is stable, so a node listed twice keeps its touches in the order given; only the order
        // BETWEEN nodes changes — see the note above LinkManyAsync.
        conn.ExecuteAsync(new CommandDefinition(MemoryGraphSql.Touch, touches.OrderBy(t => t.Id).Select(t => new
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
        // ONE transaction: each edge is a statement that commits on its own otherwise, so five symmetric
        // edges paid ten commits and a failure partway left the first ones written.
        await using var tx = await conn.BeginTransactionAsync(ct).ConfigureAwait(false);
        await LinkManyAsync(conn, edges, totals, ct, tx).ConfigureAwait(false);
        await tx.CommitAsync(ct).ConfigureAwait(false);
    }

    // As with TouchAsync above: the loop over a caller-owned connection and snapshot, so WriteBackAsync
    // reuses it rather than restating it.
    //
    // The rows are written in ONE order whatever order the caller listed them in — touches by node id, edges
    // (both directions of a symmetric one) by from_id, to_id, kind — because the transaction holds every row
    // lock to commit, and two batches taking the same rows in opposite orders each wait on the other until
    // the server aborts one. The sort is stable, so a duplicate keeps its place among its own kind and the
    // rows written do not change.
    private static async Task LinkManyAsync(IDbConnection conn, IReadOnlyList<GraphEdgeWrite> edges,
        MemoryPositionRow totals, CancellationToken ct, IDbTransaction? tx = null)
    {
        var directed = edges.Where(e => e.From != e.To)   // a self-edge is never useful and would skew Degree
            .SelectMany(e => e.Symmetric
                ? new[] { (From: e.From, To: e.To, Kind: e.Kind ?? "", Edge: e), (From: e.To, To: e.From, Kind: e.Kind ?? "", Edge: e) }
                : [(From: e.From, To: e.To, Kind: e.Kind ?? "", Edge: e)])
            .OrderBy(e => e.From).ThenBy(e => e.To).ThenBy(e => e.Kind, StringComparer.Ordinal);
        foreach (var (from, to, _, edge) in directed)
        {
            ct.ThrowIfCancellationRequested();
            await StrengthenAsync(conn, edge, from, to, totals, ct, tx).ConfigureAwait(false);
        }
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
        return await conn.ExecuteAsync(new CommandDefinition("""
            DELETE FROM lyntai_memory_node WHERE engine = @engine AND id = ANY(@ids)
            """, new { engine, ids = ids.ToArray() }, cancellationToken: ct)).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<long>> DeleteIfUnchangedAsync(string engine, IReadOnlyCollection<GraphNode> judged,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(judged);
        ct.ThrowIfCancellationRequested();
        if (judged.Count == 0) return [];
        var candidates = judged.DistinctBy(n => n.Id).ToArray();
        await using var conn = await factory.OpenAsync(ct).ConfigureAwait(false);
        await using var tx = await conn.BeginTransactionAsync(ct).ConfigureAwait(false);
        // Every row the delete reads or cascades to is locked NOWAIT first, so this never waits on a writer and is never in a
        // deadlock: writers lock in no one order (a link takes an edge before its entry's key). A lock held means a write is in
        // flight, and the entry is kept for the next prune (D410).
        try
        {
            await conn.ExecuteAsync(new CommandDefinition("""
                SELECT 1 FROM lyntai_memory_position WHERE engine = @engine FOR SHARE NOWAIT;
                SELECT 1 FROM lyntai_memory_node WHERE engine = @engine AND id = ANY(@ids) FOR UPDATE NOWAIT;
                SELECT 1 FROM lyntai_memory_edge WHERE from_id = ANY(@ids) OR to_id = ANY(@ids) FOR UPDATE NOWAIT;
                SELECT 1 FROM lyntai_memory_subject WHERE node_id = ANY(@ids) FOR UPDATE NOWAIT;
                SELECT 1 FROM lyntai_memory_receipt WHERE node_id = ANY(@ids) FOR UPDATE NOWAIT;
                SELECT 1 FROM lyntai_memory_node_meta WHERE node_id = ANY(@ids) FOR UPDATE NOWAIT;
                """, new { engine, ids = candidates.Select(n => n.Id).ToArray() }, transaction: tx, cancellationToken: ct))
                .ConfigureAwait(false);
        }
        catch (Npgsql.PostgresException e) when (e.SqlState == Npgsql.PostgresErrorCodes.LockNotAvailable)
        {
            await tx.RollbackAsync(ct).ConfigureAwait(false);
            return [];
        }
        var totals = await TotalsAsync(conn, engine, ct, tx).ConfigureAwait(false);
        var ids = new List<long>();
        foreach (var node in candidates)
        {
            var row = await conn.QuerySingleOrDefaultAsync<MemoryNodeRow>(new CommandDefinition(MemoryGraphSql.NodeById,
                new { id = node.Id, engine, position = totals.Position, ordinal = totals.Ordinal, chars = totals.Chars },
                transaction: tx, cancellationToken: ct)).ConfigureAwait(false);
            if (row?.ToNode(totals.EncodedAt) is { } now && IConditionalDeleteMemoryGraphStore.Unchanged(node, now)) ids.Add(node.Id);
        }
        if (ids.Count > 0)
            await conn.ExecuteAsync(new CommandDefinition("""
                DELETE FROM lyntai_memory_node WHERE engine = @engine AND id = ANY(@ids)
                """, new { engine, ids = ids.ToArray() }, transaction: tx, cancellationToken: ct)).ConfigureAwait(false);
        await tx.CommitAsync(ct).ConfigureAwait(false);
        return ids;
    }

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
                r.ProvenanceRetrievability, r.Verified,
            }),
            cancellationToken: ct)).ConfigureAwait(false);

        var before = 0L;
        _reviewCounters.AddOrUpdate(engine, reviews.Count,
            (_, existing) => { before = existing; return existing + reviews.Count; });
        if (MemoryReviewLogPacing.CrossesBoundary(before, reviews.Count, effectiveCap))
            await conn.ExecuteAsync(new CommandDefinition(MemoryGraphSql.TrimReviews,
                new { engine, cap = effectiveCap }, cancellationToken: ct)).ConfigureAwait(false);
    }

    /// <summary>The whole write-back on ONE connection and ONE position-totals read, where the three
    /// separate calls paid three opens and two reads — and on a networked backend an open is the expensive
    /// one. Each part's SQL is the same statement its own member runs.</summary>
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
            // The touches and the edges commit together; the reviews below stay outside, so a broken log
            // costs neither.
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

    /// <inheritdoc />
    public async Task<IReadOnlyList<MemoryReview>> ReviewsAsync(string engine, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        await using var conn = await factory.OpenAsync(ct).ConfigureAwait(false);
        var rows = (await conn.QueryAsync<ReviewRow>(new CommandDefinition(MemoryGraphSql.Reviews,
            new { engine }, cancellationToken: ct)).ConfigureAwait(false)).AsList();
        return [.. rows.Select(r => r.ToReview(r.Verified))];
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
        // one transaction, so a fault between the delete and the insert leaves the old set; and one writer per
        // node at a time, since under READ COMMITTED a second delete misses the first's uncommitted insert
        await using var tx = await conn.BeginTransactionAsync(ct).ConfigureAwait(false);
        await conn.ExecuteAsync(new CommandDefinition(
            "SELECT pg_advisory_xact_lock(hashtext('lyntai_subjects:' || @engine || ':' || @nodeId))",
            new { engine, nodeId = nodeId.ToString(System.Globalization.CultureInfo.InvariantCulture) }, tx,
            cancellationToken: ct)).ConfigureAwait(false);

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
    public async Task<IReadOnlyList<string>> KnownSubjectsAsync(string engine, string taskKey, string? scope,
        int limit, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (limit <= 0) return [];

        await using var conn = await factory.OpenAsync(ct).ConfigureAwait(false);
        // COLLATE "C" on the tie-break: the contract is byte order, and under the database's own locale a
        // tied set would TRUNCATE differently here than on the other backends.
        var rows = await conn.QueryAsync<string>(new CommandDefinition("""
            SELECT subject FROM lyntai_memory_subject
            WHERE engine = @engine AND task_key = @taskKey AND (@scope::text IS NULL OR scope = @scope)
            GROUP BY subject ORDER BY COUNT(*) DESC, subject COLLATE "C" LIMIT @limit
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
              AND (@scope::text IS NULL OR s.scope = @scope)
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

    /// <inheritdoc />
    public async Task<MemoryGraphExport> ExportAsync(string engine, string taskKey, string? scope,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        await using var conn = await factory.OpenAsync(ct).ConfigureAwait(false);
        // REPEATABLE READ, so the three reads see one snapshot — READ COMMITTED would give each its own
        await using var tx = await conn.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct).ConfigureAwait(false);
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
            // the SQLite twin's statement; ::jsonb is this dialect's own
            var id = await conn.ExecuteScalarAsync<long?>(new CommandDefinition("""
                INSERT INTO lyntai_memory_node
                    (engine, task_key, scope, headline, content, content_hash, grade, metadata, signals, salience,
                     created_at, last_recalled_position, recall_count, stability, difficulty,
                     encoding_ordinal, encoding_chars, encoding_at,
                     provenance_retrievability, provenance_salience, valid_from, valid_to, superseded_at, ended_reason,
                     recheck, confirmed_at)
                VALUES (@engine, @taskKey, @scope, @headline, @content, @hash, @grade, @metadata, @signals::jsonb, @salience,
                        @createdAt, @position, @recallCount, @stability, @difficulty, @ordinal, @chars, @at,
                        @provenanceRetrievability, @provenanceSalience, @validFrom::timestamptz, @validTo::timestamptz,
                        @supersededAt::timestamptz, @endedReason,
                        @recheck, @confirmedAt::timestamptz)
                ON CONFLICT (engine, task_key, scope, content_hash) DO NOTHING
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

    // Every caller is a SEED, which asked: the substring query selects `Matched` per row, and a query that
    // does not select it matched everything it returned (D97).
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

    /// <summary>This backend's half of a review row: Postgres binds the <c>verified</c> tri-state as a native
    /// <c>bool?</c>, where the SQLite twin must type the same column <c>long?</c>. NULLABLE because "judged not
    /// relevant" and "never judged" are different observations (<see cref="MemoryReviewWrite.Verified"/>).</summary>
    private sealed class ReviewRow : MemoryReviewRow
    {
        public bool? Verified { get; set; }
    }
}
