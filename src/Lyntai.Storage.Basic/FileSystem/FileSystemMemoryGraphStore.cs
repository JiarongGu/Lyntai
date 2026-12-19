using Lyntai.Memory;
using Lyntai.Storage.InMemory;
using Microsoft.Extensions.Logging;

namespace Lyntai.Storage.FileSystem;

/// <summary>
/// <see cref="IMemoryGraphStore"/> as <c>graph/&lt;engine&gt;/&lt;task&gt;/&lt;scope&gt;/000001.md</c> — one memory per
/// file, its content as the body — with the engine's machine state in <c>graph/&lt;engine&gt;/state/</c>:
/// <c>journal.jsonl</c> (totals, decay state, edges, subjects) and <c>reviews.jsonl</c>, both append-only.
/// <para><b>A recall changes no memory file</b>: its write-back is two appends, where rewriting each recalled
/// memory's file costs about ten times as much (<c>docs/DECISIONS.md</c> D174). The semantics are the in-memory
/// store's — both run <see cref="MemoryGraphState"/> — and each change is written to disk before it is applied.</para>
/// <para><b>The journal line is the commit</b> (<c>docs/DECISIONS.md</c> D402). A write's memory files the journal cannot
/// rebuild (a new or refreshed entry's) land first, then ONE journal line holding all of the change, then the files it can
/// rebuild (an ended entry's), which a restart catches up from that line. A failed commit takes back the files before it: a new
/// entry's is deleted, a refreshed one's rewritten as it was. A keyed end or confirmation writes its file, then one line holding
/// its effect and its receipt (D407).</para>
/// <para><b>Not whole for a refresh.</b> A crash between a refreshed entry's file and the commit, or a take-back that also fails,
/// leaves the refreshed fields on disk with the entry's state, the totals and any receipt as they were, and a restart reads
/// exactly that. A new entry's file left so has no state; a load skips it with a warning, and nothing deletes it.</para>
/// </summary>
internal sealed class FileSystemMemoryGraphStore(FileSystemRoot root, Func<DateTimeOffset>? clock = null,
    int compactionFloor = 4096) : ICountableMemoryGraphStore, IPortableMemoryGraphStore, IConfirmableMemoryGraphStore,
    ITypedLinkMemoryGraphStore, ISupersedingMemoryGraphStore, IConditionalDeleteMemoryGraphStore
{
    private const string StateDirectory = "state";

    /// <summary>One engine's directory and its two journals, plus the journal lines of memories whose file
    /// exists but did not load — kept through compaction, so repairing the file restores what it learned.</summary>
    private sealed class EngineFiles(string directory, GraphJournal journal, GraphJournal reviews)
    {
        public string Directory { get; } = directory;
        public GraphJournal Journal { get; } = journal;
        public GraphJournal Reviews { get; } = reviews;
        public string? Engine { get; set; }
        public List<(string Line, long[] Ids)> Orphans { get; } = [];
    }

    private readonly Lock _lock = new();
    private readonly string _directory = root.Combine("graph");
    private readonly MemoryGraphState _graph = new(clock ?? (() => DateTimeOffset.UtcNow));
    private readonly Dictionary<string, EngineFiles> _byDirectory = new(StringComparer.Ordinal);
    private readonly Dictionary<string, EngineFiles> _byEngine = new(StringComparer.Ordinal);
    // every file that loaded as a memory's id — the LAST by name is the one written, as the key-value store does
    private readonly Dictionary<long, List<string>> _files = [];
    private readonly HashSet<long> _unreadable = []; // ids of memory files on disk that did not load
    private bool _loaded;

    // ---- loading --------------------------------------------------------------------------------------------

    private void Load()
    {
        if (_loaded) return;
        var totals = new Dictionary<string, GraphTotals>(StringComparer.Ordinal);
        // keyed by the journal as well: a memory reads its state from its own engine's journal only, so a stray
        // line for its id elsewhere (a failed write's) can never override it
        var states = new Dictionary<(EngineFiles Files, long Id), (NodeLine Line, string Raw)>();
        var edges = new Dictionary<GraphEdgeKey, (EdgeLine Line, string Raw, EngineFiles Files)>();
        var subjects = new Dictionary<(string, long), (SubjectsLine Line, string Raw, EngineFiles Files)>();
        var reviews = new Dictionary<long, MemoryReview>();
        var receipts = new Dictionary<(string, string, string), (string Engine, GraphReceipt Receipt)>();
        var ends = new Dictionary<long, EndedLine>();
        var confirms = new Dictionary<long, ConfirmedLine>();
        var records = new List<(GraphNodeRecord Record, string File, EngineFiles Files)>();
        var onDisk = new HashSet<long>();
        long highWater = 0, reviewHighWater = 0;

        if (Directory.Exists(_directory))
            foreach (var dir in Directory.EnumerateDirectories(_directory).Order(StringComparer.Ordinal))
            {
                var files = Files(dir);
                var keys = new HashSet<string>(StringComparer.Ordinal);
                Action<GraphLine, string> take = null!;
                take = (line, raw) =>
                {
                    switch (line)
                    {
                        case TotalsLine t: totals[t.Engine] = t.Totals; files.Engine ??= t.Engine; keys.Add("t" + t.Engine); break;
                        case NodeLine n: states[(files, n.Id)] = (n, raw); keys.Add("n" + n.Id); break;
                        case EdgeLine e: edges[e.Key] = (e, raw, files); keys.Add($"e{e.Key}"); break;
                        case EdgeRemovedLine u: edges.Remove(u.Key); keys.Add($"e{u.Key}"); break;
                        case SubjectsLine s: subjects[(s.Engine, s.NodeId)] = (s, raw, files); keys.Add($"s{s.Engine}\n{s.NodeId}"); break;
                        case ReceiptLine r:
                            receipts[(r.Engine, r.Receipt.TaskKey, r.Receipt.Key)] = (r.Engine, r.Receipt);
                            keys.Add($"r{r.Engine}\n{r.Receipt.TaskKey}\n{r.Receipt.Key}");
                            break;
                        // a supersession's lines are ONE journal line: read as the lines it holds, or not at all
                        case BatchLine b:
                            foreach (var (inner, innerRaw) in b.Lines) take(inner, innerRaw);
                            break;
                        case EndedLine x:
                            if (!ends.TryGetValue(x.Id, out var seen) || seen.Revision < x.Revision) ends[x.Id] = x;
                            keys.Add("x" + x.Id);
                            break;
                        case ConfirmedLine c:
                            if (!confirms.TryGetValue(c.Id, out var held) || held.Revision < c.Revision) confirms[c.Id] = c;
                            keys.Add("c" + c.Id);
                            break;
                    }
                };
                files.Journal.Load(take);
                files.Journal.Baseline = keys.Count;
                files.Reviews.Load((line, _) =>
                {
                    if (line is ReviewLine r) reviews[r.Review.Id] = r.Review;
                });
                files.Engine ??= files.Journal.Engine ?? files.Reviews.Engine;
                highWater = Math.Max(highWater, files.Journal.HighWater);
                reviewHighWater = Math.Max(reviewHighWater, files.Reviews.HighWater);

                foreach (var scopeDir in Directory.EnumerateDirectories(dir)
                             .Where(d => Path.GetFileName(d) != StateDirectory)
                             .SelectMany(Directory.EnumerateDirectories)
                             .Order(StringComparer.Ordinal))
                {
                    onDisk.UnionWith(FileSystemRoot.NumberedIds(scopeDir));
                    records.AddRange(root.Load(scopeDir, (file, h, body) => (Parse(h, body), file, files)));
                }
            }

        var restore = new GraphChange();
        foreach (var (engine, t) in totals) restore.Totals.Add((engine, t));
        var live = new HashSet<long>();
        foreach (var group in records.GroupBy(r => r.Record.Id))
        {
            var (record, file, files) = group.OrderBy(r => r.File, StringComparer.Ordinal).Last();
            if (!states.TryGetValue((files, record.Id), out var state))
            {
                root.Logger.LogWarning("skipping {File}: its engine's journal holds no state for memory {Id}", file, record.Id);
                continue;
            }
            // an end or a keyed confirmation committed to the journal whose memory file lags it: the journal line is the newer
            // truth, and the file is rewritten below. Both are judged against the FILE's revision, since a compaction writes both
            var fileRevision = record.Revision;
            if (confirms.TryGetValue(record.Id, out var confirm) && confirm.Revision > fileRevision)
            {
                record = record with { ConfirmedAt = confirm.At.ToUniversalTime(), Revision = Math.Max(record.Revision, confirm.Revision) };
                _stale.Add(record.Id);
            }
            if (ends.TryGetValue(record.Id, out var end) && end.Revision > fileRevision)
            {
                record = record with
                {
                    EndedReason = end.Reason, SupersededBy = end.By, SupersededAt = end.At?.ToUniversalTime(),
                    ValidTo = end.ValidTo?.ToUniversalTime() ?? record.ValidTo, Revision = Math.Max(record.Revision, end.Revision),
                };
                _stale.Add(record.Id);
            }
            restore.Nodes.Add((null, new GraphRow(record, state.Line.State)));
            _files[record.Id] = [.. group.Select(r => r.File).Order(StringComparer.Ordinal)];
            files.Engine ??= record.Engine;
            live.Add(record.Id);
        }
        _unreadable.UnionWith(onDisk.Except(records.Select(r => r.Record.Id)));

        foreach (var ((files, id), (_, raw)) in states.Where(s => !live.Contains(s.Key.Id)))
            if (_unreadable.Contains(id)) files.Orphans.Add((raw, [id]));
        foreach (var (key, (line, raw, files)) in edges)
            if (live.Contains(key.From) && live.Contains(key.To)) restore.Edges.Add((key, line.Edge));
            else files.Orphans.Add((raw, [key.From, key.To]));
        foreach (var ((engine, id), (line, raw, files)) in subjects)
            if (live.Contains(id)) restore.Subjects.Add((engine, id, line.Subjects));
            else files.Orphans.Add((raw, [id]));
        restore.Reviews.AddRange(reviews.Values.OrderBy(r => r.Id));

        _graph.Apply(restore);
        // a receipt answers only while its entry is held and reached its revision; expiry is the asking engine's to judge
        var unlanded = _graph.Restore(receipts.Values);
        _graph.Reserve(
            new[] { highWater }.Concat(states.Keys.Select(k => k.Id)).Concat(onDisk).Concat(records.Select(r => r.Record.Id))
                .Concat(edges.Keys.SelectMany(k => new[] { k.From, k.To })).Max(),
            reviews.Keys.Append(reviewHighWater).Max());
        foreach (var files in _byDirectory.Values)
        {
            files.Orphans.RemoveAll(o => !Keeps(o.Ids));
            if (files.Engine is { } engine) _byEngine.TryAdd(engine, files);
        }
        _loaded = true;
        FlushStale();
        // a receipt whose effect never landed is compacted away NOW: a later write could bring its entry to the revision it names
        foreach (var engine in unlanded.Select(u => u.Engine).Distinct(StringComparer.Ordinal)) Compact(FilesOf(engine));
    }

    // Memory files that lag the graph: an ended entry's file is rewritten after the commit that holds its end, so a file write
    // that failed (or a crash before it) leaves the file behind the journal until this catches it up.
    private readonly HashSet<long> _stale = [];

    private void FlushStale()
    {
        foreach (var id in _stale.ToList())
        {
            if (_graph.Row(id) is not { } row || !_files.TryGetValue(id, out var names)) { _stale.Remove(id); continue; }
            try
            {
                root.Write(names[^1], MemoryFile(row.Record));
                _stale.Remove(id);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                root.Logger.LogWarning(ex, "could not rewrite the memory file of {Id}; its end or confirmation stands in the journal and is retried", id);
            }
        }
    }

    // An orphan is worth keeping only while a memory file it belongs to exists but cannot be read.
    private bool Keeps(long[] ids) =>
        ids.Any(_unreadable.Contains) && ids.All(id => _unreadable.Contains(id) || _graph.Row(id) is not null);

    private static GraphNodeRecord Parse(RecordFields h, string body) => new(
        h.Long("id") ?? throw new FormatException("'id' is required"), h.RequiredString("engine"),
        h.RequiredString("task"), h.RequiredString("scope"), h.RequiredString("headline"), body,
        h.RequiredString("grade") switch
        {
            "associative" => MemoryGrade.Associative,
            "authoritative" => MemoryGrade.Authoritative,
            var other => throw new FormatException($"'{other}' is not a grade"),
        },
        h.Time("created") ?? throw new FormatException("'created' is required"), MemoryGraphState.Own(h.Map("metadata")),
        ValidFrom: h.Time("validFrom"), ValidTo: h.Time("validTo"), SupersededBy: h.Long("supersededBy"),
        SupersededAt: h.Time("supersededAt"), EndedReason: h.String("endedReason"), Revision: h.Long("revision") ?? 0,
        Recheck: h.String("recheck"), ConfirmedAt: h.Time("confirmedAt"));

    // the valid-time fields are written only where set, so a memory that never had any is the file it always was
    private static string MemoryFile(GraphNodeRecord r)
    {
        var header = new RecordHeader()
            .Add("id", r.Id).Add("engine", r.Engine).Add("task", r.TaskKey).Add("scope", r.Scope)
            .Add("headline", r.Headline).Add("grade", r.Grade == MemoryGrade.Authoritative ? "authoritative" : "associative")
            .Add("created", r.CreatedAt).Add("metadata", r.Metadata);
        if (r.ValidFrom is { } from) header.Add("validFrom", from);
        if (r.ValidTo is { } to) header.Add("validTo", to);
        if (r.SupersededAt is { } at) header.Add("supersededAt", at);
        if (r.SupersededBy is { } by) header.Add("supersededBy", by);
        if (r.EndedReason is { } reason) header.Add("endedReason", reason);
        if (r.Revision > 0) header.Add("revision", r.Revision);
        if (r.Recheck is { } recheck) header.Add("recheck", recheck);
        if (r.ConfirmedAt is { } confirmed) header.Add("confirmedAt", confirmed);
        return RecordFile.Write(header, r.Content);
    }

    // ---- the files an engine writes -------------------------------------------------------------------------

    private EngineFiles Files(string directory)
    {
        if (_byDirectory.TryGetValue(directory, out var files)) return files;
        var state = Path.Combine(directory, StateDirectory);
        files = new EngineFiles(directory,
            new GraphJournal(root, Path.Combine(state, "journal.jsonl"), compactionFloor),
            new GraphJournal(root, Path.Combine(state, "reviews.jsonl"), compactionFloor));
        return _byDirectory[directory] = files;
    }

    private EngineFiles FilesOf(string engine)
    {
        if (_byEngine.TryGetValue(engine, out var files)) return files;
        files = Files(Path.Combine(_directory, RecordName.For(engine)));
        files.Engine = engine;
        return _byEngine[engine] = files;
    }

    private void Commit(GraphChange change, string engine) => ApplyAndCompact(change, Journal(change, engine));

    // Each line goes to the journal of the engine that OWNS the record — a memory and its outgoing edges to the
    // memory's engine, totals and subjects to the calling engine — so compacting one engine re-emits exactly
    // what its journal holds. An `ended` or `confirmed` row adds the line a restart rewrites its memory file from; `atomic` makes
    // each journal's lines ONE line, read whole or not at all.
    private List<EngineFiles> Journal(GraphChange change, string engine, bool atomic = false, IEnumerable<GraphRow>? ended = null,
        IEnumerable<GraphRow>? confirmed = null)
    {
        var batches = new Dictionary<EngineFiles, List<string>>();
        void Add(string owner, string line)
        {
            var files = FilesOf(owner);
            if (!batches.TryGetValue(files, out var lines)) batches[files] = lines = [];
            lines.Add(line);
        }

        foreach (var (e, totals) in change.Totals) Add(e, GraphLines.Totals(e, totals));
        foreach (var (_, row) in change.Nodes) Add(row.Record.Engine, GraphLines.Node(row.Id, row.State));
        foreach (var (key, edge) in change.Edges) Add(_graph.Row(key.From)?.Record.Engine ?? engine, GraphLines.Edge(key, edge));
        foreach (var key in change.RemovedEdges) Add(_graph.Row(key.From)?.Record.Engine ?? engine, GraphLines.EdgeRemoved(key));
        foreach (var (e, id, subjects) in change.Subjects) Add(e, GraphLines.Subjects(e, id, subjects));
        // a receipt follows its effect lines: a torn tail cuts it first, so it never outlives them (an `ended` line, after it,
        // is journaled only in a batch, which is read whole or not at all)
        foreach (var (e, receipt) in change.Receipts) Add(e, GraphLines.Receipt(e, receipt));
        var misread = false;   // by a journal reader of the previous schema
        foreach (var row in ended ?? []) { Add(row.Record.Engine, EndedLine(row)); misread = true; }
        foreach (var row in confirmed ?? []) { Add(row.Record.Engine, ConfirmedLine(row)); misread = true; }
        foreach (var (files, lines) in batches)
        {
            if (misread) files.Journal.Raise(files.Engine!, _graph.NextId - 1);
            if (atomic) files.Journal.AppendBatch(lines, files.Engine!, _graph.NextId - 1);
            else files.Journal.Append(lines, files.Engine!, _graph.NextId - 1);
        }
        return [.. batches.Keys];
    }

    private void ApplyAndCompact(GraphChange change, List<EngineFiles> journaled)
    {
        _graph.Apply(change);
        foreach (var files in journaled.Where(f => f.Journal.NeedsCompaction)) Compact(files);
    }

    // false when the journal could not be rewritten, so it keeps every line it held
    private bool Compact(EngineFiles files)
    {
        var engine = files.Engine!;
        var rows = _graph.Rows.Where(r => r.Record.Engine == engine).ToList();
        List<string> lines = [GraphLines.Totals(engine, _graph.Totals(engine))];
        lines.AddRange(rows.Select(r => GraphLines.Node(r.Id, r.State)));
        lines.AddRange(rows.SelectMany(r => _graph.EdgesFrom(r.Id)).Select(e => GraphLines.Edge(e.Key, e.Edge)));
        lines.AddRange(_graph.SubjectSets.Where(s => s.Engine == engine).Select(s => GraphLines.Subjects(s.Engine, s.NodeId, s.Subjects)));
        lines.AddRange(_graph.ReceiptsOf(engine).Select(r => GraphLines.Receipt(r.Engine, r.Receipt)));
        // a memory file still behind the graph keeps the line that lets a restart catch it up
        lines.AddRange(_stale.Select(_graph.Row).OfType<GraphRow>().Where(r => r.Record.Engine == engine).SelectMany(CatchUpLines));
        files.Orphans.RemoveAll(o => !Keeps(o.Ids));
        lines.AddRange(files.Orphans.Select(o => o.Line));
        return files.Journal.Rewrite(lines, engine, _graph.NextId - 1);
    }

    private static IEnumerable<string> CatchUpLines(GraphRow r)
    {
        if (r.Record.ConfirmedAt is not null) yield return ConfirmedLine(r);
        if (MemoryGraphState.StatesEnd(r)) yield return EndedLine(r);
    }

    // the end fields of a row whose memory file may lag its commit, which a restart applies to a file that lags them
    private static string EndedLine(GraphRow r) => GraphLines.Ended(r.Id, r.Record.EndedReason, r.Record.SupersededBy,
        r.Record.SupersededAt, r.Record.Revision, r.Record.ValidTo);

    private static string ConfirmedLine(GraphRow r) => GraphLines.Confirmed(r.Id, r.Record.ConfirmedAt!.Value, r.Record.Revision);

    // A commit that failed takes back the memory files written before it, so no file outlives a write that did not land: a new
    // entry's file is deleted, a refreshed one's rewritten as it was. Best effort — the commit's own failure is the one reported.
    private void TakeBack(IEnumerable<(GraphRow? Before, string File)> written)
    {
        foreach (var (before, file) in written)
            try
            {
                if (before is null) FileSystemRoot.Delete(file);
                else root.Write(file, MemoryFile(before.Record));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                root.Logger.LogWarning(ex, "could not take back {File} after its write failed to commit", file);
            }
    }

    // ---- writes ---------------------------------------------------------------------------------------------

    public Task<long> UpsertAsync(GraphNodeWrite write, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(write);
        ct.ThrowIfCancellationRequested();
        lock (_lock)
        {
            Load();
            return Task.FromResult(WriteUpsert(_graph.PlanUpsert(write), write.Engine));
        }
    }

    // The upsert's disk steps for a planned change, with or without a receipt riding in it: the receipt is one more line of the
    // commit, so a keyed write is exactly as durable as an un-keyed one and no more fragile.
    private long WriteUpsert(GraphChange change, string engine)
    {
        var (before, after) = change.Nodes[0];
        var file = before is null ? NewFile(after) : _files[after.Id][^1];
        var rewrite = before is null || !MemoryGraphState.SameRecord(before.Record, after.Record);
        var written = new List<(GraphRow?, string)>();
        List<EngineFiles> journaled;
        try
        {
            if (rewrite)
            {
                root.Write(file, MemoryFile(after.Record));
                written.Add((before, file));
            }
            journaled = Journal(change, engine, atomic: true);
        }
        catch
        {
            TakeBack(written);
            // a file that could not be taken back still holds the id, and a restart reserves it — so this process must too
            if (before is null) _graph.Reserve(after.Id, 0);
            throw;
        }
        if (before is null) _files[after.Id] = [file];
        ApplyAndCompact(change, journaled);
        return after.Id;
    }

    private string NewFile(GraphRow row) => Path.Combine(FilesOf(row.Record.Engine).Directory, RecordName.For(row.Record.TaskKey),
        RecordName.For(row.Record.Scope), FileSystemRoot.IdFile(row.Id));

    // ---- keyed writes: the effect and its receipt are one change, written as the un-keyed call writes it -----------------

    public Task<GraphReceipt?> ReceiptAsync(string engine, string taskKey, string key, DateTimeOffset now,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        lock (_lock)
        {
            Load();
            return Task.FromResult(_graph.LiveReceipt(engine, taskKey, key, now));
        }
    }

    public Task<GraphKeyed<long>> UpsertKeyedAsync(GraphNodeWrite write, GraphOperationKey key, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(write);
        ArgumentNullException.ThrowIfNull(key);
        ct.ThrowIfCancellationRequested();
        lock (_lock)
        {
            Load();
            var change = _graph.PlanUpsertKeyed(write, key, out var result);
            if (change.Nodes.Count > 0) WriteUpsert(change, write.Engine);
            return Task.FromResult(result);
        }
    }

    public Task<GraphSupersedeResult> SupersedeWithAsync(GraphNodeWrite successor, IReadOnlyList<GraphPredecessor> predecessors,
        string? reason, DateTimeOffset at, GraphOperationKey? key, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(successor);
        ArgumentNullException.ThrowIfNull(predecessors);
        ct.ThrowIfCancellationRequested();
        lock (_lock)
        {
            Load();
            var change = _graph.PlanSupersedeWith(successor, predecessors, reason, at, key, out var result);
            if (change.Nodes.Count == 0) return Task.FromResult(result);   // answered by a receipt, or not applied

            var (before, after) = change.Nodes[0];
            var file = before is null ? NewFile(after) : _files[after.Id][^1];
            var written = new List<(GraphRow?, string)>();
            List<EngineFiles> journaled;
            try
            {
                // The class's rule: the successor's file, the commit holding the successor, every end and the receipt, then the
                // predecessors' files. A torn commit leaves a REFRESHED successor's refresh applied and the supersession not.
                if (before is null || !MemoryGraphState.SameRecord(before.Record, after.Record))
                {
                    root.Write(file, MemoryFile(after.Record));
                    written.Add((before, file));
                }
                journaled = Journal(change, successor.Engine, atomic: true, ended: Predecessors(change));
            }
            catch
            {
                TakeBack(written);
                if (before is null) _graph.Reserve(after.Id, 0);
                throw;
            }
            if (before is null) _files[after.Id] = [file];
            CommitEnds(change, journaled, Predecessors(change));
            return Task.FromResult(result);
        }
    }

    public Task<GraphKeyed<bool>> LinkKeyedAsync(string engine, long from, long to, string kind, double weight,
        GraphOperationKey key, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(key);
        ct.ThrowIfCancellationRequested();
        lock (_lock)
        {
            Load();
            var change = _graph.PlanLinkKeyed(engine, new GraphEdgeWrite(from, to, kind, weight), key, out var result);
            // the edge line and the receipt line are one append
            if (change.Edges.Count > 0 || change.Receipts.Count > 0) Commit(change, engine);
            return Task.FromResult(result);
        }
    }

    public Task<GraphKeyed<GraphConfirmResult>> ConfirmKeyedAsync(string engine, GraphConfirm confirm, GraphOperationKey key,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(confirm);
        ct.ThrowIfCancellationRequested();
        lock (_lock)
        {
            Load();
            var change = _graph.PlanConfirmKeyed(engine, confirm, key, out var result);
            WriteThenCommit(change, engine, ended: false);
            return Task.FromResult(result);
        }
    }

    public Task<GraphKeyed<GraphEndResult>> EndKeyedAsync(string engine, GraphEnd end, GraphOperationKey key,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(end);
        ct.ThrowIfCancellationRequested();
        lock (_lock)
        {
            Load();
            var change = _graph.PlanEndKeyed(engine, end, key, out var result);
            WriteThenCommit(change, engine, ended: true);
            return Task.FromResult(result);
        }
    }

    /// <summary>A keyed end's or confirmation's disk steps, in D402's order (D407): the memory file the un-keyed call writes, then ONE
    /// journal line holding the effect (an <c>ended</c> or <c>confirmed</c> line, which a restart catches a lagging file up from) and
    /// the receipt. A file that cannot be written journals nothing. A line that cannot be journaled takes the file back — first
    /// compacting the journal from the graph, which never took the change, wherever the append may have left bytes behind.
    /// <para>Where it did and that compaction is refused, the line, receipt and all, may stand on disk with nothing able to remove it:
    /// the file is then left as written and this process takes the effect too, without its receipt, so no receipt can ever answer for
    /// an effect the entry lacks. The call still fails. A crash between the file and the line leaves the same on disk: the effect
    /// with no receipt, which a repeat finds already there. So does a take-back that fails, though this process holds the entry as
    /// it was until a restart.</para></summary>
    private void WriteThenCommit(GraphChange change, string engine, bool ended)
    {
        if (change.Receipts.Count == 0) return;
        var rows = change.Nodes.Select(n => n.After).ToList();
        var written = new List<(GraphRow?, string)>();
        var files = FilesOf(engine);
        List<EngineFiles> journaled;
        try
        {
            foreach (var (before, after) in change.Nodes)
            {
                var file = _files[after.Id][^1];
                root.Write(file, MemoryFile(after.Record));
                written.Add((before, file));
            }
            var receipts = new GraphChange();
            receipts.Receipts.AddRange(change.Receipts);
            journaled = Journal(receipts, engine, atomic: true, ended: ended ? rows : null, confirmed: ended ? null : rows);
        }
        catch
        {
            if (written.Count > 0 && files.Journal.Stray && !Compact(files))
            {
                change.Receipts.Clear();
                _graph.Apply(change);
            }
            else TakeBack(written);
            throw;
        }
        ApplyAndCompact(change, journaled);
    }

    public Task<int> SupersedeAsync(string engine, IReadOnlyList<GraphSupersession> supersessions,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(supersessions);
        ct.ThrowIfCancellationRequested();
        lock (_lock)
        {
            Load();
            var change = _graph.PlanSupersede(engine, supersessions, out var written);
            if (change.Nodes.Count == 0) return Task.FromResult(written);
            // the commit holds every end, so the files that follow it are catch-up a restart repeats, never the truth
            var ended = change.Nodes.Select(n => n.After).ToList();
            CommitEnds(change, Journal(new GraphChange(), engine, atomic: true, ended: ended), ended);
            return Task.FromResult(written);
        }
    }

    private static List<GraphRow> Predecessors(GraphChange change) => [.. change.Nodes.Skip(1).Select(n => n.After)];

    // Past a commit that holds its ends: this process takes the change, and the ended entries' files catch up now, at the next
    // write, or at the next start.
    private void CommitEnds(GraphChange change, List<EngineFiles> journaled, IEnumerable<GraphRow> ended)
    {
        _graph.Apply(change);
        _stale.UnionWith(ended.Select(r => r.Id));
        FlushStale();
        foreach (var files in journaled.Where(f => f.Journal.NeedsCompaction)) Compact(files);
    }

    public Task<GraphConfirmResult> ConfirmAsync(string engine, GraphConfirm confirm, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(confirm);
        ct.ThrowIfCancellationRequested();
        lock (_lock)
        {
            Load();
            var change = _graph.PlanConfirm(engine, confirm, out var result);
            // the memory file is the one thing that changes, and it goes first, as an end's does
            foreach (var (_, after) in change.Nodes)
                root.Write(_files[after.Id][^1], MemoryFile(after.Record));
            _graph.Apply(change);
            return Task.FromResult(result);
        }
    }

    public Task<IReadOnlyList<GraphNode>> DueAsync(string engine, string taskKey, string? scope,
        DateTimeOffset notConfirmedSince, DateTimeOffset now, int limit, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (limit <= 0) return Task.FromResult<IReadOnlyList<GraphNode>>([]);
        lock (_lock)
        {
            Load();
            return Task.FromResult(_graph.Due(engine, taskKey, scope, notConfirmedSince, now, limit));
        }
    }

    public Task<GraphEndResult> EndAsync(string engine, GraphEnd end, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(end);
        ct.ThrowIfCancellationRequested();
        lock (_lock)
        {
            Load();
            var change = _graph.PlanEnd(engine, end, out var result);
            // the memory file is the one thing that changes, and it goes first, as a supersession's does
            foreach (var (_, after) in change.Nodes)
                root.Write(_files[after.Id][^1], MemoryFile(after.Record));
            _graph.Apply(change);
            return Task.FromResult(result);
        }
    }

    public Task<IReadOnlyList<GraphNodeImportResult>> ImportNodesAsync(string engine, string taskKey,
        IReadOnlyList<GraphNodeImport> nodes, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(nodes);
        ct.ThrowIfCancellationRequested();
        lock (_lock)
        {
            Load();
            var (change, results) = _graph.PlanImportNodes(engine, taskKey, nodes);
            if (change.Nodes.Count == 0) return Task.FromResult(results);
            var files = change.Nodes.Select(n => (n.After, File: NewFile(n.After))).ToList();
            var written = new List<(GraphRow?, string)>();
            List<EngineFiles> journaled;
            try
            {
                // every file, then ONE commit: an import lands whole or not at all
                foreach (var (after, file) in files)
                {
                    root.Write(file, MemoryFile(after.Record));
                    written.Add((null, file));
                }
                journaled = Journal(change, engine, atomic: true);
            }
            catch
            {
                TakeBack(written);
                _graph.Reserve(change.Nodes.Max(n => n.After.Id), 0);
                throw;
            }
            foreach (var (after, file) in files) _files[after.Id] = [file];
            ApplyAndCompact(change, journaled);
            return Task.FromResult(results);
        }
    }

    public Task<int> ImportLinksAsync(string engine, IReadOnlyList<GraphLink> links, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(links);
        ct.ThrowIfCancellationRequested();
        lock (_lock)
        {
            Load();
            var change = _graph.PlanImportLinks(engine, links);
            if (change.Edges.Count > 0) Commit(change, engine);
            return Task.FromResult(change.Edges.Count);
        }
    }

    public Task TouchAsync(string engine, IReadOnlyCollection<GraphTouch> touches, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(touches);
        ct.ThrowIfCancellationRequested();
        lock (_lock)
        {
            Load();
            Commit(_graph.PlanTouch(engine, touches), engine);
        }
        return Task.CompletedTask;
    }

    public Task LinkAsync(string engine, long from, long to, string? kind, double weight, bool symmetric,
        CancellationToken ct = default) =>
        LinkManyAsync(engine, [new GraphEdgeWrite(from, to, kind, weight, symmetric)], ct);

    public Task LinkManyAsync(string engine, IReadOnlyList<GraphEdgeWrite> edges, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(edges);
        ct.ThrowIfCancellationRequested();
        lock (_lock)
        {
            Load();
            Commit(_graph.PlanLink(engine, edges), engine);
        }
        return Task.CompletedTask;
    }

    public Task<int> RemoveEdgesAsync(string engine, string taskKey, string? scope, IReadOnlyCollection<string> kinds,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(kinds);
        ct.ThrowIfCancellationRequested();
        lock (_lock)
        {
            Load();
            var change = _graph.PlanRemoveEdges(engine, taskKey, scope, kinds);
            if (change.RemovedEdges.Count > 0) Commit(change, engine);
            return Task.FromResult(change.RemovedEdges.Count);
        }
    }

    public Task<GraphNode?> PrecedingAsync(string engine, string taskKey, GraphPrecedingRequest request,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        request.ThrowIfIncoherent();
        ct.ThrowIfCancellationRequested();
        lock (_lock)
        {
            Load();
            return Task.FromResult(_graph.Preceding(engine, taskKey, request));
        }
    }

    public Task WriteBackAsync(string engine, GraphWriteBack work, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(work);
        ct.ThrowIfCancellationRequested();
        lock (_lock)
        {
            Load();
            // the touches and the edges are ONE change and one append
            if (work.Touches.Count > 0 || work.Edges.Count > 0)
                Commit(_graph.PlanLink(engine, work.Edges, _graph.PlanTouch(engine, work.Touches)), engine);
            // LAST by contract (D101): a broken log must cost neither of the above
            RecordReviews(engine, work.Reviews, work.ReviewLogCap);
        }
        return Task.CompletedTask;
    }

    public Task RecordReviewsAsync(string engine, IReadOnlyCollection<MemoryReviewWrite> reviews, int cap,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(reviews);
        ct.ThrowIfCancellationRequested();
        lock (_lock)
        {
            Load();
            RecordReviews(engine, reviews, cap);
        }
        return Task.CompletedTask;
    }

    private void RecordReviews(string engine, IReadOnlyCollection<MemoryReviewWrite> reviews, int cap)
    {
        var change = _graph.PlanReviews(engine, reviews, cap);
        if (change.Reviews.Count == 0) return;
        var files = FilesOf(engine);
        files.Reviews.Append([.. change.Reviews.Select(GraphLines.Review)], engine, _graph.NextReviewId - 1);
        _graph.Apply(change);
        if (change.TrimmedReviews.Count > 0)
            files.Reviews.Rewrite([.. _graph.ReviewsOf(engine).Select(GraphLines.Review)], engine, _graph.NextReviewId - 1);
    }

    public Task RecordSubjectsAsync(string engine, long nodeId, IReadOnlyCollection<string> subjects,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(subjects);
        ct.ThrowIfCancellationRequested();
        lock (_lock)
        {
            Load();
            Commit(_graph.PlanSubjects(engine, nodeId, subjects), engine);
        }
        return Task.CompletedTask;
    }

    public Task<int> PruneAsync(string engine, string taskKey, string? scope, double? maxAgeOverStability,
        TimeSpan? olderThan, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        lock (_lock)
        {
            Load();
            return Task.FromResult(Remove(_graph.PruneIds(engine, taskKey, scope, maxAgeOverStability, olderThan)));
        }
    }

    public Task<int> DeleteAsync(string engine, IReadOnlyCollection<long> ids, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(ids);
        ct.ThrowIfCancellationRequested();
        lock (_lock)
        {
            Load();
            return Task.FromResult(Remove(_graph.DeleteIds(engine, ids)));
        }
    }

    // judged and removed under the lock, as DeleteAsync removes: files first, no journal line
    public Task<IReadOnlyList<long>> DeleteIfUnchangedAsync(string engine, IReadOnlyCollection<GraphNode> judged,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(judged);
        ct.ThrowIfCancellationRequested();
        lock (_lock)
        {
            Load();
            var ids = _graph.UnchangedIds(engine, judged);
            Remove(ids);
            return Task.FromResult(ids);
        }
    }

    public Task ForgetAsync(string engine, string taskKey, string? scope, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        lock (_lock)
        {
            Load();
            Remove(_graph.ForgetIds(engine, taskKey, scope));
        }
        return Task.CompletedTask;
    }

    // The files first, then the view, one memory at a time: a delete that fails leaves that memory visible rather
    // than resurrected by the next start. No journal line is needed — its records become unreachable, and the
    // next compaction drops them. A hand-made copy goes too, or it would come back.
    private int Remove(IReadOnlyList<long> ids)
    {
        foreach (var id in ids)
        {
            foreach (var file in _files.GetValueOrDefault(id) ?? []) FileSystemRoot.Delete(file);
            _files.Remove(id);
            _graph.Apply(_graph.PlanRemove([id]));
        }
        return ids.Count;
    }

    // ---- reads ----------------------------------------------------------------------------------------------

    public Task<IReadOnlyList<GraphNode>> SeedAsync(string engine, string taskKey, string? scope, string? query,
        int limit, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        lock (_lock)
        {
            Load();
            return Task.FromResult(_graph.Seed(engine, taskKey, scope, query, limit));
        }
    }

    public Task<IReadOnlyList<GraphNeighbour>> NeighboursAsync(string engine, string taskKey,
        GraphNeighbourRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.Ids);
        ct.ThrowIfCancellationRequested();
        lock (_lock)
        {
            Load();
            return Task.FromResult(_graph.Neighbours(engine, taskKey, request));
        }
    }

    public Task<IReadOnlyList<GraphTypedLink>> LinksAmongAsync(string engine, string taskKey, IReadOnlyCollection<long> ids,
        IReadOnlyCollection<string> kinds, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(ids);
        ArgumentNullException.ThrowIfNull(kinds);
        ct.ThrowIfCancellationRequested();
        lock (_lock)
        {
            Load();
            return Task.FromResult(_graph.LinksAmong(engine, taskKey, ids, kinds));
        }
    }

    public Task<GraphNode?> GetAsync(string engine, long id, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        lock (_lock)
        {
            Load();
            return Task.FromResult(_graph.Get(engine, id));
        }
    }

    public Task<IReadOnlyList<MemoryReview>> ReviewsAsync(string engine, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        lock (_lock)
        {
            Load();
            return Task.FromResult(_graph.Reviews(engine));
        }
    }

    public Task<IReadOnlyList<long>> NodesBySubjectAsync(string engine, string taskKey, string? scope,
        string subject, int limit, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        lock (_lock)
        {
            Load();
            return Task.FromResult(_graph.NodesBySubject(engine, taskKey, scope, subject, limit));
        }
    }

    public Task<MemoryGraphExport> ExportAsync(string engine, string taskKey, string? scope,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        lock (_lock)
        {
            Load();
            return Task.FromResult(_graph.Export(engine, taskKey, scope));
        }
    }

    public Task<MemoryGraphCounts> CountAsync(string engine, string taskKey, string? scope,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        lock (_lock)
        {
            Load();
            return Task.FromResult(_graph.Count(engine, taskKey, scope));
        }
    }

    public Task<IReadOnlyList<string>> KnownSubjectsAsync(string engine, string taskKey, string? scope,
        int limit, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        lock (_lock)
        {
            Load();
            return Task.FromResult(_graph.KnownSubjects(engine, taskKey, scope, limit));
        }
    }
}
