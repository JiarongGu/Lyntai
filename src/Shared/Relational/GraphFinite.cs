using Lyntai.Memory;

namespace Lyntai.Storage.Relational;

/// <summary>A non-finite number a graph write carries, read as none (<c>docs/DECISIONS.md</c> D408), for both relational graph
/// stores; the in-process stores read it the same way in their shared state, since Core's internals do not reach an adapter.
/// Each fallback is the record's own default, so it cannot drift from what a write stating none gets.</summary>
internal static class GraphFinite
{
    private static readonly GraphEdgeWrite UnstatedLink = new(0, 0);
    private static readonly GraphTouch UnstatedTouch = new(0, 0);

    /// <summary>A link's weight where finite, else <see cref="GraphEdgeWrite.Weight"/>'s default.</summary>
    public static double Weight(double weight) => double.IsFinite(weight) ? weight : UnstatedLink.Weight;

    /// <summary>A difficulty where finite, else <see cref="GraphTouch.Difficulty"/>'s default, the neutral one.</summary>
    public static double Difficulty(double difficulty) => double.IsFinite(difficulty) ? difficulty : UnstatedTouch.Difficulty;
}
