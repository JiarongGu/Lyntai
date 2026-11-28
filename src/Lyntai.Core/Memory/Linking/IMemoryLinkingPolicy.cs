namespace Lyntai.Memory.Linking;

/// <summary>Decides which edges a write makes, from one aspect of it (PLURAL, D48): the engine asks every registered policy
/// after the entry is stored and writes the union of their links in one batch. Each policy owns its <see cref="EdgeKinds"/>;
/// two policies claiming one kind are refused where the engine is built, so a replaced policy is the only writer of its kinds.
/// <para>A policy's link is restamped, never thickened, when the same write comes again; a link to the entry itself is
/// dropped. A policy that throws costs its own links only: the entry is stored and the other policies' links are written.</para></summary>
public interface IMemoryLinkingPolicy
{
    /// <summary>The edge kinds this policy writes (<see cref="MemoryEdgeKinds"/>, or an app's own). A link of any other kind is
    /// dropped.</summary>
    IReadOnlyCollection<string> EdgeKinds { get; }

    /// <summary>The links from the written entry, <see cref="MemoryLinkingContext.Id"/>, to existing ones.</summary>
    /// <param name="context">The write, its stored id, its similarity probe, its recorded subjects and narrow store reads.</param>
    /// <param name="ct">Cancellation, which is never swallowed.</param>
    ValueTask<IReadOnlyList<MemoryLink>> LinksAsync(MemoryLinkingContext context, CancellationToken ct);
}

/// <summary>One edge a linking policy asks for, from the written entry unless <see cref="Inbound"/>.</summary>
/// <param name="To">The existing entry's id.</param>
/// <param name="Kind">One of the policy's <see cref="IMemoryLinkingPolicy.EdgeKinds"/>.</param>
/// <param name="Symmetric">Whether the edge is also written from <paramref name="To"/> back to the written entry.</param>
public readonly record struct MemoryLink(long To, string Kind, bool Symmetric = false)
{
    /// <summary>The weight the edge is written with; a repeat of the write keeps the stored weight.</summary>
    public double Weight { get; init; } = 1;

    /// <summary>Whether the edge counts toward the entry's connections, and so toward how slowly it is forgotten
    /// (<see cref="GraphEdgeWrite.Connects"/>).</summary>
    public bool Connects { get; init; } = true;

    /// <summary>Whether the edge runs the other way, from <see cref="To"/> into the written entry, so a pair of kinds can read
    /// as verbs from each end ("A precedes the write", "the write follows A").</summary>
    public bool Inbound { get; init; }
}

/// <summary>What a linking policy reads a write from.</summary>
/// <param name="Engine">The engine's name.</param>
/// <param name="Id">The written entry's id; a repeat of identical content is the entry already held.</param>
/// <param name="Write">The write as the caller made it.</param>
/// <param name="Nearest">The write's similarity probe, nearest first, without the entry itself; empty where no vectors are
/// wired or the embed failed.</param>
/// <param name="Subjects">The subjects the annotator recorded for the entry, canonical; empty without an annotator.</param>
/// <param name="Reader">Narrow reads of the store, bounded to the write's engine and task.</param>
public sealed record MemoryLinkingContext(string Engine, long Id, MemoryWrite Write,
    IReadOnlyList<VectorMatch> Nearest, IReadOnlyList<string> Subjects, IMemoryLinkingReader Reader);

/// <summary>The store reads a linking policy may make, bounded to the write's engine and task.</summary>
public interface IMemoryLinkingReader
{
    /// <summary>The entry written just before <see cref="GraphPrecedingRequest.BeforeId"/>, by scope or by a metadata value,
    /// or null where there is none (<see cref="IMemoryGraphStore.PrecedingAsync"/>).</summary>
    /// <param name="request">What "before" is measured within.</param>
    /// <param name="ct">Cancellation.</param>
    Task<GraphNode?> PrecedingAsync(GraphPrecedingRequest request, CancellationToken ct);

    /// <summary>The ids recorded under <paramref name="subject"/> in the write's scope, the written entry among them
    /// (<see cref="IMemoryGraphStore.NodesBySubjectAsync"/>).</summary>
    /// <param name="subject">A canonical subject handle.</param>
    /// <param name="limit">The most ids to return.</param>
    /// <param name="ct">Cancellation.</param>
    Task<IReadOnlyList<long>> BySubjectAsync(string subject, int limit, CancellationToken ct);

    /// <summary>An entry's edges as a walk reads them (<see cref="IMemoryGraphStore.NeighboursAsync"/>), in the write's task.</summary>
    /// <param name="request">The entries, the cut per kind and the kinds.</param>
    /// <param name="ct">Cancellation.</param>
    Task<IReadOnlyList<GraphNeighbour>> NeighboursAsync(GraphNeighbourRequest request, CancellationToken ct);

    /// <summary>An existing entry's own nearest neighbours by its stored vector, nearest first and without itself, or null where
    /// no vectors are wired or the vector store cannot read one back.</summary>
    /// <param name="id">The entry.</param>
    /// <param name="k">How many neighbours.</param>
    /// <param name="ct">Cancellation.</param>
    Task<IReadOnlyList<VectorMatch>?> NearestAsync(long id, int k, CancellationToken ct);
}
