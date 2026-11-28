using Lyntai.Memory;

namespace Lyntai.Tests;

/// <summary>The single-limit neighbour read most facts were written against, spelled as the request form: one cut per
/// kind and no filter. A fact about kinds, the origin or the total cap builds its <see cref="GraphNeighbourRequest"/>
/// itself.</summary>
internal static class GraphStoreReads
{
    public static Task<IReadOnlyList<GraphNeighbour>> NeighboursAsync(this IMemoryGraphStore store, string engine,
        string taskKey, IReadOnlyCollection<long> ids, int limit, CancellationToken ct = default) =>
        store.NeighboursAsync(engine, taskKey, new GraphNeighbourRequest(ids, limit), ct);
}
