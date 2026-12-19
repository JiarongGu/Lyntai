using Lyntai.Memory;

namespace Lyntai.Storage.InMemory;

/// <summary>In-process <see cref="IMemoryGraphStore"/> — the zero-dependency default, and the reference
/// implementation the SQL backends are held to by the shared store contract. The file-system store runs the
/// same internal core, so the two cannot drift.
/// <para>Keeps a monotone POSITION per engine, advanced by each write's
/// <see cref="GraphNodeWrite.Advance"/>. An entry's age is how far that position has moved since it was
/// last used — a subtraction, never a duration. Wall-clock timestamps are recorded but feed only
/// <see cref="PruneAsync"/>'s <c>olderThan</c> and auditing.</para>
/// <para>Recall matches any TERM of the query, case-insensitively, using the shared
/// <see cref="SearchTerms"/> split — so a multi-word cue finds the same entries here as on SQLite and
/// Postgres. It orders by GRADE first — authoritative material is admitted unconditionally, and a
/// recency-led ordering would let the candidate limit cut the quietest exact fact before the engine ranked
/// anything — then by how many terms matched, then salience, then recency: the order both SQL substring
/// paths use, so under a limit the candidates are the same ENTRIES. SQLite's full-text path ranks by bm25
/// instead.</para>
/// <para>This store has no relevance SCORE to normalize, so it reports <see cref="GraphNode.Relevance"/>
/// <c>1</c> for anything the query matched and <c>0</c> for a node admitted by the grade carve-out that the
/// query did NOT match (see <see cref="IMemoryGraphStore.SeedAsync"/>). A flat <c>1</c> is what a query-less
/// enumeration reports, where everything matches by definition — never the unconditional answer.</para></summary>
/// <param name="clock">Time source for the audit timestamps; null takes the system clock.</param>
public sealed class InMemoryMemoryGraphStore(Func<DateTimeOffset>? clock = null)
    : ICountableMemoryGraphStore, IPortableMemoryGraphStore, IConfirmableMemoryGraphStore,
        ITypedLinkMemoryGraphStore, ISupersedingMemoryGraphStore, IConditionalDeleteMemoryGraphStore
{
    private readonly MemoryGraphState _graph = new(clock ?? (() => DateTimeOffset.UtcNow));
    private readonly Lock _lock = new();

    /// <inheritdoc />
    public Task<GraphReceipt?> ReceiptAsync(string engine, string taskKey, string key, DateTimeOffset now,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        lock (_lock) return Task.FromResult(_graph.LiveReceipt(engine, taskKey, key, now));
    }

    /// <inheritdoc />
    public Task<GraphKeyed<long>> UpsertKeyedAsync(GraphNodeWrite write, GraphOperationKey key, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(write);
        ArgumentNullException.ThrowIfNull(key);
        ct.ThrowIfCancellationRequested();
        lock (_lock)
        {
            var change = _graph.PlanUpsertKeyed(write, key, out var result);
            _graph.Apply(change);
            return Task.FromResult(result);
        }
    }

    /// <inheritdoc />
    public Task<GraphKeyed<bool>> LinkKeyedAsync(string engine, long from, long to, string kind, double weight,
        GraphOperationKey key, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(key);
        ct.ThrowIfCancellationRequested();
        lock (_lock)
        {
            var change = _graph.PlanLinkKeyed(engine, new GraphEdgeWrite(from, to, kind, weight), key, out var result);
            _graph.Apply(change);
            return Task.FromResult(result);
        }
    }

    /// <inheritdoc />
    public Task<GraphKeyed<GraphConfirmResult>> ConfirmKeyedAsync(string engine, GraphConfirm confirm, GraphOperationKey key,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(confirm);
        ArgumentNullException.ThrowIfNull(key);
        ct.ThrowIfCancellationRequested();
        lock (_lock)
        {
            var change = _graph.PlanConfirmKeyed(engine, confirm, key, out var result);
            _graph.Apply(change);
            return Task.FromResult(result);
        }
    }

    /// <inheritdoc />
    public Task<GraphSupersedeResult> SupersedeWithAsync(GraphNodeWrite successor, IReadOnlyList<GraphPredecessor> predecessors,
        string? reason, DateTimeOffset at, GraphOperationKey? key, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(successor);
        ArgumentNullException.ThrowIfNull(predecessors);
        ct.ThrowIfCancellationRequested();
        lock (_lock)
        {
            var change = _graph.PlanSupersedeWith(successor, predecessors, reason, at, key, out var result);
            _graph.Apply(change);
            return Task.FromResult(result);
        }
    }

    /// <inheritdoc />
    public Task<GraphKeyed<GraphEndResult>> EndKeyedAsync(string engine, GraphEnd end, GraphOperationKey key,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(end);
        ArgumentNullException.ThrowIfNull(key);
        ct.ThrowIfCancellationRequested();
        lock (_lock)
        {
            var change = _graph.PlanEndKeyed(engine, end, key, out var result);
            _graph.Apply(change);
            return Task.FromResult(result);
        }
    }

    /// <inheritdoc />
    public Task<int> SupersedeAsync(string engine, IReadOnlyList<GraphSupersession> supersessions,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(supersessions);
        ct.ThrowIfCancellationRequested();
        lock (_lock)
        {
            var change = _graph.PlanSupersede(engine, supersessions, out var written);
            _graph.Apply(change);
            return Task.FromResult(written);
        }
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<GraphTypedLink>> LinksAmongAsync(string engine, string taskKey, IReadOnlyCollection<long> ids,
        IReadOnlyCollection<string> kinds, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(ids);
        ArgumentNullException.ThrowIfNull(kinds);
        ct.ThrowIfCancellationRequested();
        lock (_lock) return Task.FromResult(_graph.LinksAmong(engine, taskKey, ids, kinds));
    }

    /// <inheritdoc />
    public Task<GraphConfirmResult> ConfirmAsync(string engine, GraphConfirm confirm, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(confirm);
        ct.ThrowIfCancellationRequested();
        lock (_lock)
        {
            var change = _graph.PlanConfirm(engine, confirm, out var result);
            _graph.Apply(change);
            return Task.FromResult(result);
        }
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<GraphNode>> DueAsync(string engine, string taskKey, string? scope,
        DateTimeOffset notConfirmedSince, DateTimeOffset now, int limit, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (limit <= 0) return Task.FromResult<IReadOnlyList<GraphNode>>([]);
        lock (_lock) return Task.FromResult(_graph.Due(engine, taskKey, scope, notConfirmedSince, now, limit));
    }

    /// <inheritdoc />
    public Task<GraphEndResult> EndAsync(string engine, GraphEnd end, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(end);
        ct.ThrowIfCancellationRequested();
        lock (_lock)
        {
            var change = _graph.PlanEnd(engine, end, out var result);
            _graph.Apply(change);
            return Task.FromResult(result);
        }
    }

    /// <inheritdoc />
    public Task<long> UpsertAsync(GraphNodeWrite write, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(write);
        ct.ThrowIfCancellationRequested();
        lock (_lock)
        {
            var change = _graph.PlanUpsert(write);
            _graph.Apply(change);
            return Task.FromResult(change.Nodes[0].After.Id);
        }
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<GraphNode>> SeedAsync(string engine, string taskKey, string? scope,
        string? query, int limit, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        lock (_lock) return Task.FromResult(_graph.Seed(engine, taskKey, scope, query, limit));
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<GraphNeighbour>> NeighboursAsync(string engine, string taskKey,
        GraphNeighbourRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.Ids);
        ct.ThrowIfCancellationRequested();
        lock (_lock) return Task.FromResult(_graph.Neighbours(engine, taskKey, request));
    }

    /// <inheritdoc />
    public Task<GraphNode?> GetAsync(string engine, long id, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        lock (_lock) return Task.FromResult(_graph.Get(engine, id));
    }

    /// <inheritdoc />
    public Task TouchAsync(string engine, IReadOnlyCollection<GraphTouch> touches, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(touches);
        ct.ThrowIfCancellationRequested();
        lock (_lock) _graph.Apply(_graph.PlanTouch(engine, touches));
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task LinkAsync(string engine, long from, long to, string? kind, double weight, bool symmetric,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        lock (_lock) _graph.Apply(_graph.PlanLink(engine, [new GraphEdgeWrite(from, to, kind, weight, symmetric)]));
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<GraphNode?> PrecedingAsync(string engine, string taskKey, GraphPrecedingRequest request,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        request.ThrowIfIncoherent();
        ct.ThrowIfCancellationRequested();
        lock (_lock) return Task.FromResult(_graph.Preceding(engine, taskKey, request));
    }

    /// <inheritdoc />
    public Task<int> RemoveEdgesAsync(string engine, string taskKey, string? scope, IReadOnlyCollection<string> kinds,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(kinds);
        ct.ThrowIfCancellationRequested();
        lock (_lock)
        {
            var change = _graph.PlanRemoveEdges(engine, taskKey, scope, kinds);
            _graph.Apply(change);
            return Task.FromResult(change.RemovedEdges.Count);
        }
    }

    /// <inheritdoc />
    public Task LinkManyAsync(string engine, IReadOnlyList<GraphEdgeWrite> edges, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(edges);
        ct.ThrowIfCancellationRequested();
        lock (_lock) _graph.Apply(_graph.PlanLink(engine, edges));
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<int> PruneAsync(string engine, string taskKey, string? scope,
        double? maxAgeOverStability, TimeSpan? olderThan, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        lock (_lock) return Task.FromResult(Remove(_graph.PruneIds(engine, taskKey, scope, maxAgeOverStability, olderThan)));
    }

    /// <inheritdoc />
    public Task<int> DeleteAsync(string engine, IReadOnlyCollection<long> ids, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(ids);
        ct.ThrowIfCancellationRequested();
        lock (_lock) return Task.FromResult(Remove(_graph.DeleteIds(engine, ids)));
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<long>> DeleteIfUnchangedAsync(string engine, IReadOnlyCollection<GraphNode> judged,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(judged);
        ct.ThrowIfCancellationRequested();
        lock (_lock)
        {
            var ids = _graph.UnchangedIds(engine, judged);
            Remove(ids);
            return Task.FromResult(ids);
        }
    }

    /// <inheritdoc />
    public Task ForgetAsync(string engine, string taskKey, string? scope, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        lock (_lock) Remove(_graph.ForgetIds(engine, taskKey, scope));
        return Task.CompletedTask;
    }

    private int Remove(IReadOnlyList<long> ids)
    {
        _graph.Apply(_graph.PlanRemove(ids));
        return ids.Count;
    }

    /// <inheritdoc />
    public Task RecordReviewsAsync(string engine, IReadOnlyCollection<MemoryReviewWrite> reviews, int cap,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(reviews);
        ct.ThrowIfCancellationRequested();
        lock (_lock) _graph.Apply(_graph.PlanReviews(engine, reviews, cap));
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<MemoryReview>> ReviewsAsync(string engine, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        lock (_lock) return Task.FromResult(_graph.Reviews(engine));
    }

    /// <inheritdoc />
    public Task RecordSubjectsAsync(string engine, long nodeId, IReadOnlyCollection<string> subjects,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(subjects);
        ct.ThrowIfCancellationRequested();
        lock (_lock) _graph.Apply(_graph.PlanSubjects(engine, nodeId, subjects));
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<MemoryGraphCounts> CountAsync(string engine, string taskKey, string? scope,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        lock (_lock) return Task.FromResult(_graph.Count(engine, taskKey, scope));
    }

    /// <inheritdoc />
    public Task<MemoryGraphExport> ExportAsync(string engine, string taskKey, string? scope,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        lock (_lock) return Task.FromResult(_graph.Export(engine, taskKey, scope));
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<GraphNodeImportResult>> ImportNodesAsync(string engine, string taskKey,
        IReadOnlyList<GraphNodeImport> nodes, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(nodes);
        ct.ThrowIfCancellationRequested();
        lock (_lock)
        {
            var (change, results) = _graph.PlanImportNodes(engine, taskKey, nodes);
            _graph.Apply(change);
            return Task.FromResult(results);
        }
    }

    /// <inheritdoc />
    public Task<int> ImportLinksAsync(string engine, IReadOnlyList<GraphLink> links, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(links);
        ct.ThrowIfCancellationRequested();
        lock (_lock)
        {
            var change = _graph.PlanImportLinks(engine, links);
            _graph.Apply(change);
            return Task.FromResult(change.Edges.Count);
        }
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<string>> KnownSubjectsAsync(string engine, string taskKey, string? scope,
        int limit, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        lock (_lock) return Task.FromResult(_graph.KnownSubjects(engine, taskKey, scope, limit));
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<long>> NodesBySubjectAsync(string engine, string taskKey, string? scope,
        string subject, int limit, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        lock (_lock) return Task.FromResult(_graph.NodesBySubject(engine, taskKey, scope, subject, limit));
    }
}
