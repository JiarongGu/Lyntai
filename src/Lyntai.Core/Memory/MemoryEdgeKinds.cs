namespace Lyntai.Memory;

/// <summary>The edge kinds Lyntai itself writes. Each reads as a verb FROM the source TO the target — "A precedes B",
/// "A resembles B" — the grammar <see cref="Disputes"/> and <see cref="Amends"/> already had (<c>docs/DECISIONS.md</c>
/// D387); a kind of an app's own should read the same way (<c>reminds-of</c>). Every kind here but <see cref="Untyped"/>
/// is reserved: an app link may not take one, so its weight rule never meets the engine's on one row.</summary>
public static class MemoryEdgeKinds
{
    /// <summary>The source's text embeds close to the target's (similarity linking).</summary>
    public const string Resembles = "resembles";

    /// <summary>The source and the target were annotated with a subject in common.</summary>
    public const string SharesSubject = "shares-subject";

    /// <summary>The source was written just before the target, in the same task and scope.</summary>
    public const string Precedes = "precedes";

    /// <summary>The source was written just after the target, in the same task and scope.</summary>
    public const string Follows = "follows";

    /// <summary>The source was written just before the target among the entries carrying the same thread value.</summary>
    public const string PrecedesInThread = "precedes-in-thread";

    /// <summary>The source was written just after the target among the entries carrying the same thread value.</summary>
    public const string FollowsInThread = "follows-in-thread";

    /// <summary>A recall returned the source and the target together.</summary>
    public const string RecalledWith = "recalled-with";

    /// <summary>The source asserts that the target's claim is wrong or in doubt (<see cref="MemoryRelation.Disputes"/>).</summary>
    public const string Disputes = "disputes";

    /// <summary>The source corrects or extends one claim of the target (<see cref="MemoryRelation.Amends"/>).</summary>
    public const string Amends = "amends";

    /// <summary>A link written with no kind — an app's own association, or any edge stored before kinds were named.</summary>
    public const string Untyped = "";

    /// <summary>The four kinds written by write order — <see cref="Precedes"/>, <see cref="Follows"/>,
    /// <see cref="PrecedesInThread"/>, <see cref="FollowsInThread"/>. Nearly every entry has them, so an engine's own read
    /// does not walk them (<see cref="Traversal.KindWeightedTraversal.Default"/>); the <c>wander</c> lens does.</summary>
    public static IReadOnlyCollection<string> Adjacency { get; } = [Precedes, Follows, PrecedesInThread, FollowsInThread];

    private static readonly HashSet<string> ReservedKinds = new(StringComparer.Ordinal)
    {
        Resembles, SharesSubject, Precedes, Follows, PrecedesInThread, FollowsInThread, RecalledWith, Disputes, Amends,
    };

    /// <summary>Whether <paramref name="kind"/> is one Lyntai writes, which an app link may not take.</summary>
    /// <param name="kind">The kind to test; null and <see cref="Untyped"/> are not reserved.</param>
    public static bool IsReserved(string? kind) => kind is not null && ReservedKinds.Contains(kind);
}
