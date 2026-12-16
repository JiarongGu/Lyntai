using System.Collections.Immutable;
using System.Text.Json;
using Lyntai.Inference;
using Lyntai.Memory;
using Lyntai.Storage;

namespace Lyntai.Dreaming;

/// <summary>One disabled catalogue row holds a selection and the generations approved for it.
/// Serialize source edits and withdrawals with publication at the host boundary.</summary>
public sealed class DreamJournal(ICuratedMemoryStore catalogue, ITextClientFactory clients,
    IConversationStore? conversations = null, IMemoryStore? log = null, IMemoryGraphStore? graph = null,
    IMemoryEngineFactory? engines = null, DreamSourcePolicy? policy = null)
{
    private const string Kind = "dream.journal";
    private readonly DreamSourcePolicy _policy = policy ?? new();
    private readonly IRevisionedCuratedMemoryStore _notes = catalogue as IRevisionedCuratedMemoryStore
        ?? throw new NotSupportedException("Publishing dreams needs revision-checked curated memory.");

    /// <summary>Create once and keep the returned catalogue id. A new book has no active generation.</summary>
    public Task<long> CreateAsync(DreamScope selection, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(selection.TaskKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(selection.Scope);
        var initial = new DreamState(Guid.NewGuid(), selection, 1, []);
        return _notes.AddAsync(Kind, JsonSerializer.Serialize(initial), enabled: false, taskKey: selection.TaskKey,
            scope: selection.Scope, ct: ct);
    }

    public async Task<DreamSnapshot> ReadAsync(long book, CancellationToken ct = default)
    {
        var state = await LoadAsync(book, ct);
        var (sources, links) = await SourcesAsync(state.Selection, ct);
        return new(book, state, sources, links);
    }

    /// <summary>Read without learning. With no named client, propose exact merges only.</summary>
    public async Task<DreamPlan> ProposeAsync(long book, DreamOptions? options = null, CancellationToken ct = default)
    {
        var before = await ReadAsync(book, ct);
        if (before.Stale) throw new InvalidOperationException("Clear the invalidated generations before dreaming again.");
        return new(before, await DreamPlanner.PlanAsync(before, clients, options, ct));
    }

    /// <summary>Approve exactly the reviewed generation. Empty, stale or already applied plans return false.</summary>
    public async Task<bool> ApplyAsync(DreamPlan plan, CancellationToken ct = default)
    {
        if (plan.After.Changes.IsEmpty) return false;
        var now = await ReadAsync(plan.Before.Book, ct);
        if (now.State.Journal != plan.Before.State.Journal || now.Revision != plan.Before.Revision ||
            now.Stale || now.Fingerprints.Count != plan.After.Inputs.Count ||
            plan.After.Inputs.Any(p => !now.Fingerprints.Contains(p))) return false;
        return await SelectAsync(now.Book, now.State, now.State.History.Add(plan.After), ct);
    }

    /// <summary>Pop only the named, unchanged head. A replacement, an edit or lost evidence refuses undo.</summary>
    public async Task<bool> UndoAsync(long book, Guid id, long revision, CancellationToken ct = default)
    {
        var now = await ReadAsync(book, ct);
        return now.Revision == revision && now.Active?.Id == id &&
            await SelectAsync(book, now.State, now.State.History.RemoveAt(now.State.History.Length - 1), ct);
    }

    /// <summary>Erase all derived material in this book, including stale generations. A concurrent update refuses it.</summary>
    public async Task<bool> ClearAsync(long book, long revision, CancellationToken ct = default)
    {
        var state = await LoadAsync(book, ct);
        return state.Revision == revision && await SelectAsync(book, state, [], ct);
    }

    private async Task<DreamState> LoadAsync(long book, CancellationToken ct)
    {
        var row = await _notes.GetAsync(book, ct);
        if (row is not { Kind: Kind, Enabled: false } ||
            JsonSerializer.Deserialize<DreamState>(row.Content) is not { } state ||
            state.Selection.TaskKey != row.TaskKey || state.Selection.Scope != row.Scope || state.Revision != row.Revision)
            throw new InvalidDataException("Missing or externally edited dream journal.");
        return state;
    }

    private async Task<bool> SelectAsync(long book, DreamState state, ImmutableArray<DreamGeneration> history,
        CancellationToken ct)
    {
        var next = state with { Revision = state.Revision + 1, History = history };
        var metadata = new Dictionary<string, string>();
        if (!history.IsEmpty) metadata["dream.id"] = history[^1].Id.ToString();
        return await _notes.UpdateAsync(book, state.Revision, content: JsonSerializer.Serialize(next),
            metadata: metadata, ct: ct) == CuratedUpdateOutcome.Updated;
    }

    private async Task<(ImmutableArray<DreamSource>, IReadOnlyList<GraphLink>)> SourcesAsync(
        DreamScope selection, CancellationToken ct)
    {
        var (task, scope, thread, engine, includeLog) = selection;
        var sources = ImmutableArray.CreateBuilder<DreamSource>();
        IReadOnlyList<GraphLink> links = [];
        if (thread is not null)
        {
            if (conversations is null) throw new NotSupportedException("No conversation store.");
            foreach (var m in await conversations.GetMessagesAsync(thread, ct))
                if (m.ThreadId == thread && !string.IsNullOrWhiteSpace(m.Payload) && _policy.Accepts(m))
                    sources.Add(new($"event/{m.Id}", m.Kind, m.Payload, m.CreatedAt, null, MemoryGrade.Associative, m.Seq));
        }
        if (includeLog)
        {
            if (log is null) throw new NotSupportedException("No memory log.");
            var entries = await log.RecallAsync(task, scope, limit: int.MaxValue, ct: ct);
            foreach (var e in entries.OrderBy(e => e.Id))
                if (e.TaskKey == task && e.Scope == scope && !string.IsNullOrWhiteSpace(e.Content) &&
                    _policy.IsOriginalLogEntry?.Invoke(e) != false)
                    sources.Add(new($"log/{e.Id}", "log", e.Content, e.CreatedAt, null, MemoryGrade.Associative));
        }
        if (engine is not null)
        {
            if (graph is not IPortableMemoryGraphStore portable || engines?.Get(engine) is not IViewableMemory owner)
                throw new NotSupportedException("Select a graph member with export and a read-only view.");
            var view = owner.ViewOf(task);
            if (!view.Engines.Contains(engine, StringComparer.Ordinal))
                throw new NotSupportedException($"Select a graph member of '{engine}' such as '{view.Engines.FirstOrDefault()}'.");
            var export = await portable.ExportAsync(engine, task, scope, ct);
            links = export.Links;
            foreach (var node in export.Nodes)
            {
                if (node.Engine != engine || node.Scope != scope || node.TaskKey != task || !_policy.Accepts(node)) continue;
                var reference = new MemoryRef(engine, node.Id.ToString(System.Globalization.CultureInfo.InvariantCulture));
                var read = await view.ExpandAsync(reference, hops: 0, ct: ct);
                if (read.Items.FirstOrDefault() is not { } entry || entry.Item.Reference != reference ||
                    entry.Item.Content != node.Content || entry.Item.Revision != node.Revision?.ToString(System.Globalization.CultureInfo.InvariantCulture))
                    throw new InvalidOperationException("Source changed while reading the graph.");
                if (entry.Standing == MemoryStanding.Current)
                    sources.Add(new($"graph/{reference.Id}", "graph", node.Content, node.CreatedAt, node.Revision, node.Grade));
            }
        }
        var notes = await _notes.ListAsync(enabledOnly: true, taskKey: task, scope: scope, ct: ct);
        foreach (var n in notes.OrderBy(n => n.Id))
            if (n.Kind != Kind && n.Enabled && n.TaskKey == task && n.Scope == scope &&
                !string.IsNullOrWhiteSpace(n.Content) && _policy.Accepts(n))
                sources.Add(new($"note/{n.Id}", n.Kind, n.Content, n.CreatedAt, n.Revision, _policy.GradeOf(n)));
        return (sources.ToImmutable(), links);
    }
}
