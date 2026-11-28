namespace Lyntai.Memory;

/// <summary>One expansion: an entry to open, and how. What <see cref="IExpandableMemory.ExpandAsync(MemoryExpansion, CancellationToken)"/>
/// takes, so a field added here reaches every door (a blend, a view, the tools, a walk) without another overload a door
/// could drop.</summary>
/// <param name="Reference">The entry to expand. One whose <see cref="MemoryRef.Engine"/> names another engine expands to
/// nothing: its id addresses another store.</param>
public sealed record MemoryExpansion(MemoryRef Reference)
{
    /// <summary>How far to walk from the entry; an engine clamps it to its own ceiling, and 0 is the entry alone.</summary>
    public int Hops { get; init; } = 1;

    /// <summary>Maximum characters to return, bounding the neighbours and never the entry; null takes the engine's
    /// configured budget.</summary>
    public int? CharBudget { get; init; }

    /// <summary>How much of each NEIGHBOUR to return; the named entry always comes back whole. Neighbours default to
    /// headlines, the next things to expand; <see cref="MemoryDetail.Full"/> returns them whole, which a caller walking to
    /// answer wants (<c>docs/DECISIONS.md</c> D104).</summary>
    public MemoryDetail Detail { get; init; } = MemoryDetail.Headline;

    /// <summary>Which neighbours to admit by valid time, as a recall admits its entries. The named entry comes back ended
    /// or not: asking for it by reference is how history is read. An engine holding no valid time admits every entry.</summary>
    public MemoryValidityReading Validity { get; init; } = MemoryValidityReading.Current;

    /// <summary>The task the entry must belong to, or null for any task the engine holds. Ids are engine-wide, so a
    /// caller pinned to one task (the memory tools) sets it; an entry of another task, or of none, expands to
    /// <see cref="MemoryRecall.Empty"/> and teaches nothing, the two indistinguishable so a refusal reveals nothing. An
    /// engine must honour it.</summary>
    public string? TaskKey { get; init; }

    /// <summary>The lens to read through, by name (<see cref="MemoryLenses"/>, or one the engine registered); null is the engine's
    /// own read. An empty name throws <see cref="ArgumentException"/>, one the engine does not hold <see cref="KeyNotFoundException"/>.</summary>
    public string? Lens { get; init; }

    /// <summary>Whether a caller chose this entry to open, so the expansion may teach the engine; false reads it without
    /// learning, as a walk's own selector does.</summary>
    public bool Chosen { get; init; } = true;

    /// <summary>How the entry was reached (its <see cref="MemoryItem.Reach"/>), or null for a direct hit. A chosen expansion
    /// through a lens whose learning sets <see cref="MemoryLearning.StrengthenWalkedEdge"/> adds weight to that edge, from
    /// <see cref="MemoryReach.From"/> along <see cref="MemoryReach.Kind"/>, where it exists; it never creates one.</summary>
    public MemoryReach? Via { get; init; }
}
