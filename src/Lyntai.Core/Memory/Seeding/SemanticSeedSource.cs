using System.Globalization;
using Lyntai.Inference;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Lyntai.Memory.Seeding;

/// <summary>The vector channel: embeds the query and searches an <see cref="IVectorStore"/> for its nearest
/// entries, contributing each as a candidate in COSINE order. Registered nowhere by default, unlike
/// <see cref="LexicalSeedSource"/> — a vector backend is wired for reasons of its own, so seeding recall from it
/// is an opt-in (<c>AddMemorySemanticSeeds</c>).
///
/// <para><b>Best-effort, per the seam's own contract</b> (<see cref="IMemorySeedSource"/>): a failing vector backend
/// or vector store logs a warning and returns empty rather than throwing, so this channel's outage degrades
/// QUALITY and never CORRECTNESS. The CALLER's cancellation is the one thing never swallowed; a vector backend's
/// own timeout is an enrichment fault like any other, however it is spelled.</para>
///
/// <para><b>A null <see cref="MemoryQuery.Scope"/> spans every collection the store holds under the task</b>,
/// agreeing with what an unscoped LEXICAL seed means: a write always names a scope, so the single literal
/// collection a null scope would address can never exist. Spanning needs an
/// <see cref="IListableVectorStore"/>; a store without it contributes nothing there.</para>
///
/// <para><b>Each returned node carries its clamped COSINE as <see cref="GraphNode.Relevance"/> and
/// <see cref="GraphNode.Matched"/> <c>true</c>.</b> That is this channel's WITHIN-SOURCE gradient, the thing
/// the engine ranks it by (<see cref="IMemorySeedSource"/>), and never a portable score. Without it every
/// node would carry <see cref="IMemoryGraphStore.GetAsync"/>'s <c>Relevance 0</c>, the channel would read as
/// UNORDERED, and it would contribute no relevance evidence at all.</para>
///
/// <para><b>Two bounds on two different things.</b> <see cref="SemanticSeedOptions.K"/> is the SEARCH width;
/// <see cref="MemorySeedRequest.Limit"/> additionally caps what is RETURNED, so a small limit never narrows the
/// search. The cap is deterministic because a scope-less merge is sorted by score then id. A match that does not
/// parse, whose entry is gone, or whose entry lies outside the query's task or scope is skipped without using the cap
/// (up to K matches are read).</para></summary>
public sealed class SemanticSeedSource(
    IEnumerable<IModelProvider> providers,
    IVectorStore vectors,
    SemanticSeedOptions? options = null,
    ILogger<SemanticSeedSource>? logger = null,
    IProviderRouterFactory? routing = null) : IMemorySeedSource
{
    private readonly SemanticSeedOptions _options = Checked(options ?? new SemanticSeedOptions(), vectors);

    private static SemanticSeedOptions Checked(SemanticSeedOptions options, IVectorStore vectors) =>
        options.HubCorrection is null || vectors is IReadableVectorStore
            ? options
            : throw new ArgumentException(
                $"{nameof(SemanticSeedOptions)}.{nameof(SemanticSeedOptions.HubCorrection)} reads each candidate's stored vector, " +
                $"and this vector store ({vectors.GetType().Name}) does not implement {nameof(IReadableVectorStore)}.", nameof(options));
    private readonly ILogger _logger = logger ?? NullLogger<SemanticSeedSource>.Instance;

    /// <inheritdoc />
    public string Name => "semantic";

    /// <inheritdoc />
    public MemorySeedKind Kind => MemorySeedKind.Semantic;

    /// <inheritdoc />
    public async Task<IReadOnlyList<GraphNode>> SeedAsync(MemorySeedRequest request, CancellationToken ct)
    {
        if (request.Limit <= 0 || string.IsNullOrWhiteSpace(request.Query.Query)) return [];

        IReadOnlyList<VectorMatch> near;
        try
        {
            // the engine validated its pin when composed; a hand-built pairing that disagrees lands in the catch
            var embedders = EmbeddingRouting.Pinned(providers, request.VectorProviderId,
                $"{nameof(MemorySeedRequest)}.{nameof(MemorySeedRequest.VectorProviderId)}");
            var vector = await EmbeddingRouting.EmbedOneAsync(
                embedders, request.Query.Query, EmbeddingRole.Query, _logger, routing,
                ProviderConsumers.Memory, ct).ConfigureAwait(false);
            // SEARCH width is _options.K alone, exactly what today's engine passes to every SearchAsync call
            // — never narrowed by request.Limit, or a small recall limit would silently shrink what this
            // source can ever consider before RETURN even enters the picture.
            near = request.Query.Scope is null
                ? await AcrossScopesAsync(vector, request.Engine, request.Query.TaskKey, ct)
                    .ConfigureAwait(false)
                : await vectors.SearchAsync(
                    Collection(request.Engine, request.Query.TaskKey, request.Query.Scope), vector, _options.K, ct)
                    .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "semantic seeding failed for {Engine}; returning no semantic candidates",
                request.Engine);
            return [];
        }

        // RETURN is capped by both — MemorySeedRequest.Limit's own contract ("may return at most") applies
        // here regardless of how wide the search was. The cap counts LIVE nodes: the walk below skips a match
        // whose id or entry is gone, so a stale top match never costs a live one lower in the order.
        // corrected, every live match competes before the cap: a hub the cosine put first may fall below it
        var take = _options.HubCorrection is null ? Math.Min(_options.K, request.Limit) : _options.K;
        var ordered = near
            .OrderByDescending(m => m.Score)
            .ThenBy(m => m.Id, StringComparer.Ordinal);

        var results = new List<GraphNode>(take);
        var seen = new HashSet<long>();
        try
        {
            foreach (var match in ordered)
            {
                if (results.Count >= take) break;
                if (!long.TryParse(match.Id, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id)) continue;
                if (!seen.Add(id)) continue;
                var node = await request.Store.GetAsync(request.Engine, id, ct).ConfigureAwait(false);
                // The cosine rides out as this source's own gradient — see the type's remarks. A fetch by id
                // reports Relevance 0 / Matched null ("nobody asked"), and this read DID ask. A vector the index holds
                // under this address may still name an entry of another task or scope (an orphan, a reused id), and
                // the task is a boundary (D92), so it is skipped like a missing one.
                if (node is not null && InQuery(node, request.Query))
                    results.Add(node with { Relevance = Math.Clamp(match.Score, 0, 1), Matched = true });
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            // the fetch is the source's too: a throw here would sink the other sources' candidates with it
            _logger.LogWarning(ex, "semantic seeding failed for {Engine}; returning no semantic candidates",
                request.Engine);
            return [];
        }
        if (_options.HubCorrection is not { } k) return results;

        try
        {
            return await HubCorrectedAsync(results, near, k, request, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            // the correction is a refinement over a ranking that already stands: failing, it leaves the cosine order
            _logger.LogWarning(ex, "hub correction failed for {Engine}; ranking its semantic candidates by cosine",
                request.Engine);
            return [.. results.Take(Math.Min(_options.K, request.Limit))];
        }
    }

    /// <summary>Re-ranks <paramref name="results"/> by <c>2·cos(q,x) − r(x) − r(q)</c> (CSLS): r(q) is the mean of the query's
    /// <paramref name="k"/> best cosines, r(x) the mean of a candidate's own k best against the entries in its collection, read
    /// from its stored vector. The relevance becomes that score rescaled into [0, 1], so the engine ranks the channel by it.</summary>
    private async Task<IReadOnlyList<GraphNode>> HubCorrectedAsync(List<GraphNode> results, IReadOnlyList<VectorMatch> near,
        int k, MemorySeedRequest request, CancellationToken ct)
    {
        var rq = MeanOfBest(near.Select(m => m.Score), k);
        var readable = (IReadableVectorStore)vectors;
        var corrected = new List<(GraphNode Node, double Score)>(results.Count);
        foreach (var byCollection in results.GroupBy(n => Collection(request.Engine, n.TaskKey, n.Scope)))
        {
            var stored = (await readable.GetAsync(byCollection.Key,
                [.. byCollection.Select(n => n.Id.ToString(CultureInfo.InvariantCulture))], ct).ConfigureAwait(false))
                .ToDictionary(e => e.Id, StringComparer.Ordinal);
            foreach (var node in byCollection)
            {
                var self = node.Id.ToString(CultureInfo.InvariantCulture);
                var rx = 0.0;
                if (stored.TryGetValue(self, out var entry))
                {
                    var around = await vectors.SearchAsync(byCollection.Key, entry.Vector, k + 1, ct).ConfigureAwait(false);
                    rx = MeanOfBest(around.Where(m => !string.Equals(m.Id, self, StringComparison.Ordinal)).Select(m => m.Score), k);
                }
                corrected.Add((node, 2 * node.Relevance - rx - rq));
            }
        }
        return [.. corrected
            .OrderByDescending(c => c.Score)
            .ThenBy(c => c.Node.Id)
            .Take(Math.Min(_options.K, request.Limit))
            .Select(c => c.Node with { Relevance = Math.Clamp((c.Score + 2) / 4, 0, 1) })];
    }

    private static double MeanOfBest(IEnumerable<double> scores, int k)
    {
        var best = scores.OrderByDescending(s => s).Take(k).ToList();
        return best.Count == 0 ? 0 : best.Average();
    }

    /// <summary>Search every collection the vector store holds under <paramref name="taskKey"/> and merge —
    /// one search per collection, each already bounded by <see cref="SemanticSeedOptions.K"/>. Returns the
    /// raw merge unordered; <see cref="SeedAsync"/> applies the final score/id order and the
    /// request-and-option cap once, after either branch produces its matches.</summary>
    private async Task<IReadOnlyList<VectorMatch>> AcrossScopesAsync(float[] vector, string engine,
        string taskKey, CancellationToken ct)
    {
        if (vectors is not IListableVectorStore listable) return [];

        var prefix = MemoryVectorCollection.PrefixFor(engine, taskKey);
        var merged = new List<VectorMatch>();
        foreach (var collection in await listable.ListCollectionsAsync(prefix, ct).ConfigureAwait(false))
        {
            ct.ThrowIfCancellationRequested();
            merged.AddRange(await vectors.SearchAsync(collection, vector, _options.K, ct).ConfigureAwait(false));
        }
        return merged;
    }

    private static bool InQuery(GraphNode node, MemoryQuery query) =>
        string.Equals(node.TaskKey, query.TaskKey, StringComparison.Ordinal)
        && (query.Scope is null || string.Equals(node.Scope, query.Scope, StringComparison.Ordinal));

    /// <summary>The same key <c>GraphMemoryEngine</c> writes vectors under — the shape is
    /// <see cref="MemoryVectorCollection"/>'s, so a collection this source searches is exactly one an
    /// enrichment write already populated, and neither side can drift.</summary>
    private static string Collection(string engine, string taskKey, string scope) =>
        MemoryVectorCollection.For(engine, taskKey, scope);
}
