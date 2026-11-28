using System.Globalization;

namespace Lyntai.Memory.Linking;

/// <summary>Links a write to the entries its similarity probe found close enough, as <see cref="MemoryEdgeKinds.Resembles"/>
/// edges both ways. Without vectors wired the probe is empty and it links nothing.</summary>
/// <param name="options">The floor and the cap; null takes the defaults.</param>
public sealed class SimilarityLinkingPolicy(SimilarityLinkingOptions? options = null) : IMemoryLinkingPolicy
{
    private readonly SimilarityLinkingOptions _options = options ?? new SimilarityLinkingOptions();

    /// <inheritdoc />
    public IReadOnlyCollection<string> EdgeKinds { get; } = [MemoryEdgeKinds.Resembles];

    /// <inheritdoc />
    public async ValueTask<IReadOnlyList<MemoryLink>> LinksAsync(MemoryLinkingContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        var links = new List<MemoryLink>();
        var rank = 0;
        foreach (var match in context.Nearest)
        {
            if (_options.MaxLinks is { } max && links.Count >= max) break;
            if (match.Score < _options.MinSimilarity) continue;
            if (!long.TryParse(match.Id, NumberStyles.Integer, CultureInfo.InvariantCulture, out var other)) continue;
            if (_options.HubLimit is { } limit && !await AdmitsAsync(limit, context, other, rank++, ct).ConfigureAwait(false)) continue;
            links.Add(new MemoryLink(other, MemoryEdgeKinds.Resembles, Symmetric: true) { Connects = _options.Connects });
        }
        return links;
    }

    private static async Task<bool> AdmitsAsync(MemoryHubLimit limit, MemoryLinkingContext context, long other, int rank,
        CancellationToken ct)
    {
        if (limit.MaxIncomingEdges is { } cap)
            return (await context.Reader.NeighboursAsync(
                new GraphNeighbourRequest([other], cap) { IncludedKinds = [MemoryEdgeKinds.Resembles] }, ct).ConfigureAwait(false)).Count < cap;
        var k = limit.MutualK!.Value;
        if (rank >= k) return false;
        var theirs = await context.Reader.NearestAsync(other, k, ct).ConfigureAwait(false)
            ?? throw new NotSupportedException(
                $"{nameof(MemoryHubLimit)}.{nameof(MemoryHubLimit.MutualNearest)} reads each candidate's stored vector, and this " +
                $"engine's vector store cannot read one back ({nameof(IReadableVectorStore)}).");
        var self = context.Id.ToString(CultureInfo.InvariantCulture);
        return theirs.Take(k).Any(m => string.Equals(m.Id, self, StringComparison.Ordinal));
    }
}

/// <summary>Configures <see cref="SimilarityLinkingPolicy"/>. The probe's width is the engine's
/// <see cref="GraphMemoryOptions.SimilarityK"/>, which also feeds novelty and the index.</summary>
public sealed record SimilarityLinkingOptions
{
    /// <summary>The cosine below which a neighbour is not linked. Without a floor a write links to its nearest neighbours however
    /// unrelated, which in a young graph is nearly everything; above 1 links nothing. A starting point, not a tuned value.</summary>
    /// <exception cref="ArgumentOutOfRangeException">Set to a value that is not finite.</exception>
    public double MinSimilarity
    {
        get;
        init => field = MemoryOption.Require(value, MemoryOptionRange.Finite, nameof(SimilarityLinkingOptions),
            "a NaN or an infinity compares false against every cosine, so it would silently link nothing or everything.");
    } = 0.6;

    /// <summary>The most neighbours one write links to, nearest first; null links every neighbour above the floor.</summary>
    /// <exception cref="ArgumentOutOfRangeException">Set below zero.</exception>
    public int? MaxLinks
    {
        get;
        init => field = MemoryOption.Require(value, 0, nameof(SimilarityLinkingOptions),
            "null already means no cap, so a negative count can only be a mistake.");
    }

    /// <summary>Whether a <see cref="MemoryEdgeKinds.Resembles"/> edge counts toward an entry's connections, and so toward how
    /// slowly it is forgotten.</summary>
    public bool Connects { get; init; } = true;

    /// <summary>A limit on linking an entry close to many others (<see cref="MemoryHubLimit.MutualNearest"/> or
    /// <see cref="MemoryHubLimit.MaxIncoming"/>); null, the default, links every neighbour above the floor.</summary>
    public MemoryHubLimit? HubLimit { get; init; }
}
