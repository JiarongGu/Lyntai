namespace Lyntai.Memory.Linking;

/// <summary>Links a write to the entry written just before it that carries the same value under
/// <see cref="ThreadLinkingOptions.Key"/> in its <see cref="MemoryWrite.Metadata"/>, in the same task: that entry
/// <see cref="MemoryEdgeKinds.PrecedesInThread"/> the write and the write <see cref="MemoryEdgeKinds.FollowsInThread"/> it, so a
/// conversation or a document runs through writes interleaved with others. Registered by default and inert until a key is
/// set; a write without the key joins no thread.</summary>
/// <param name="options">The metadata key and whether the edges count as connections; null takes the defaults.</param>
public sealed class ThreadLinkingPolicy(ThreadLinkingOptions? options = null) : IMemoryLinkingPolicy
{
    private readonly ThreadLinkingOptions _options = options ?? new ThreadLinkingOptions();

    /// <inheritdoc />
    public IReadOnlyCollection<string> EdgeKinds { get; } = [MemoryEdgeKinds.PrecedesInThread, MemoryEdgeKinds.FollowsInThread];

    /// <inheritdoc />
    public async ValueTask<IReadOnlyList<MemoryLink>> LinksAsync(MemoryLinkingContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (_options.Key is not { } key || context.Write.Metadata?.TryGetValue(key, out var thread) is not true
            || string.IsNullOrEmpty(thread)) return [];
        var preceding = await context.Reader.PrecedingAsync(
            new GraphPrecedingRequest(context.Id) { MetadataKey = key, MetadataValue = thread }, ct).ConfigureAwait(false);
        return preceding is null
            ? []
            :
            [
                new MemoryLink(preceding.Id, MemoryEdgeKinds.FollowsInThread) { Connects = _options.Connects },
                new MemoryLink(preceding.Id, MemoryEdgeKinds.PrecedesInThread) { Connects = _options.Connects, Inbound = true },
            ];
    }
}

/// <summary>Configures <see cref="ThreadLinkingPolicy"/>.</summary>
public sealed record ThreadLinkingOptions
{
    /// <summary>The <see cref="MemoryWrite.Metadata"/> key whose value names a write's thread, compared ordinally and whole;
    /// null links nothing.</summary>
    /// <exception cref="ArgumentException">Set to an empty or blank key.</exception>
    public string? Key
    {
        get;
        init => field = value is null || !string.IsNullOrWhiteSpace(value)
            ? value
            : throw new ArgumentException("A thread key may not be empty or blank; leave it null for no threads.", nameof(Key));
    }

    /// <summary>Whether a thread edge counts toward an entry's connections. False by default, as for the sequence edges: a
    /// threaded entry has one, and it says nothing about how connected the entry is.</summary>
    public bool Connects { get; init; }
}
