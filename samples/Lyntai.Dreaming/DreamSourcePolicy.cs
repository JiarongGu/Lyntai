using System.Text.Json;
using Lyntai.Memory;
using Lyntai.Storage;

namespace Lyntai.Dreaming;

/// <summary>Share the curated engine's grading delegate. The predicates restrict each input to originals
/// using the host's own provenance conventions, in addition to the recipe's cache and projection checks.
/// Related names the source keys (<c>note/{id}</c>, <c>event/{id}</c>, <c>log/{id}</c>, <c>graph/{id}</c>) a host
/// already relates to a source outside the graph. Notes, events and log entries have no graph links, so without
/// it their rows list only the links an earlier dream made. It is shown to the model under DreamRecipe.LinkedRows only, never grouped on or
/// imported into a reading.</summary>
public sealed record DreamSourcePolicy(
    Func<CuratedMemory, MemoryGrade>? Grade = null,
    Func<CuratedMemory, bool>? IsOriginalNote = null,
    Func<ChatMessage, bool>? IsOriginalEvent = null,
    Func<GraphNode, bool>? IsOriginalNode = null,
    Func<MemoryEntry, bool>? IsOriginalLogEntry = null,
    Func<DreamSource, CancellationToken, Task>? RemoveOriginal = null,
    Func<DreamSource, IEnumerable<string>>? Related = null)
{
    internal MemoryGrade GradeOf(CuratedMemory note)
    {
        var grade = Grade?.Invoke(note) ?? MemoryGrade.Inherit;
        return grade == MemoryGrade.Inherit ? MemoryGrade.Authoritative : grade;
    }

    internal bool Accepts(CuratedMemory note) =>
        !Summary(note.Kind) && !Derived(note.Metadata) && IsOriginalNote?.Invoke(note) != false;

    internal bool Accepts(GraphNode node) =>
        !Derived(node.Metadata) && !CopiedSources(node.Metadata?.GetValueOrDefault("sources")) &&
        IsOriginalNode?.Invoke(node) != false;

    // Early exports marked a copy of an original with its source keys alone.
    private static bool CopiedSources(string? sources)
    {
        if (sources is null) return false;
        try
        {
            return JsonSerializer.Deserialize<string[]>(sources) is { Length: > 0 } keys &&
                keys.All(k => k?.Split('/', 2) is ["event" or "note" or "graph" or "log", _]);
        }
        catch (JsonException) { return false; }
    }

    internal bool Accepts(ChatMessage message)
    {
        if (Summary(message.Kind) || IsOriginalEvent?.Invoke(message) == false) return false;
        if (message.Metadata is null) return true;
        try
        {
            using var doc = JsonDocument.Parse(message.Metadata);
            return doc.RootElement.ValueKind != JsonValueKind.Object ||
                !doc.RootElement.EnumerateObject().Any(p => Derived(p.Name, p.Value.ToString()));
        }
        catch (JsonException) { return false; }
    }

    private static bool Summary(string kind) => kind.Equals("summary", StringComparison.OrdinalIgnoreCase) ||
        kind.EndsWith(".summary", StringComparison.OrdinalIgnoreCase);

    private static bool Derived(IReadOnlyDictionary<string, string>? metadata) =>
        metadata?.Any(p => Derived(p.Key, p.Value)) == true;

    private static bool Derived(string key, string value) =>
        key.StartsWith("dream.", StringComparison.OrdinalIgnoreCase) ||
        (key.Equals("cache", StringComparison.OrdinalIgnoreCase) && bool.TryParse(value, out var cache) && cache) ||
        (key.Equals("kind", StringComparison.OrdinalIgnoreCase) && Summary(value));
}
