namespace Lyntai.Memory;

/// <summary>What one neighbour read asks a store for: the edges leaving a frontier, one row per reached entry and edge
/// kind, cut per kind so the kind with more edges cannot fill the read (<c>docs/DECISIONS.md</c> D384).</summary>
/// <param name="Ids">The frontier to walk out from; its own entries are never returned.</param>
/// <param name="LimitPerKind">The most rows of any one kind, strongest raw weight first; zero or less returns nothing.</param>
public sealed record GraphNeighbourRequest(IReadOnlyCollection<long> Ids, int LimitPerKind)
{
    /// <summary>Only edges of these kinds; null reads every kind, and an empty set reads none. The untyped kind is
    /// <c>""</c>.</summary>
    public IReadOnlyCollection<string>? IncludedKinds { get; init; }

    /// <summary>Every kind but these; null excludes nothing. Applied after <see cref="IncludedKinds"/>, so a kind named in both
    /// is not read. It is how a read walks kinds nobody listed, such as a writer's own.</summary>
    public IReadOnlyCollection<string>? ExcludedKinds { get; init; }

    /// <summary>The most rows in all, after the per-kind cut, strongest raw weight first and then the newest entry;
    /// null caps nothing beyond <see cref="LimitPerKind"/>.</summary>
    public int? MaxNeighbours { get; init; }
}
