namespace Lyntai.Memory.Linking;

/// <summary>Links a write to the entry written just before it in the same task and scope: that entry
/// <see cref="MemoryEdgeKinds.Precedes"/> the write and the write <see cref="MemoryEdgeKinds.Follows"/> it, so an associative
/// read reaches what was written around a hit though it shares nothing with the query. "Just before" is write order, the
/// highest id below the entry; a write with no scope follows the task's previous write whatever its scope. A repeat of the
/// same content is the entry already held, so it finds the same predecessor and restamps the same two edges.</summary>
/// <param name="options">Whether the edges count as connections; null takes the defaults.</param>
public sealed class SequenceLinkingPolicy(SequenceLinkingOptions? options = null) : IMemoryLinkingPolicy
{
    private readonly SequenceLinkingOptions _options = options ?? new SequenceLinkingOptions();

    /// <inheritdoc />
    public IReadOnlyCollection<string> EdgeKinds { get; } = [MemoryEdgeKinds.Precedes, MemoryEdgeKinds.Follows];

    /// <inheritdoc />
    public async ValueTask<IReadOnlyList<MemoryLink>> LinksAsync(MemoryLinkingContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        var preceding = await context.Reader
            .PrecedingAsync(new GraphPrecedingRequest(context.Id) { Scope = context.Write.Scope }, ct).ConfigureAwait(false);
        return preceding is null
            ? []
            :
            [
                new MemoryLink(preceding.Id, MemoryEdgeKinds.Follows) { Connects = _options.Connects },
                new MemoryLink(preceding.Id, MemoryEdgeKinds.Precedes) { Connects = _options.Connects, Inbound = true },
            ];
    }
}

/// <summary>Configures <see cref="SequenceLinkingPolicy"/>.</summary>
public sealed record SequenceLinkingOptions
{
    /// <summary>Whether a sequence edge counts toward an entry's connections. False by default: every entry has one, so they
    /// would slow everyone's forgetting alike and say nothing about how connected an entry is.</summary>
    public bool Connects { get; init; }
}
