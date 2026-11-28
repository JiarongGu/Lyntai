namespace Lyntai.Memory.Linking;

/// <summary>A limit on how the similarity policy links an entry close to many others (a hub), which a walk would otherwise be
/// drawn into from everywhere (<see cref="SimilarityLinkingOptions.HubLimit"/>). Built by <see cref="MutualNearest"/> or
/// <see cref="MaxIncoming"/>.</summary>
public sealed record MemoryHubLimit
{
    private MemoryHubLimit() { }

    /// <summary>The k of <see cref="MutualNearest"/>, or null for the other kind of limit.</summary>
    public int? MutualK { get; private init; }

    /// <summary>The cap of <see cref="MaxIncoming"/>, or null for the other kind of limit.</summary>
    public int? MaxIncomingEdges { get; private init; }

    /// <summary>Links a pair only when each is among the other's <paramref name="k"/> nearest, so an entry many others are near
    /// gains a link only from those it is near itself. Reads each candidate's stored vector, so it needs an
    /// <see cref="IReadableVectorStore"/>; without one the policy links nothing and logs why.</summary>
    /// <param name="k">How many nearest each side counts.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="k"/> is below one.</exception>
    public static MemoryHubLimit MutualNearest(int k) => new()
    {
        MutualK = MemoryOption.Require(k, 1, nameof(MemoryHubLimit), "a pair cannot be mutual among none of each other's nearest."),
    };

    /// <summary>Stops linking an entry that already has <paramref name="edges"/> <see cref="MemoryEdgeKinds.Resembles"/> edges.</summary>
    /// <param name="edges">The most similarity edges one entry gains.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="edges"/> is below one.</exception>
    public static MemoryHubLimit MaxIncoming(int edges) => new()
    {
        MaxIncomingEdges = MemoryOption.Require(edges, 1, nameof(MemoryHubLimit), "a cap of no edges is the policy left out."),
    };
}
