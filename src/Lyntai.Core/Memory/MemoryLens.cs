using Lyntai.Memory.Seeding;
using Lyntai.Memory.Traversal;

namespace Lyntai.Memory;

/// <summary>How one read uses the memory every write fed: which channels seed it, how it ranks, which edges it walks and how
/// far, and what it learns. Registered on a graph engine by name (<c>UseGraph(lenses: …)</c>) and chosen per call through
/// <see cref="MemoryQuery.Lens"/>, <see cref="MemoryExpansion.Lens"/> or <see cref="MemoryWalkOptions.Lens"/>; no lens is the
/// engine's own read. Every member left null takes the engine's own.</summary>
public sealed record MemoryLens
{
    /// <summary>Which of the engine's channels seed a recall; null takes them all.</summary>
    public Func<IMemorySeedSource, bool>? Seeds { get; init; }

    /// <summary>A ranking policy the engine holds by name (<c>namedRankingPolicies</c>); null takes the engine's own. A call's
    /// <see cref="MemoryQuery.RankingPolicyName"/> wins over it.</summary>
    public string? Ranking { get; init; }

    /// <summary>Which edges a recall's hops and an expansion walk, and how each is weighed; null takes the engine's own.</summary>
    public IMemoryTraversalPolicy? Traversal { get; init; }

    /// <summary>How many hops a recall takes from its hits; null takes the engine's <c>Hops</c>, and 0 returns the hits alone.</summary>
    public int? RecallHops { get; init; }

    /// <summary>The farthest an expansion walks, whatever it asks; null takes the engine's <c>Hops</c>, and 0 returns the entry
    /// alone.</summary>
    public int? ExpandHops { get; init; }

    /// <summary>What a read through this lens teaches the engine; null takes the engine's own options. A lens a caller
    /// registers is taken at its word; a built-in one never learns more than the engine's <c>ReinforceOn</c> allows.</summary>
    public MemoryLearning? Learning { get; init; }
}

/// <summary>The lenses every graph engine holds unless a caller registers one of the same name, which wins.</summary>
public static class MemoryLenses
{
    /// <summary>The library: the lexical and semantic channels (an identifier channel is lexical), no hops, ranked by the
    /// channels alone with retrievability and hops weighing nothing, and it learns nothing, so reading it changes nothing.</summary>
    public const string Lookup = "lookup";

    /// <summary>The associative read: the same channels and the hits alone on a recall, then an expansion walks the engine's
    /// <c>Hops</c> over every edge kind but <see cref="MemoryEdgeKinds.Resembles"/>, and only an expansion a caller chose
    /// teaches the engine.</summary>
    public const string Wander = "wander";
}

/// <summary>What a read teaches the engine: the same knobs the engine's own options take.</summary>
/// <param name="Acts">Which reads reinforce what they return (<see cref="GraphMemoryOptions.ReinforceOn"/>).</param>
/// <param name="CoRecallCap">How many of a recall's top entries are linked to each other by <see cref="MemoryEdgeKinds.RecalledWith"/>
/// edges (<see cref="GraphMemoryOptions.CoRecallCap"/>); 0 writes none.</param>
/// <param name="CoRecallWeight">The weight each of those edges is written with.</param>
public sealed record MemoryLearning(MemoryReinforcementActs Acts, int CoRecallCap = 0, double CoRecallWeight = 1)
{
    /// <summary>Whether a chosen expansion of an entry reached by an edge strengthens that edge. Off by default.</summary>
    public bool StrengthenWalkedEdge { get; init; }

    /// <summary>Learns nothing: no reinforcement, no recalled-together edges, no review log.</summary>
    public static MemoryLearning None { get; } = new(MemoryReinforcementActs.None);
}
