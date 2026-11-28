using System.Diagnostics.CodeAnalysis;
using Lyntai.Memory;
using Lyntai.Memory.Linking;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Lyntai;

/// <summary>Registers the policies that decide which edges a graph write makes (<see cref="IMemoryLinkingPolicy"/>).
/// <c>AddMemoryEngine</c> already registers the similarity, subject, sequence and thread policies; these calls add one of a caller's own or
/// re-configure a shipped one. An engine takes every registered policy unless <c>UseGraph(linking:)</c> chooses.</summary>
public static class MemoryLinkingBuilderExtensions
{
    /// <summary>Add a linking policy of a caller's own. Its <see cref="IMemoryLinkingPolicy.EdgeKinds"/> may not overlap
    /// another registered policy's, or the engine refuses to build; calling it twice registers it once.</summary>
    /// <typeparam name="T">The policy, resolved from the container.</typeparam>
    /// <param name="builder">The Lyntai builder.</param>
    public static LyntaiBuilder AddMemoryLinking<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] T>(
        this LyntaiBuilder builder) where T : class, IMemoryLinkingPolicy
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Services.TryAddEnumerable(ServiceDescriptor.Singleton<IMemoryLinkingPolicy, T>());
        return builder;
    }

    /// <summary>Configure the similarity policy: the floor and the cap on <see cref="MemoryEdgeKinds.Resembles"/> links. It
    /// configures rather than adds, so it converges on the one policy whichever side of <c>AddMemoryEngine</c> it is made, and
    /// the last options supplied win.</summary>
    /// <param name="builder">The Lyntai builder.</param>
    /// <param name="options">The policy's options, by value.</param>
    public static LyntaiBuilder AddMemorySimilarityLinking(this LyntaiBuilder builder, SimilarityLinkingOptions options)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(options);
        builder.Services.AddSingleton(options);
        builder.Services.TryAddEnumerable(ServiceDescriptor.Singleton<IMemoryLinkingPolicy, SimilarityLinkingPolicy>());
        return builder;
    }

    /// <summary>Configure the subject policy: how many entries each subject links a write to. It configures rather than adds,
    /// as <see cref="AddMemorySimilarityLinking"/> does.</summary>
    /// <param name="builder">The Lyntai builder.</param>
    /// <param name="options">The policy's options, by value.</param>
    public static LyntaiBuilder AddMemorySubjectLinking(this LyntaiBuilder builder, SubjectLinkingOptions options)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(options);
        builder.Services.AddSingleton(options);
        builder.Services.TryAddEnumerable(ServiceDescriptor.Singleton<IMemoryLinkingPolicy, SubjectLinkingPolicy>());
        return builder;
    }

    /// <summary>Configure the sequence policy: whether the <see cref="MemoryEdgeKinds.Precedes"/> and
    /// <see cref="MemoryEdgeKinds.Follows"/> edges between consecutive writes count as connections. It configures rather than
    /// adds, as <see cref="AddMemorySimilarityLinking"/> does.</summary>
    /// <param name="builder">The Lyntai builder.</param>
    /// <param name="options">The policy's options, by value.</param>
    public static LyntaiBuilder AddMemorySequenceLinking(this LyntaiBuilder builder, SequenceLinkingOptions options)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(options);
        builder.Services.AddSingleton(options);
        builder.Services.TryAddEnumerable(ServiceDescriptor.Singleton<IMemoryLinkingPolicy, SequenceLinkingPolicy>());
        return builder;
    }

    /// <summary>Configure the thread policy: the <see cref="MemoryWrite.Metadata"/> key naming a write's thread, such as
    /// <c>new ThreadLinkingOptions { Key = "thread" }</c>. Registered by default and inert until this names a key. It configures
    /// rather than adds, as <see cref="AddMemorySimilarityLinking"/> does.</summary>
    /// <param name="builder">The Lyntai builder.</param>
    /// <param name="options">The policy's options, by value.</param>
    public static LyntaiBuilder AddMemoryThreadLinking(this LyntaiBuilder builder, ThreadLinkingOptions options)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(options);
        builder.Services.AddSingleton(options);
        builder.Services.TryAddEnumerable(ServiceDescriptor.Singleton<IMemoryLinkingPolicy, ThreadLinkingPolicy>());
        return builder;
    }
}
