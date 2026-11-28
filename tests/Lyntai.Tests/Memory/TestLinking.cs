using Lyntai.Memory.Linking;

namespace Lyntai.Tests.Memory;

/// <summary>The default linking set with the similarity floor a test needs, which the engine's options no longer set.</summary>
internal static class TestLinking
{
    /// <summary>The similarity policy at <paramref name="floor"/> beside the subject policy; null takes the engine's defaults.</summary>
    public static IMemoryLinkingPolicy[]? SimilarAbove(double? floor) =>
        floor is { } f ? [new SimilarityLinkingPolicy(new SimilarityLinkingOptions { MinSimilarity = f }), new SubjectLinkingPolicy()] : null;

    /// <summary>The default set without the sequence policy, for a test counting the edges or batches a write makes, which
    /// the write-order edges would add to: the set is stated, so the assertion stays as tight as it was.</summary>
    public static IMemoryLinkingPolicy[] WithoutSequence => [new SimilarityLinkingPolicy(), new SubjectLinkingPolicy()];
}
