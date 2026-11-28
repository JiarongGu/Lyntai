namespace Lyntai.Memory.Traversal;

/// <summary>The shipped traversal: a weight per edge kind multiplying the decayed edge weight, with
/// <paramref name="otherKinds"/> for every kind not listed. A kind weighed at zero is never asked of the store. With no
/// weights it walks every kind by its decayed weight alone, which is the order a walk had before kinds were read.</summary>
/// <param name="weights">A weight per kind; null or empty weighs every kind by <paramref name="otherKinds"/>.</param>
/// <param name="otherKinds">The weight of a kind <paramref name="weights"/> does not list. Above zero, the store is asked for
/// every kind but the zero-weighted ones, which is how kinds a writer chose are walked; zero asks only for the listed ones.</param>
public sealed class KindWeightedTraversal(IReadOnlyDictionary<string, double>? weights = null, double otherKinds = 1)
    : IMemoryTraversalPolicy
{
    /// <summary>The traversal an engine takes when none is given: every kind by its decayed weight but
    /// <see cref="MemoryEdgeKinds.Adjacency"/>, which nearly every entry has, so an ordinary read's hops stay with the
    /// associations a write or a recall made.</summary>
    public static KindWeightedTraversal Default { get; } =
        new(MemoryEdgeKinds.Adjacency.ToDictionary(kind => kind, _ => 0.0, StringComparer.Ordinal));

    private readonly Dictionary<string, double> _weights = Validated(weights);
    private readonly double _otherKinds = MemoryOption.Require(otherKinds, MemoryOptionRange.NonNegative,
        nameof(KindWeightedTraversal), "a negative weight would walk an edge it means to leave out.", member: "otherKinds");

    /// <inheritdoc />
    public GraphNeighbourRequest Request(IReadOnlyCollection<long> frontier, int limit) =>
        new(frontier, limit)
        {
            // the cut doubles as the total, so a walk's pool stays as bounded as it was before kinds were read
            MaxNeighbours = limit,
            IncludedKinds = _otherKinds > 0 ? null : [.. _weights.Where(w => w.Value > 0).Select(w => w.Key)],
            ExcludedKinds = _otherKinds > 0 && _weights.Any(w => w.Value == 0)
                ? [.. _weights.Where(w => w.Value == 0).Select(w => w.Key)] : null,
        };

    /// <inheritdoc />
    public double Weigh(in MemoryTraversalEdge edge) =>
        (_weights.TryGetValue(edge.Kind, out var weight) ? weight : _otherKinds) * edge.DecayedWeight;

    private static Dictionary<string, double> Validated(IReadOnlyDictionary<string, double>? weights)
    {
        var copy = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var (kind, weight) in weights ?? new Dictionary<string, double>())
        {
            ArgumentNullException.ThrowIfNull(kind);
            copy[kind] = MemoryOption.Require(weight, MemoryOptionRange.NonNegative, nameof(KindWeightedTraversal),
                "a negative weight would walk an edge it means to leave out.", member: "weights");
        }
        return copy;
    }
}
