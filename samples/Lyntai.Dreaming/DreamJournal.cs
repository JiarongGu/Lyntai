using System.Collections.Immutable;
using System.Text.Json;
using Lyntai.Inference;
using Lyntai.Memory;
using Lyntai.Storage;

namespace Lyntai.Dreaming;

/// <summary>One disabled catalogue row holds a selection and the generations approved for it.
/// Serialize source edits and publication. For withdrawal, stop new work and cancel and await
/// proposals across all host instances before completing removal.</summary>
public sealed class DreamJournal(ICuratedMemoryStore catalogue, ITextClientFactory clients,
    IConversationStore? conversations = null, IMemoryStore? log = null, IMemoryGraphStore? graph = null,
    IMemoryEngineFactory? engines = null, DreamSourcePolicy? policy = null, IVectorStore? vectors = null)
{
    private const string Kind = "dream.journal";
    private readonly DreamSourcePolicy _policy = policy ?? new();
    private readonly IRevisionedCuratedMemoryStore _notes = catalogue as IRevisionedCuratedMemoryStore
        ?? throw new NotSupportedException("Publishing dreams needs revision-checked curated memory.");

    private sealed class Proposals
    {
        internal readonly CancellationTokenSource Stop = new();
        internal readonly TaskCompletionSource Drained = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal int Count;
        internal bool Clearing;
    }

    private readonly Dictionary<long, Proposals> _proposals = [];

    private Proposals ForBook(long book)
    {
        if (!_proposals.TryGetValue(book, out var group)) _proposals.Add(book, group = new());
        return group;
    }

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
        if (state.Pending != null)
            throw new InvalidOperationException($"Resume deletion of generation {state.History[^1].Id} first.");
        var (sources, links) = await SourcesAsync(state.Selection, ct);
        return new(book, state, sources, links);
    }

    /// <summary>Prepare a dream for review. A named client proposes entries and checks their support.
    /// Without one, only identical text can merge. Publication is separate.</summary>
    public async Task<DreamPlan> DreamAsync(long book, DreamOptions? options = null, CancellationToken ct = default)
    {
        Proposals group;
        lock (_proposals)
        {
            group = ForBook(book);
            if (group.Clearing) throw new InvalidOperationException("This journal is being cleared.");
            group.Count++;
        }
        try
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, group.Stop.Token);
            var before = await ReadAsync(book, linked.Token);
            if (before.Stale) throw new InvalidOperationException("Undo or clear the stale generation before dreaming again.");
            return new(before, await DreamPlanner.PlanAsync(before, clients, options, graph, linked.Token, _policy.Related));
        }
        finally
        {
            lock (_proposals)
            {
                if (--group.Count == 0)
                {
                    group.Drained.TrySetResult();
                    if (!group.Clearing)
                    {
                        _proposals.Remove(book);
                        group.Stop.Dispose();
                    }
                }
            }
        }
    }

    /// <summary>Approve exactly the reviewed generation. Empty, stale or already applied plans return false.</summary>
    public async Task<bool> ApplyAsync(DreamPlan plan, CancellationToken ct = default)
    {
        if (plan.After.Changes.IsEmpty) return false;
        var now = await ReadAsync(plan.Before.Book, ct);
        if (now.State.Journal != plan.Before.State.Journal || now.Revision != plan.Before.Revision ||
            now.Stale || now.Fingerprints.Count != plan.After.Inputs.Count ||
            plan.After.Inputs.Any(p => !now.Fingerprints.Contains(p))) return false;
        var generation = CarryForward(now, plan.After);
        if (generation.Outputs.Count(c => c.Accepted) > 3)
            throw new ArgumentException("Accept at most three short rules.", nameof(plan));
        if (!generation.DeleteOriginals)
            return await SelectAsync(now.Book, now.State, now.State.History.Add(generation), ct);

        var keys = generation.Changes.SelectMany(c => c.Evidence).Select(e => e.Key).ToHashSet();
        var pending = now.Fingerprints.Where(p => keys.Contains(p.Key)).ToImmutableDictionary();
        if (now.Sources.Any(s => pending.ContainsKey(s.Key) && s.Grade == MemoryGrade.Authoritative))
            throw new InvalidOperationException("A fold cannot remove an authoritative source.");
        if (_policy.RemoveOriginal == null && pending.Keys.Any(k =>
            !k.StartsWith("note/", StringComparison.Ordinal) && !k.StartsWith("graph/", StringComparison.Ordinal)))
            throw new NotSupportedException("Supply a host removal operation for events and log entries.");
        var compacted = generation with
        {
            Inputs = generation.Inputs.RemoveRange(keys),
            Changes = [.. generation.Changes.Select(c => c with
            {
                Evidence = [.. c.Evidence.Select(e => e with { Quote = "" })],
            })],
        };
        // Persist the replacement and the exact removal set before the first irreversible operation.
        if (!await SelectAsync(now.Book, now.State with { Pending = pending }, [compacted], ct)) return false;
        return await ResumeDeletionAsync(now.Book, generation.Id, ct);
    }

    private static DreamGeneration CarryForward(DreamSnapshot now, DreamGeneration next)
    {
        if (now.Active is not { } previous) return next;
        var replaced = next.Changes.Where(c => c.Revises != null)
            .ToDictionary(c => c.Revises!, c => c.Evidence.Select(e => e.Key).ToHashSet());
        var rebuilds = previous.Rebuilds.Where(r => !next.Changes.Any(c => c.Rebuilds == r.Key)).ToList();
        // A consolidated dream is replaced, not wrong, so its dependents stay as they are.
        var absorbed = next.Changes.SelectMany(c => c.Absorbs).ToHashSet();
        var folded = next.DeleteOriginals
            ? next.Changes.SelectMany(c => c.Evidence).Select(e => e.Key).ToHashSet() : [];
        var retained = ImmutableArray.CreateBuilder<DreamChange>();
        foreach (var change in previous.Outputs)
        {
            if (replaced.ContainsKey(change.Key) || absorbed.Contains(change.Key)) continue;
            if (change.Parents.Any(replaced.ContainsKey))
            {
                var keys = change.Evidence.Select(e => e.Key).ToHashSet();
                foreach (var parent in change.Parents)
                    if (replaced.TryGetValue(parent, out var extra)) keys.UnionWith(extra);
                replaced.Add(change.Key, keys);
                rebuilds.Add(new(change.Key, [.. keys]));
                continue;
            }
            if (change.Evidence.Any(e => folded.Contains(e.Key)) || next.Outputs.Any(c => c.Key == change.Key))
            {
                replaced.Add(change.Key, []);
                continue;
            }
            retained.Add(change with
            {
                Origin = change.Origin ?? previous.Id,
                OriginDate = change.OriginDate ?? previous.ProposedAt,
            });
        }
        return next with
        {
            Retained = retained.ToImmutable(),
            Rebuilds = [.. rebuilds.Where(r => !r.Sources.Any(folded.Contains))],
        };
    }

    /// <summary>Replace the host's context selection by approved rule key. An empty selection clears context.</summary>
    public async Task<bool> SetContextAsync(long book, long revision, IEnumerable<string> keys, CancellationToken ct = default)
    {
        var now = await ReadAsync(book, ct);
        if (now.Revision != revision || now.Active is not { } head) return false;
        var keep = keys.ToHashSet(StringComparer.Ordinal);
        if (keep.Count > 3 || !keep.IsSubsetOf(head.Outputs.Where(c => c.Promote).Select(c => c.Key)))
            throw new ArgumentException("Select up to three proposed rules.", nameof(keys));
        DreamChange Select(DreamChange change) => change with { Accepted = keep.Contains(change.Key) };
        var updated = head with
        {
            Changes = [.. head.Changes.Select(Select)],
            Retained = [.. head.Retained.Select(Select)],
        };
        return await SelectAsync(book, now.State, now.State.History.SetItem(now.State.History.Length - 1, updated), ct);
    }

    /// <summary>Finish a journaled deletion after interruption. Serialize all source changes, including
    /// policy changes, with this operation. A changed source refuses removal.</summary>
    public async Task<bool> ResumeDeletionAsync(long book, Guid generation, CancellationToken ct = default)
    {
        var state = await LoadAsync(book, ct);
        if (state.Pending is not { } pending || state.History.LastOrDefault()?.Id != generation) return false;
        var (sources, _) = await SourcesAsync(state.Selection, ct);
        var targets = sources.Where(s => pending.ContainsKey(s.Key)).ToList();
        if (targets.Any(s => pending[s.Key] != MemoryContentKey.Of(JsonSerializer.Serialize(s)) ||
            s.Grade == MemoryGrade.Authoritative)) throw new InvalidOperationException("A folded source changed.");
        foreach (var source in targets)
        {
            if (_policy.RemoveOriginal != null) await _policy.RemoveOriginal(source, ct);
            else if (source.Key.StartsWith("note/", StringComparison.Ordinal))
                await _notes.RemoveAsync(long.Parse(source.Key.AsSpan(5), System.Globalization.CultureInfo.InvariantCulture), ct);
            else if (source.Key.StartsWith("graph/", StringComparison.Ordinal) && state.Selection.GraphEngine is { } owner)
            {
                var id = source.Key[6..];
                // Remove the index first. Until the node goes, a retry can still find its identity.
                if (vectors != null)
                    await vectors.DeleteAsync(MemoryVectorCollection.For(owner, state.Selection.TaskKey, state.Selection.Scope), id, ct);
                await graph!.DeleteAsync(owner, [long.Parse(id, System.Globalization.CultureInfo.InvariantCulture)], ct);
            }
            else throw new NotSupportedException("Restore the host removal operation.");
        }
        var (remaining, _) = await SourcesAsync(state.Selection, ct);
        if (remaining.Any(s => pending.ContainsKey(s.Key)))
            throw new InvalidOperationException("A folded source remains.");
        return await SelectAsync(book, state with { Pending = null }, state.History, ct);
    }

    /// <summary>Pop the reviewed head and recover the newest valid predecessor. When no generation
    /// remains valid, use ClearAsync to erase the stale history.</summary>
    public async Task<bool> UndoAsync(long book, Guid id, long revision, CancellationToken ct = default)
    {
        var now = await ReadAsync(book, ct);
        if (now.Revision != revision || now.HeadId != id || now.History.IsEmpty || now.Active?.DeleteOriginals == true) return false;
        var remaining = now.Stale ? now.History : now.History.RemoveAt(now.History.Length - 1);
        return await SelectAsync(book, now.State, remaining, ct);
    }

    /// <summary>Cancel and drain this instance's proposals for the book before erasing its history.
    /// The host must also drain other instances. A concurrent update refuses the write.</summary>
    public async Task<bool> ClearAsync(long book, long revision, CancellationToken ct = default)
    {
        var state = await LoadAsync(book, ct);
        if (state.Revision != revision || state.Pending != null) return false;
        Proposals group;
        lock (_proposals)
        {
            group = ForBook(book);
            if (group.Clearing) return false;
            group.Clearing = true;
            if (group.Count == 0) group.Drained.TrySetResult();
        }
        try
        {
            // Cancellation callbacks may resume a proposal. Never run or wait for them under the lock.
            await Task.WhenAll(group.Stop.CancelAsync(), group.Drained.Task);
            return await SelectAsync(book, state, [], ct);
        }
        finally
        {
            lock (_proposals) _proposals.Remove(book);
            group.Stop.Dispose();
        }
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
