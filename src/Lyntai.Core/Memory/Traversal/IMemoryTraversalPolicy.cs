namespace Lyntai.Memory.Traversal;

/// <summary>One edge a read reached, as a traversal policy weighs it.</summary>
/// <param name="From">The frontier entry the edge leaves.</param>
/// <param name="To">The entry it reaches.</param>
/// <param name="Kind">Its kind (<see cref="MemoryEdgeKinds"/>; <c>""</c> untyped).</param>
/// <param name="RawWeight">Its stored weight.</param>
/// <param name="DecayedWeight">Its weight after the engine's edge decay (<see cref="GraphMemoryOptions.EdgeHalfLife"/>), in
/// the engine's own age units.</param>
public readonly record struct MemoryTraversalEdge(long From, long To, string Kind, double RawWeight, double DecayedWeight)
{
    /// <summary>How many edges of <see cref="Kind"/> leave the entry reached (<see cref="GraphNeighbour.KindDegree"/>): a policy
    /// that wants a hub to arrive later weighs by it, kind by kind, without counting edges of other kinds against it.</summary>
    public int ToKindDegree { get; init; }
}

/// <summary>Which edges a read walks and in what order (<c>docs/DECISIONS.md</c> D388). SINGULAR: one policy decides
/// a read's traversal, the engine's own registered one or the one a lens names. The engine asks the store for what
/// <see cref="Request"/> returns, weighs each edge that comes back, drops one weighed at zero or less, and walks the rest
/// strongest first, then the newest entry.</summary>
public interface IMemoryTraversalPolicy
{
    /// <summary>The store read for one level of a walk: which kinds to read and the cuts.</summary>
    /// <param name="frontier">The entries the level walks out from.</param>
    /// <param name="limit">The engine's cut for this level: the page's candidate pool on a recall, the engine's
    /// <see cref="GraphMemoryOptions.DefaultLimit"/> on an expansion.</param>
    GraphNeighbourRequest Request(IReadOnlyCollection<long> frontier, int limit);

    /// <summary>The weight a reached edge is walked by; zero or less leaves it unwalked.</summary>
    /// <param name="edge">The edge, with its decayed weight.</param>
    double Weigh(in MemoryTraversalEdge edge);
}
