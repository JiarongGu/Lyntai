namespace Lyntai.Memory;

/// <summary>OPTIONAL capability: an engine whose derived edges can be rewritten to match the linking configuration it holds
/// now — after a policy is added or removed, a similarity floor or a thread key changes, or data was re-entered in bulk. A
/// composite implements it and asks every member that does.</summary>
public interface IRelinkableMemory
{
    /// <summary>Removes the edges of <paramref name="kinds"/> in the task (and scope), then asks the policies that own them to
    /// link every entry again, in write order, as if each were written now: the similarity policy reads each entry's stored
    /// vector, with no embed. It touches edges only — never an entry's content, age or stability, an app's link or a write's
    /// declared one — and is a caller's explicit act. It reads every entry of the task (and scope) at once. Interrupted, it leaves
    /// fewer edges of those kinds; running it again restores them.</summary>
    /// <param name="taskKey">The task whose edges are rewritten.</param>
    /// <param name="scope">The scope, or null for every scope of the task.</param>
    /// <param name="kinds">The kinds to rewrite, each owned by one of the engine's linking policies; null rewrites every kind
    /// they own.</param>
    /// <param name="ct">Cancellation, which is never swallowed.</param>
    /// <returns>How many edge writes it made; a symmetric edge, written both ways, counts once.</returns>
    /// <exception cref="ArgumentException">A kind no linking policy of the engine owns, whose edges nothing would rewrite; or a
    /// scope with a write-order kind (<see cref="MemoryEdgeKinds.Adjacency"/>), whose pairs can cross scopes.</exception>
    /// <exception cref="NotSupportedException">The similarity kind, where the vector store cannot hand a stored vector back
    /// (<see cref="IReadableVectorStore"/>).</exception>
    Task<int> RelinkAsync(string taskKey, string? scope, IReadOnlyCollection<string>? kinds, CancellationToken ct = default);
}
