namespace Lyntai.Memory.Linking;

/// <summary>Links a write to entries recorded under the same subject, as <see cref="MemoryEdgeKinds.SharesSubject"/> edges
/// both ways: the one link that reaches a cluster whose members share no word, such as three facts about one person, none of
/// which names them. The engine records the subjects; without an annotator there are none and it links nothing.</summary>
/// <param name="options">How many entries each subject links to; null takes the defaults.</param>
public sealed class SubjectLinkingPolicy(SubjectLinkingOptions? options = null) : IMemoryLinkingPolicy
{
    private readonly SubjectLinkingOptions _options = options ?? new SubjectLinkingOptions();

    /// <inheritdoc />
    public IReadOnlyCollection<string> EdgeKinds { get; } = [MemoryEdgeKinds.SharesSubject];

    /// <inheritdoc />
    public async ValueTask<IReadOnlyList<MemoryLink>> LinksAsync(MemoryLinkingContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (_options.Links == 0) return [];
        var linked = new HashSet<long>();
        var links = new List<MemoryLink>();
        foreach (var subject in context.Subjects)
            // one more than asked: the written entry is recorded under the subject too, and is not its own neighbour — but a
            // re-remember of an older one is not among the newest, so the cap counts the others
            foreach (var other in (await context.Reader.BySubjectAsync(subject, _options.Links + 1, ct).ConfigureAwait(false))
                         .Where(o => o != context.Id).Take(_options.Links))
                if (linked.Add(other))
                    links.Add(new MemoryLink(other, MemoryEdgeKinds.SharesSubject, Symmetric: true) { Connects = _options.Connects });
        return links;
    }
}

/// <summary>Configures <see cref="SubjectLinkingPolicy"/>.</summary>
public sealed record SubjectLinkingOptions
{
    /// <summary>How many existing entries each subject links the write to, bounding a write at subjects × this many edges so a
    /// fact about three entities cannot quietly become a hub. Zero links nothing; the subjects are still recorded. Reasoned, not
    /// measured.</summary>
    /// <exception cref="ArgumentOutOfRangeException">Set below zero.</exception>
    public int Links { get; init => field = MemoryOption.Require(value, 0, nameof(SubjectLinkingOptions),
        "zero already links nothing, so a negative count can only be a mistake."); } = 3;

    /// <summary>Whether a <see cref="MemoryEdgeKinds.SharesSubject"/> edge counts toward an entry's connections, and so toward how
    /// slowly it is forgotten.</summary>
    public bool Connects { get; init; } = true;
}
