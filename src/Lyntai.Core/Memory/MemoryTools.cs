using System.Text;
using System.Text.Json;
using Lyntai.Agents;
using Lyntai.Text;

namespace Lyntai.Memory;

/// <summary>The model-facing half of graph memory: a pair of tools that let an agent open on a cheap index
/// and then dig where it turns out to need depth.
/// <para>Tool names are prefixed per engine (<c>project_recall</c>, <c>project_expand</c>) rather than a
/// single multiplexed tool taking an engine argument. Fewer tools would read better, but it would let the
/// model consult the WRONG memory — the same accuracy failure the authoritative/associative split exists to
/// prevent — and a wrong memory is worse than a missing one.</para>
/// <para>INTERNAL: consumers reach these through <c>AddMemoryTools</c> and never construct one, so this
/// type is an implementation detail rather than surface. It is exposed to the tests via
/// <c>InternalsVisibleTo</c>.</para></summary>
internal static partial class MemoryTools
{
    /// <summary>Separates the engine from the id in a reference the model echoes back. Engine names are
    /// caller-chosen and may contain <c>/</c>; ids are numeric or hex, so parsing on the LAST occurrence is
    /// unambiguous whatever the engine is called.</summary>
    internal const string RefSeparator = "::";

    /// <summary>The most items one recall-tool call may ask for. The model picks <c>limit</c>, so it is bounded
    /// the way <c>ExpandAsync</c> bounds <c>hops</c>: a model asking for a huge page must not scan the store,
    /// or ship every candidate to a verifier in one prompt.</summary>
    internal const int MaxRecallLimit = 50;

    /// <summary>Sanitize an engine name into something a tool name may contain — hierarchical member names
    /// carry <c>/</c>, which no provider accepts.</summary>
    internal static string ToolPrefix(string engineName)
    {
        var sb = new StringBuilder(engineName.Length);
        foreach (var ch in engineName)
            sb.Append(char.IsLetterOrDigit(ch) ? char.ToLowerInvariant(ch) : '_');
        return sb.ToString().Trim('_');
    }

    internal static string Format(MemoryRef reference) =>
        string.Concat(reference.Engine, RefSeparator, reference.Id);

    internal static MemoryRef? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var at = text.LastIndexOf(RefSeparator, StringComparison.Ordinal);
        return at <= 0 || at + RefSeparator.Length >= text.Length
            ? null
            : new MemoryRef(text[..at], text[(at + RefSeparator.Length)..]);
    }

    /// <summary>Render a recall as the observation fed back to the model; <paramref name="cosines"/>, where given, adds each
    /// item's vector similarity to the query.</summary>
    internal static string Render(MemoryRecall recall, IReadOnlyDictionary<MemoryRef, double>? cosines = null) =>
        JsonExtract.WriteObject(writer =>
    {
        writer.WriteString("ran", recall.Ran.ToString());
        writer.WriteStartArray("items");
        foreach (var item in recall.Items)
        {
            writer.WriteStartObject();
            writer.WriteString("ref", Format(item.Reference));
            writer.WriteString("headline", item.Headline);
            // ALWAYS written, null when withheld: an explicit null tells the model there is more text
            // to fetch, which is the affordance that makes it call expand. Omitting the key is silent.
            writer.WriteString("content", item.Content);
            writer.WriteString("grade", item.Grade.ToString());
            writer.WriteNumber("links", item.Degree);
            writer.WriteNumber("retrievability", Math.Round(item.Retrievability, 3));
            // only where it has some: an ended fact says so, and an untimed one is the observation it always was
            if (item.Validity is { } validity)
            {
                if (validity.From is { } from) writer.WriteString("validFrom", from);
                if (validity.To is { } to) writer.WriteString("validTo", to);
                if (validity.SupersededAt is { } at) writer.WriteString("supersededAt", at);
                if (validity.SupersededBy is { } by) writer.WriteString("supersededBy", Format(by));
                if (validity.EndedReason is { } reason) writer.WriteString("endedReason", reason);
            }
            // a writer's assertion with the other end in this page: attributed to whichever entry made it
            if (item.Relations is { Count: > 0 } relations)
            {
                writer.WriteStartArray("relations");
                foreach (var relation in relations)
                {
                    writer.WriteStartObject();
                    writer.WriteString("relation", relation.Relation.ToString().ToLowerInvariant());
                    writer.WriteString("other", Format(relation.Other));
                    writer.WriteBoolean("assertedByThis", relation.AssertedByThis);
                    writer.WriteEndObject();
                }
                writer.WriteEndArray();
            }
            // the state a confirmer reviewed: an end passes it back so it applies only to the entry as it was read
            if (item.Revision is { } revision) writer.WriteString("revision", revision);
            // an association says how it was made, so a model tells it from an answer: "from A, via precedes, 2 steps"
            if (item.Reach is { } reach)
            {
                writer.WriteStartObject("reach");
                writer.WriteNumber("steps", reach.Steps);
                writer.WriteString("from", Format(reach.From));
                writer.WriteString("via", reach.Kind.Length == 0 ? "untyped" : reach.Kind);
                writer.WriteEndObject();
            }
            if (cosines is not null && cosines.TryGetValue(item.Reference, out var cosine))
                writer.WriteNumber("cosine", Math.Round(cosine, 3));
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
    });

    private static string? ReadString(string argumentsJson, string name)
    {
        if (string.IsNullOrWhiteSpace(argumentsJson)) return null;
        try
        {
            // an empty string is absent: the model left the argument unset
            using var doc = JsonDocument.Parse(argumentsJson);
            return JsonExtract.StringProperty(doc.RootElement, name);
        }
        catch (JsonException) { return null; }
    }

    private static int? ReadInt(string argumentsJson, string name)
    {
        if (string.IsNullOrWhiteSpace(argumentsJson)) return null;
        try
        {
            using var doc = JsonDocument.Parse(argumentsJson);
            return doc.RootElement.ValueKind == JsonValueKind.Object &&
                   doc.RootElement.TryGetProperty(name, out var value) &&
                   value.TryGetInt32(out var n)
                ? n
                : null;
        }
        catch (JsonException) { return null; }
    }

    /// <summary>The recall tool for <paramref name="engine"/> — returns headlines, not full text.</summary>
    internal static ITool Recall(IMemoryEngine engine, string prefix, string taskKey, string? scope, string? lens = null) =>
        new FunctionTool(
            $"{prefix}_recall",
            async (argumentsJson, ct) =>
            {
                var (task, defaultScope) = MemoryToolScope.Resolve(taskKey, scope);
                var recall = await engine.RecallAsync(new MemoryQuery(
                    task,
                    ReadString(argumentsJson, "scope") ?? defaultScope,
                    ReadString(argumentsJson, "query"),
                    ReadInt(argumentsJson, "limit") is { } asked ? Math.Clamp(asked, 1, MaxRecallLimit) : null)
                    { Lens = lens },
                    ct).ConfigureAwait(false);
                return Render(recall);
            },
            $"Search remembered context in '{engine.Name}'. Returns short headlines with a 'ref' for each — " +
            $"call {prefix}_expand with a ref to read the full text and what it is linked to. Items marked " +
            "Authoritative are exact facts and already carry their full content.",
            """
            {"type":"object","properties":{
              "query":{"type":"string","description":"What to look for. Omit for the most recently used."},
              "scope":{"type":"string","description":"Optional variant to search within."},
              "limit":{"type":"integer","description":"Maximum items to return, at most 50."}
            }}
            """);

    /// <summary>The lookup tool for <paramref name="engine"/>: a recall through the <see cref="MemoryLenses.Lookup"/> lens that
    /// changes nothing it reads and gives each item's vector similarity to the query, so a model can read "nothing close" — an
    /// empty page, or only low values — rather than take the nearest thing as an answer.</summary>
    internal static ITool Lookup(IMemoryEngine engine, string prefix, string taskKey, string? scope) =>
        new FunctionTool(
            $"{prefix}_lookup",
            async (argumentsJson, ct) =>
            {
                var (task, defaultScope) = MemoryToolScope.Resolve(taskKey, scope);
                var recall = await engine.RecallAsync(new MemoryQuery(
                    task,
                    ReadString(argumentsJson, "scope") ?? defaultScope,
                    ReadString(argumentsJson, "query"),
                    ReadInt(argumentsJson, "limit") is { } asked ? Math.Clamp(asked, 1, MaxRecallLimit) : null)
                    { Lens = MemoryLenses.Lookup, Explain = true },
                    ct).ConfigureAwait(false);
                return Render(recall, CosinesOf(recall));
            },
            $"Look up facts in '{engine.Name}' without changing what it remembers. Each item carries 'cosine', how close its " +
            "meaning is to the query (1 is identical); an empty result or only low values means nothing close is known.",
            """
            {"type":"object","required":["query"],"properties":{
              "query":{"type":"string","description":"What to look up."},
              "scope":{"type":"string","description":"Optional variant to search within."},
              "limit":{"type":"integer","description":"Maximum items to return, at most 50."}
            }}
            """);

    // the vector channel's own value for each candidate (D382); under its hub correction that is the corrected score (D396)
    private static Dictionary<MemoryRef, double> CosinesOf(MemoryRecall recall)
    {
        var cosines = new Dictionary<MemoryRef, double>();
        foreach (var candidate in recall.Candidates ?? [])
            foreach (var rank in candidate.Ranks.Span)
                if (string.Equals(rank.Source, "semantic", StringComparison.Ordinal) && rank.Relevance is { } value)
                    cosines[candidate.Reference] = value;
        return cosines;
    }

    /// <summary>The expand tool for <paramref name="engine"/> — full text plus neighbours.</summary>
    internal static ITool Expand(IMemoryEngine engine, string prefix, string taskKey, string? scope, string? lens = null) =>
        new FunctionTool(
            $"{prefix}_expand",
            async (argumentsJson, ct) =>
            {
                var reference = Parse(ReadString(argumentsJson, "ref"));
                if (reference is not MemoryRef target)
                    return """{"error":"pass the 'ref' of an item returned by the matching recall tool"}""";
                if (engine is not IExpandableMemory expandable)
                    return """{"error":"this memory cannot be expanded"}""";

                // an id is an engine-wide number, so the tool pinned to one task asks the engine to keep to it
                var (task, _) = MemoryToolScope.Resolve(taskKey, scope);
                var recall = await expandable
                    .ExpandAsync(new MemoryExpansion(target) { Hops = ReadInt(argumentsJson, "hops") ?? 1, TaskKey = task, Lens = lens }, ct)
                    .ConfigureAwait(false);
                // an empty answer is a missing entry or one of another task, and the model is told only that
                return recall.Items.Count == 0
                    ? """{"error":"no such item in this task's memory; pass a 'ref' returned by the matching recall tool"}"""
                    : Render(recall);
            },
            $"Read the full text of one item in '{engine.Name}' and the headlines of what it is linked to. " +
            $"Pass the 'ref' from a {prefix}_recall result.",
            """
            {"type":"object","required":["ref"],"properties":{
              "ref":{"type":"string","description":"The 'ref' of an item from the matching recall tool."},
              "hops":{"type":"integer","description":"How far to walk from it. Defaults to 1."}
            }}
            """);
}
