namespace Lyntai.Memory;

/// <summary>Which entry a <see cref="IMemoryGraphStore.PrecedingAsync"/> read asks for: the one written just before
/// <see cref="BeforeId"/> — the highest id below it in the task — that is in <see cref="Scope"/> and carries
/// <see cref="MetadataValue"/> under <see cref="MetadataKey"/>, as far as either is stated.</summary>
/// <param name="BeforeId">The entry whose predecessor is asked for; ids are issued in write order.</param>
public sealed record GraphPrecedingRequest(long BeforeId)
{
    /// <summary>Only an entry in this scope; null reads every scope of the task.</summary>
    public string? Scope { get; init; }

    /// <summary>Only an entry whose metadata holds this key with <see cref="MetadataValue"/>; the two are stated together
    /// or not at all.</summary>
    public string? MetadataKey { get; init; }

    /// <summary>The value <see cref="MetadataKey"/> must hold, compared ordinally and whole.</summary>
    public string? MetadataValue { get; init; }

    /// <summary>Refuses a key without a value or a value without a key.</summary>
    /// <exception cref="ArgumentException">Only one of <see cref="MetadataKey"/> and <see cref="MetadataValue"/> is stated.</exception>
    public void ThrowIfIncoherent()
    {
        if ((MetadataKey is null) != (MetadataValue is null))
            throw new ArgumentException(
                $"{nameof(GraphPrecedingRequest)} names a metadata {(MetadataKey is null ? "value without a key" : "key without a value")}; " +
                "state both, or neither.", MetadataKey is null ? nameof(MetadataValue) : nameof(MetadataKey));
    }
}
