namespace Lyntai.Memory;

/// <summary>OPTIONAL half of <see cref="IMemoryGraphStore"/> that removes an entry only while it still reads as the caller judged it
/// (<c>docs/DECISIONS.md</c> D410), so a write landing between a judgement and the delete survives it.
/// <para><b>The revision alone does not guard it.</b> A touch, a link and a re-remember that changes nothing move no revision (D409),
/// yet each changes what a judgement of retrievability reads; so the test is <see cref="Unchanged"/>, which the revision is one term
/// of. A remember anywhere in the engine moves every other entry's ages and so keeps them; a write that changes nothing this entry
/// reads (a touch, an end or a link elsewhere, an incoming link) leaves it to be deleted as judged.</para>
/// <para>A store without it leaves <see cref="Lyntai.Memory.Engines.GraphMemoryEngine.PruneAsync"/> on its unconditional
/// <see cref="IMemoryGraphStore.DeleteAsync"/>, where a write between the re-read and the delete is lost.</para></summary>
public interface IConditionalDeleteMemoryGraphStore : IMemoryGraphStore
{
    /// <summary>Remove each judged entry, and every edge touching it, only if it reads now as <see cref="Unchanged"/> says it was
    /// judged — the read and the delete in ONE transaction, or under the store's lock. One the engine does not hold, or that has
    /// changed, is kept and not returned. Like <see cref="IMemoryGraphStore.DeleteAsync"/>, it applies no exemption of its own.</summary>
    /// <param name="engine">The owning engine's name.</param>
    /// <param name="judged">Each entry as the caller read it, by <see cref="IMemoryGraphStore.GetAsync"/> or a seed; empty removes none.</param>
    /// <param name="ct">Cancellation.</param>
    /// <returns>The ids removed.</returns>
    Task<IReadOnlyList<long>> DeleteIfUnchangedAsync(string engine, IReadOnlyCollection<GraphNode> judged,
        CancellationToken ct = default);

    /// <summary>Whether <paramref name="now"/> reads as <paramref name="judged"/> on everything a judgement of the entry can read: its
    /// revision (the headline, grade, metadata, valid time, ends and re-check), its recall count, stability, difficulty and signals,
    /// its four ages, and its connections (degree, strength and their ages). Relevance and match are the query's, never compared.</summary>
    /// <param name="judged">The entry as it was judged.</param>
    /// <param name="now">The entry as the store reads it now.</param>
    static bool Unchanged(GraphNode judged, GraphNode now)
    {
        ArgumentNullException.ThrowIfNull(judged);
        ArgumentNullException.ThrowIfNull(now);
        return judged.Id == now.Id && judged.Revision == now.Revision && judged.Grade == now.Grade
            && judged.RecallCount == now.RecallCount && judged.Stability.Equals(now.Stability)
            && judged.Difficulty.Equals(now.Difficulty) && judged.Signals.Equals(now.Signals)
            && judged.Age.Equals(now.Age) && judged.OrdinalAge.Equals(now.OrdinalAge) && judged.VolumeAge.Equals(now.VolumeAge)
            && judged.ElapsedAge.Equals(now.ElapsedAge) && judged.Degree == now.Degree && judged.Strength.Equals(now.Strength)
            && judged.StrengthAge.Equals(now.StrengthAge) && judged.StrengthOrdinalAge.Equals(now.StrengthOrdinalAge)
            && judged.StrengthVolumeAge.Equals(now.StrengthVolumeAge) && judged.StrengthElapsedAge.Equals(now.StrengthElapsedAge);
    }
}
