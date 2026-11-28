using System.Reflection;
using System.Text.RegularExpressions;
using Lyntai.Memory;
using Lyntai.Memory.Linking;

namespace Lyntai.Tests.Memory;

/// <summary>Each naming group reads as one set (<c>docs/glossary.md</c>): an edge kind is a lower-case verb phrase from the
/// source to the target, and a write-order kind has its partner; a lens is one lower-case word; a shipped linking policy is
/// <c>&lt;Aspect&gt;LinkingPolicy</c>, configured by <c>AddMemory&lt;Aspect&gt;Linking</c>. A new member that breaks its set fails.</summary>
public partial class MemoryNamingTests
{
    [GeneratedRegex("^[a-z]+(-[a-z]+)*$")]
    private static partial Regex VerbPhrase();

    [GeneratedRegex("^[a-z]+$")]
    private static partial Regex OneWord();

    private static Dictionary<string, string> Constants(Type type) =>
        type.GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(f => f.IsLiteral && f.FieldType == typeof(string))
            .ToDictionary(f => f.Name, f => (string)f.GetRawConstantValue()!);

    [Fact]
    public void Every_name_in_a_group_follows_its_grammar()
    {
        var kinds = Constants(typeof(MemoryEdgeKinds));
        foreach (var (name, kind) in kinds.Where(k => k.Key != nameof(MemoryEdgeKinds.Untyped)))
        {
            Assert.Matches(VerbPhrase(), kind);
            Assert.True(MemoryEdgeKinds.IsReserved(kind), $"{name} is a kind Lyntai writes, so it is reserved");
        }
        Assert.Equal("", kinds[nameof(MemoryEdgeKinds.Untyped)]);

        // a write-order kind comes with its partner: "precedes" and "follows", in a thread or not
        foreach (var kind in MemoryEdgeKinds.Adjacency)
        {
            var partner = kind.StartsWith("precedes", StringComparison.Ordinal)
                ? "follows" + kind["precedes".Length..]
                : "precedes" + kind["follows".Length..];
            Assert.Contains(partner, MemoryEdgeKinds.Adjacency);
        }

        Assert.All(Constants(typeof(MemoryLenses)).Values, lens => Assert.Matches(OneWord(), lens));

        var registrations = typeof(MemoryLinkingBuilderExtensions).GetMethods(BindingFlags.Public | BindingFlags.Static)
            .Select(m => m.Name).ToHashSet(StringComparer.Ordinal);
        var policies = typeof(IMemoryLinkingPolicy).Assembly.GetExportedTypes()
            .Where(t => t is { IsClass: true, IsAbstract: false } && typeof(IMemoryLinkingPolicy).IsAssignableFrom(t)).ToList();
        Assert.NotEmpty(policies);
        foreach (var policy in policies)
        {
            Assert.EndsWith("LinkingPolicy", policy.Name, StringComparison.Ordinal);
            var aspect = policy.Name[..^"LinkingPolicy".Length];
            Assert.Contains($"AddMemory{aspect}Linking", registrations);
            Assert.NotNull(policy.Assembly.GetType($"{policy.Namespace}.{aspect}LinkingOptions"));
        }
    }
}
