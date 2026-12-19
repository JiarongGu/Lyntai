using System.Globalization;
using System.Text;
using Lyntai.Memory;
using Lyntai.Storage.FileSystem;

namespace Lyntai.Tests.Storage.FileSystem;

/// <summary>What the contract cannot see, because it runs one live store: the graph survives the process, and a
/// file a person or a crash damaged is handled as D171 and D174 say. Every fact writes, then reads back what the
/// next start finds — through a NEW store over the released root, or, for a recall, the files themselves.</summary>
public class FileSystemGraphRestartTests : IDisposable
{
    private const string Broken = "a person's half-finished edit";
    private readonly TempRoot _temp = new();
    private DateTimeOffset _now = new(2026, 9, 23, 12, 0, 0, TimeSpan.Zero);

    public void Dispose() => _temp.Dispose();

    private FileSystemMemoryGraphStore Open(FileSystemRoot root, int floor = 4096) => new(root, () => _now, floor);

    private static GraphNodeWrite Write(string content, string scope = "s", MemoryGrade grade = MemoryGrade.Associative,
        string headline = "h", double advance = 1, MemorySignals signals = default,
        IReadOnlyDictionary<string, string>? metadata = null) =>
        new("e", "task", scope, headline, content, grade, InitialStability: 3, Advance: advance, Metadata: metadata,
            Signals: signals, ProvenanceRetrievability: 1, ProvenanceSalience: 2);

    private string[] MemoryFiles() => Directory.GetFiles(Path.Combine(_temp.Directory, "graph"), "*.md", SearchOption.AllDirectories);

    private string JournalPath => Directory.GetFiles(Path.Combine(_temp.Directory, "graph"), "journal.jsonl", SearchOption.AllDirectories).Single();

    /// <summary>Everything a reader can observe about the engine "e", as text — records hold dictionaries,
    /// which compare by reference, so they are rendered rather than compared.</summary>
    private static async Task<string> Observe(IMemoryGraphStore store)
    {
        var text = new StringBuilder();
        var seeded = await store.SeedAsync("e", "task", null, null, 1000);
        foreach (var n in seeded.OrderBy(n => n.Id))
        {
            text.AppendLine(Render(n));
            foreach (var x in await store.NeighboursAsync("e", "task", [n.Id], 1000))
                text.AppendLine(FormattableString.Invariant($"  -> {x.Node.Id} w={x.EdgeWeight:R} age={x.EdgeAge:R} o={x.EdgeOrdinalAge:R} v={x.EdgeVolumeAge:R} t={x.EdgeElapsedAge:R}"));
        }
        foreach (var r in await store.ReviewsAsync("e")) text.AppendLine(r.ToString());
        foreach (var s in await store.KnownSubjectsAsync("e", "task", null, 100))
            text.AppendLine($"{s}: {string.Join(",", await store.NodesBySubjectAsync("e", "task", null, s, 100))}");
        return text.ToString();
    }

    private static string Render(GraphNode n) =>
        (n with { Metadata = null, Signals = default, CreatedAt = default }).ToString()
        + " created=" + n.CreatedAt.ToString("O", CultureInfo.InvariantCulture)
        + " metadata=" + string.Join(",", (n.Metadata ?? new Dictionary<string, string>()).OrderBy(p => p.Key, StringComparer.Ordinal))
        + " signals=" + string.Join(",", n.Signals.Values.OrderBy(p => p.Key, StringComparer.Ordinal)
            .Select(p => p.Key + "=" + p.Value.ToString("R", CultureInfo.InvariantCulture)));

    /// <summary>A workload touching every kind of record: grades, metadata, signals, a refresh, links of every
    /// shape, a recall's write-back, subjects, reviews, and a removal.</summary>
    private async Task<long[]> Workload(IMemoryGraphStore store)
    {
        var a = await store.UpsertAsync(Write("the deploy key rotates monthly", grade: MemoryGrade.Authoritative,
            metadata: new Dictionary<string, string> { ["source"] = "chat" }));
        _now += TimeSpan.FromHours(1);
        var b = await store.UpsertAsync(Write("the spouse is called 爱丽丝", scope: "other", advance: 2.5,
            signals: MemorySignals.Empty.With(MemorySignals.WellKnown.Salience, 1.75)));
        var c = await store.UpsertAsync(Write("the client is northern logistics", headline: "client"));
        var d = await store.UpsertAsync(Write("a passing thought"));
        _now += TimeSpan.FromHours(1);
        await store.UpsertAsync(Write("the client is northern logistics", headline: "ignored") with { HeadlineStated = false });
        await store.LinkAsync("e", a, b, null, 1, symmetric: true);
        await store.LinkAsync("e", b, c, MemoryEdgeKinds.SharesSubject, 2, symmetric: false);
        await store.LinkManyAsync("e", [new GraphEdgeWrite(c, d), new GraphEdgeWrite(c, d, Weight: 0.5)]);
        await store.WriteBackAsync("e", new GraphWriteBack(
            [new GraphTouch(a, 7, 1, 4.5), new GraphTouch(c, 5), new GraphTouch(c, 6)],
            [new GraphEdgeWrite(a, c, Symmetric: true)],
            [new MemoryReviewWrite(a, Guid.NewGuid(), 1, 3, 5, 1, 0, 2.5, 7, 4.5, 1, true),
             new MemoryReviewWrite(c, Guid.NewGuid(), 2, 5, 5, 0, 0, null, 6, 5)],
            ReviewLogCap: 100));
        await store.RecordSubjectsAsync("e", a, ["Me", "vault"]);
        await store.RecordSubjectsAsync("e", c, ["me"]);
        await store.DeleteAsync("e", [d]);
        return [a, b, c, d];
    }

    [Fact]
    public async Task Everything_a_reader_can_observe_survives_a_restart()
    {
        var before = Open(_temp.Root);
        await Workload(before);
        var expected = await Observe(before);

        Assert.Equal(expected, await Observe(Open(_temp.Reopen())));
    }

    [Fact]
    public async Task Everything_survives_a_restart_across_compactions_and_the_journal_stays_bounded()
    {
        var before = Open(_temp.Root, floor: 0);
        await Workload(before);
        var expected = await Observe(before);

        var after = Open(_temp.Reopen(), floor: 0);
        Assert.Equal(expected, await Observe(after));
        // 21 lines is the header plus all 20 records the workload appends — a journal that never compacted. At
        // floor 0 it compacts whenever it doubles, and 11 to 13 records are live (the delete is not journaled).
        Assert.InRange(File.ReadAllLines(JournalPath).Length, 12, 20);
    }

    [Fact]
    public async Task Valid_time_and_supersession_survive_a_restart_and_an_untimed_memory_file_is_unchanged()
    {
        var jan = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var mar = new DateTimeOffset(2026, 3, 1, 0, 0, 0, TimeSpan.Zero);
        var before = Open(_temp.Root);
        var old = await before.UpsertAsync(Write("lives in Paris") with { ValidFrom = jan, ValidTo = mar.AddDays(30) });
        var next = await before.UpsertAsync(Write("lives in Berlin") with { ValidFrom = mar });
        await before.UpsertAsync(Write("owns a bicycle"));
        await before.SupersedeAsync("e", [new GraphSupersession(old, next, mar)]);

        var after = Open(_temp.Reopen());

        var ended = (await after.GetAsync("e", old))!;
        Assert.Equal(jan, ended.ValidFrom);
        Assert.Equal(mar.AddDays(30), ended.ValidTo);
        Assert.Equal(mar, ended.SupersededAt);
        Assert.Equal(next, ended.SupersededBy);
        Assert.Equal(mar, (await after.GetAsync("e", next))!.ValidFrom);
        // the files: valid time is written only where there is some, so a memory that never had any is the file it
        // always was — and a person can read and correct what is there
        var files = MemoryFiles().Select(File.ReadAllText).ToList();
        var plain = Assert.Single(files, f => f.Contains("owns a bicycle", StringComparison.Ordinal));
        Assert.DoesNotContain("valid", plain, StringComparison.Ordinal);
        Assert.DoesNotContain("superseded", plain, StringComparison.Ordinal);
        Assert.Contains("supersededBy: " + next, files.Single(f => f.Contains("lives in Paris", StringComparison.Ordinal)),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task Ids_continue_after_a_restart_and_a_deleted_newest_id_is_never_reused()
    {
        var store = Open(_temp.Root, floor: 0);
        var one = await store.UpsertAsync(Write("one"));
        await store.UpsertAsync(Write("two"));
        var three = await store.UpsertAsync(Write("three"));
        await store.DeleteAsync("e", [three]);
        // enough appends to double the journal, so it compacts and the deleted memory's line is gone
        for (var i = 0; i < 10; i++) await store.TouchAsync("e", [new GraphTouch(one, i + 1)]);
        Assert.DoesNotContain($"\"node\":{three},", File.ReadAllText(JournalPath), StringComparison.Ordinal);

        Assert.Equal(three + 1, await Open(_temp.Reopen()).UpsertAsync(Write("four")));
    }

    [Fact]
    public async Task A_recall_changes_no_memory_file()
    {
        var store = Open(_temp.Root);
        var a = await store.UpsertAsync(Write("alpha"));
        var b = await store.UpsertAsync(Write("beta"));
        var files = MemoryFiles().ToDictionary(f => f, File.ReadAllBytes);
        var stamps = files.Keys.ToDictionary(f => f, File.GetLastWriteTimeUtc);

        await store.WriteBackAsync("e", new GraphWriteBack([new GraphTouch(a, 9), new GraphTouch(b, 9)],
            [new GraphEdgeWrite(a, b, Symmetric: true)], [new MemoryReviewWrite(a, Guid.NewGuid(), 1, 3, 5, 0, 0, 3, 9, 5)], 100));

        foreach (var (file, bytes) in files)
        {
            Assert.Equal(bytes, File.ReadAllBytes(file));
            Assert.Equal(stamps[file], File.GetLastWriteTimeUtc(file));
        }
    }

    [Fact]
    public async Task A_memory_edited_by_hand_while_no_process_owned_the_root_is_read_on_the_next_start()
    {
        var id = await Open(_temp.Root).UpsertAsync(Write("the deploy key rotates monthly", headline: "deploy key"));
        var file = MemoryFiles().Single();
        _temp.Root.Dispose();
        File.WriteAllText(file, File.ReadAllText(file)
            .Replace("\"deploy key\"", "\"the vault key\"", StringComparison.Ordinal)
            .Replace("monthly", "weekly", StringComparison.Ordinal));

        var node = await Open(_temp.Reopen()).GetAsync("e", id);

        Assert.Equal(("the vault key", "the deploy key rotates weekly"), (node!.Headline, node.Content));
    }

    [Fact]
    public async Task A_memory_file_that_does_not_parse_keeps_its_learning_and_comes_back_whole_when_repaired()
    {
        var store = Open(_temp.Root);
        var a = await store.UpsertAsync(Write("alpha"));
        var b = await store.UpsertAsync(Write("beta"));
        await store.LinkAsync("e", a, b, null, 3, symmetric: true);
        await store.TouchAsync("e", [new GraphTouch(a, 11)]);
        await store.RecordSubjectsAsync("e", a, ["me"]);
        var file = MemoryFiles().Single(f => File.ReadAllText(f).EndsWith("alpha", StringComparison.Ordinal));
        var original = File.ReadAllText(file);
        _temp.Root.Dispose();
        File.WriteAllText(file, Broken);

        var damaged = Open(_temp.Reopen(), floor: 0);
        Assert.Null(await damaged.GetAsync("e", a));
        Assert.Empty(await damaged.NeighboursAsync("e", "task", [b], 10));
        var lines = File.ReadAllLines(JournalPath).Length;
        for (var i = 0; i < 12; i++) await damaged.TouchAsync("e", [new GraphTouch(b, 4)]);
        Assert.True(File.ReadAllLines(JournalPath).Length < lines + 12, "the journal compacted while the file was broken");
        Assert.Equal(Broken, File.ReadAllText(file));
        _temp.Root.Dispose();
        File.WriteAllText(file, original);

        var repaired = Open(_temp.Reopen());
        var node = await repaired.GetAsync("e", a);
        Assert.Equal((1, 11d), (node!.RecallCount, node.Stability));
        Assert.Equal([b], (await repaired.NeighboursAsync("e", "task", [a], 10)).Select(n => n.Node.Id));
        Assert.Equal([a], await repaired.NodesBySubjectAsync("e", "task", null, "me", 10));
    }

    [Fact]
    public async Task Removing_edges_survives_a_restart()
    {
        var store = Open(_temp.Root);
        var a = await store.UpsertAsync(Write("alpha"));
        var b = await store.UpsertAsync(Write("beta"));
        await store.LinkAsync("e", a, b, "gone", 1, symmetric: false);
        await store.LinkAsync("e", a, b, "kept", 1, symmetric: false);
        Assert.Equal(1, await store.RemoveEdgesAsync("e", "task", null, ["gone"]));
        _temp.Root.Dispose();

        var reopened = Open(_temp.Reopen());

        Assert.Equal(["kept"], (await reopened.NeighboursAsync("e", "task", [a], 10)).Select(r => r.Kind));
    }

    [Fact]
    public async Task A_memory_file_with_no_journal_state_is_skipped_left_alone_and_keeps_its_id()
    {
        await Open(_temp.Root).UpsertAsync(Write("alpha"));
        var scope = Path.GetDirectoryName(MemoryFiles().Single())!;
        var handMade = Path.Combine(scope, "000050.md");
        _temp.Root.Dispose();
        File.WriteAllText(handMade, """
            ---
            lyntai: 1
            id: 50
            engine: "e"
            task: "task"
            scope: "s"
            headline: "written by hand"
            grade: "associative"
            created: "2026-09-23T12:00:00.0000000+00:00"
            ---
            a memory nobody journaled
            """.Replace("\r\n", "\n", StringComparison.Ordinal));

        var store = Open(_temp.Reopen());

        Assert.Null(await store.GetAsync("e", 50));
        Assert.Equal(51, await store.UpsertAsync(Write("beta")));
        Assert.Contains("a memory nobody journaled", File.ReadAllText(handMade), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_torn_journal_tail_is_cut_and_the_store_carries_on()
    {
        var id = await Open(_temp.Root).UpsertAsync(Write("alpha"));
        _temp.Root.Dispose();
        File.AppendAllText(JournalPath, """{"node":1,"stabi""");

        var store = Open(_temp.Reopen());
        Assert.NotNull(await store.GetAsync("e", id));
        await store.TouchAsync("e", [new GraphTouch(id, 8)]);

        Assert.Equal(8, (await Open(_temp.Reopen()).GetAsync("e", id))!.Stability);
    }

    [Fact]
    public async Task An_unreadable_journal_line_is_skipped_and_never_compacted_away()
    {
        var id = await Open(_temp.Root).UpsertAsync(Write("alpha"));
        _temp.Root.Dispose();
        File.AppendAllText(JournalPath, "a person's note\n");

        var store = Open(_temp.Reopen(), floor: 0);
        for (var i = 0; i < 10; i++) await store.TouchAsync("e", [new GraphTouch(id, 8)]);
        await store.TouchAsync("e", [new GraphTouch(id, 9)]); // far past double: compaction was due, and refused

        Assert.Contains("a person's note", File.ReadAllText(JournalPath), StringComparison.Ordinal);
        Assert.Equal(9, (await Open(_temp.Reopen()).GetAsync("e", id))!.Stability);
    }

    [Fact]
    public async Task A_compaction_the_file_system_refuses_fails_no_write_and_runs_once_the_journal_doubles_again()
    {
        var store = Open(_temp.Root, floor: 0);
        var id = await store.UpsertAsync(Write("alpha"));
        var obstacle = Directory.CreateDirectory(JournalPath + ".tmp"); // a rewrite writes this sibling first
        var lengths = new List<int>();
        async Task Recall(int i)
        {
            await store.WriteBackAsync("e", new GraphWriteBack([new GraphTouch(id, i)], [],
                [new MemoryReviewWrite(id, Guid.NewGuid(), 1, 3, 5, 0, 0, 3, i, 5)], ReviewLogCap: 100));
            lengths.Add(File.ReadAllLines(JournalPath).Length);
        }

        for (var i = 1; i <= 10; i++) await Recall(i); // compaction falls due at floor 0, and is refused

        var node = await store.GetAsync("e", id);
        Assert.Equal((10, 10d), (node!.RecallCount, node.Stability));
        Assert.Equal(10, (await store.ReviewsAsync("e")).Count);
        Assert.All(lengths.Zip(lengths.Skip(1)), p => Assert.True(p.Second > p.First, "every append landed and none was rewritten away"));

        obstacle.Delete();
        await Recall(11);
        Assert.True(lengths[^1] > lengths[^2], "a refused compaction waits for the journal to double again");
        for (var i = 12; i <= 40 && lengths[^1] > lengths[^2]; i++) await Recall(i);
        Assert.True(lengths[^1] < lengths[^2], "a later compaction ran once nothing blocked it");

        var expected = await Observe(store);
        Assert.Equal(expected, await Observe(Open(_temp.Reopen())));
    }

    [Fact]
    public async Task A_review_trim_the_file_system_refuses_fails_no_write_and_the_next_trim_converges()
    {
        var store = Open(_temp.Root);
        var id = await store.UpsertAsync(Write("alpha"));
        Task Batch() => store.RecordReviewsAsync("e",
            [.. Enumerable.Range(0, 5).Select(_ => new MemoryReviewWrite(id, Guid.NewGuid(), 1, 3, 5, 0, 0, 3, 4, 5))], cap: 10);
        await Batch();
        var reviews = Path.Combine(Path.GetDirectoryName(JournalPath)!, "reviews.jsonl");
        var obstacle = Directory.CreateDirectory(reviews + ".tmp");

        await Batch();
        await Batch(); // past the cap: this one trims, and the rewrite is refused

        Assert.Equal(Enumerable.Range(6, 10).Select(i => (long)i), (await store.ReviewsAsync("e")).Select(r => r.Id));
        Assert.Equal(1 + 15, File.ReadAllLines(reviews).Length); // the header, and every review still on disk
        obstacle.Delete();
        await Batch();
        Assert.Equal(1 + 10, File.ReadAllLines(reviews).Length);
        Assert.Equal(Enumerable.Range(11, 10).Select(i => (long)i), (await Open(_temp.Reopen()).ReviewsAsync("e")).Select(r => r.Id));
    }

    [Fact]
    public async Task A_memory_file_renamed_by_hand_is_updated_in_place_and_stays_deleted()
    {
        var id = await Open(_temp.Root).UpsertAsync(Write("alpha", headline: "old"));
        var file = MemoryFiles().Single();
        var renamed = Path.Combine(Path.GetDirectoryName(file)!, "alpha-note.md");
        _temp.Root.Dispose();
        File.Move(file, renamed);

        var store = Open(_temp.Reopen());
        await store.UpsertAsync(Write("alpha", headline: "new"));
        Assert.Equal([renamed], MemoryFiles());
        Assert.Contains("\"new\"", File.ReadAllText(renamed), StringComparison.Ordinal);

        await store.DeleteAsync("e", [id]);
        Assert.Empty(MemoryFiles());
        Assert.Null(await Open(_temp.Reopen()).GetAsync("e", id));
    }

    [Fact]
    public async Task A_hand_made_copy_goes_with_its_memory()
    {
        var id = await Open(_temp.Root).UpsertAsync(Write("alpha"));
        var file = MemoryFiles().Single();
        _temp.Root.Dispose();
        File.Copy(file, Path.Combine(Path.GetDirectoryName(file)!, "copy-of-alpha.md"));

        await Open(_temp.Reopen()).DeleteAsync("e", [id]);

        Assert.Empty(MemoryFiles());
        Assert.Null(await Open(_temp.Reopen()).GetAsync("e", id));
    }

    [Fact]
    public async Task The_review_log_trims_to_its_cap_on_disk_and_keeps_the_newest()
    {
        var store = Open(_temp.Root);
        var id = await store.UpsertAsync(Write("alpha"));
        for (var batch = 0; batch < 3; batch++)
            await store.RecordReviewsAsync("e",
                [.. Enumerable.Range(0, 5).Select(_ => new MemoryReviewWrite(id, Guid.NewGuid(), 1, 3, 5, 0, 0, 3, 4, 5))],
                cap: 10);

        var reviews = await Open(_temp.Reopen()).ReviewsAsync("e");

        Assert.Equal(Enumerable.Range(6, 10).Select(i => (long)i), reviews.Select(r => r.Id));
    }

    [Fact]
    public async Task A_journal_a_newer_Lyntai_wrote_is_refused_rather_than_misread()
    {
        await Open(_temp.Root).UpsertAsync(Write("alpha"));
        _temp.Root.Dispose();
        var lines = File.ReadAllLines(JournalPath);
        lines[0] = lines[0].Replace($"\"lyntai\":{GraphLines.Schema}", $"\"lyntai\":{GraphLines.Schema + 1}", StringComparison.Ordinal);
        File.WriteAllText(JournalPath, string.Join("\n", lines) + "\n");

        await Assert.ThrowsAsync<InvalidDataException>(() => Open(_temp.Reopen()).GetAsync("e", 1));
    }

    // a journal as the previous schema's code wrote it: the same lines under a schema-1 header
    private static string PreviousSchema(string journal) =>
        journal.Replace($"\"lyntai\":{GraphLines.Schema},", "\"lyntai\":1,", StringComparison.Ordinal);

    // A journal the previous schema wrote loads as it always did. A line that schema would misread — an end's or a confirmation's
    // (D407) — raises the header before it is appended, so the previous code refuses the journal rather than misreading it, and
    // every line already in it is kept.
    [Fact]
    public async Task A_journal_the_previous_schema_wrote_loads_and_a_line_it_would_misread_raises_its_header()
    {
        var (store, id, revision, _, _) = await HeldEntry();
        await store.UpsertAsync(Write("beta"));
        var expected = await Observe(store);
        _temp.Root.Dispose();
        File.WriteAllText(JournalPath, PreviousSchema(File.ReadAllText(JournalPath)));
        var old = File.ReadAllLines(JournalPath);
        Assert.Contains("\"lyntai\":1,", old[0], StringComparison.Ordinal);

        var reopened = Open(_temp.Reopen());
        Assert.Equal(expected, await Observe(reopened));
        await reopened.TouchAsync("e", [new GraphTouch(id, 4)]);
        Assert.Contains("\"lyntai\":1,", File.ReadLines(JournalPath).First(), StringComparison.Ordinal);   // nothing it misreads yet
        await reopened.EndKeyedAsync("e", new GraphEnd(id, "moved", _now, null, revision), Keyed("k1", MemoryOperationKind.End));

        var raised = File.ReadAllLines(JournalPath);
        Assert.Contains($"\"lyntai\":{GraphLines.Schema},", raised[0], StringComparison.Ordinal);
        Assert.Equal(old[1..], raised[1..old.Length]);
        var again = Open(_temp.Reopen());
        Assert.Equal("moved", (await again.GetAsync("e", id))!.EndedReason);
        Assert.Equal(revision + 1, (await again.ReceiptAsync("e", "task", "k1", _now))?.Revision);
    }

    private string JournalOf(string engine) =>
        Directory.GetFiles(Path.Combine(_temp.Directory, "graph"), "journal.jsonl", SearchOption.AllDirectories)
            .Single(f => File.ReadLines(f).First().Contains($"\"engine\":\"{engine}\"", StringComparison.Ordinal));

    // Each direction's line belongs to its FROM memory's engine journal. A misrouted line survives in-process —
    // the owning engine's next compaction re-emits it from memory — so only a restart taken after ONE engine
    // has compacted and before the OTHER has can tell the two apart.
    [Fact]
    public async Task An_edge_between_two_engines_survives_one_journal_compacting_without_the_other_and_a_restart()
    {
        var store = Open(_temp.Root, floor: 0);
        var a = await store.UpsertAsync(Write("alpha"));
        var b = await store.UpsertAsync(Write("beta") with { Engine = "f" });
        await store.LinkAsync("e", a, b, "cross", 2, symmetric: true);
        var fBefore = File.ReadAllLines(JournalOf("f")).Length;
        for (var i = 0; i < 8; i++) await store.TouchAsync("e", [new GraphTouch(a, 3)]);

        Assert.True(File.ReadAllLines(JournalOf("e")).Length < 1 + 3 + 8, "e's journal never compacted");
        Assert.Equal(fBefore, File.ReadAllLines(JournalOf("f")).Length);
        Assert.Single(File.ReadAllLines(JournalOf("f")), l => l.StartsWith($"{{\"edge\":[{b},{a},", StringComparison.Ordinal));
        await AssertLinked(Open(_temp.Reopen(), floor: 0));

        // and once the other engine compacts too
        var reopened = Open(_temp.Reopen(), floor: 0);
        for (var i = 0; i < 8; i++) await reopened.TouchAsync("f", [new GraphTouch(b, 3)]);
        await AssertLinked(Open(_temp.Reopen()));

        async Task AssertLinked(IMemoryGraphStore s)
        {
            var (nodeA, nodeB) = (await s.GetAsync("e", a), await s.GetAsync("f", b));
            Assert.Equal((1, 2d), (nodeA!.Degree, nodeA.Strength));
            Assert.Equal((1, 2d), (nodeB!.Degree, nodeB.Strength));
        }
    }

    private GraphOperationKey Keyed(string key, MemoryOperationKind kind, string fingerprint = "fp", int days = 30) =>
        new(key, "task", kind, fingerprint, _now, _now.AddDays(days));

    // A receipt is a journal line, so it outlives the process exactly as the effect beside it does — and a repeat after a restart
    // answers it instead of writing a second time.
    [Fact]
    public async Task A_receipt_survives_a_restart_and_a_repeat_after_it_answers_it()
    {
        var store = Open(_temp.Root);
        var first = await store.UpsertKeyedAsync(Write("lives in Paris"), Keyed("k1", MemoryOperationKind.Remember));
        var ended = await store.EndKeyedAsync("e", new GraphEnd((await store.UpsertAsync(Write("lives in Rome"))), "moved", _now),
            Keyed("k2", MemoryOperationKind.End));

        var reopened = Open(_temp.Reopen());
        var again = await reopened.UpsertKeyedAsync(Write("lives in Paris"), Keyed("k1", MemoryOperationKind.Remember));
        var endedAgain = await reopened.EndKeyedAsync("e", new GraphEnd(ended.Receipt!.NodeId, "moved", _now),
            Keyed("k2", MemoryOperationKind.End));

        Assert.True(again.Replayed);
        Assert.Equal((first.Value, first.Receipt!.Revision), (again.Value, again.Receipt!.Revision));
        Assert.Equal((GraphEndOutcome.AlreadyEnded, true), (endedAgain.Value.Outcome, endedAgain.Replayed));
        Assert.Equal(first.Receipt.Revision, (await reopened.GetAsync("e", first.Value))!.Revision);
    }

    [Fact]
    public async Task An_expired_receipt_and_one_whose_entry_was_removed_do_not_come_back_after_a_restart()
    {
        var store = Open(_temp.Root);
        var kept = await store.UpsertKeyedAsync(Write("lives in Paris"), Keyed("short", MemoryOperationKind.Remember, days: 1));
        var removed = await store.UpsertKeyedAsync(Write("lives in Rome"), Keyed("removed", MemoryOperationKind.Remember));
        await store.DeleteAsync("e", [removed.Value]);

        _now = _now.AddDays(2);
        var reopened = Open(_temp.Reopen());

        Assert.Null(await reopened.ReceiptAsync("e", "task", "short", _now));
        Assert.Null(await reopened.ReceiptAsync("e", "task", "removed", _now.AddDays(-2)));
        Assert.Equal(kept.Value, (await reopened.GetAsync("e", kept.Value))!.Id);
    }

    private string FileHolding(string text) =>
        MemoryFiles().Single(f => File.ReadAllText(f).Contains(text, StringComparison.Ordinal));

    // A supersession commits as ONE journal line (the successor, every end and the receipt) and its predecessors' memory files are
    // rewritten after it. Each test below is a crash at one of those two points, modelled by putting the files back as they were.
    private async Task<(long Paris, GraphSupersedeResult Result, string ParisFile, string ParisBefore)> Supersede()
    {
        var store = Open(_temp.Root);
        var paris = await store.UpsertAsync(Write("lives in Paris") with { ValidFrom = _now.AddDays(-30) });
        var parisFile = FileHolding("lives in Paris");
        var before = File.ReadAllText(parisFile);
        var revision = (await store.GetAsync("e", paris))!.Revision!.Value;
        var result = await store.SupersedeWithAsync(Write("lives in Rome") with { ValidFrom = _now },
            [new GraphPredecessor(paris, revision)], "moved", _now, Keyed("sup-1", MemoryOperationKind.Supersede));
        Assert.True(result.Applied);
        return (paris, result, parisFile, before);
    }

    [Fact]
    public async Task A_supersession_torn_from_the_journal_leaves_neither_the_successor_nor_an_end()
    {
        var (paris, _, parisFile, before) = await Supersede();
        // the crash tore the one journal line, and had not yet reached the predecessor's file
        File.WriteAllText(parisFile, before);
        var lines = File.ReadAllLines(JournalPath);
        Assert.StartsWith("{\"commit\"", lines[^1], StringComparison.Ordinal);
        File.WriteAllText(JournalPath, string.Join("\n", lines[..^1]) + "\n" + lines[^1][..60]);

        var reopened = Open(_temp.Reopen());

        var held = (await reopened.GetAsync("e", paris))!;
        Assert.Null(held.EndedReason);
        Assert.Null(held.SupersededBy);
        Assert.Equal(["lives in Paris"], (await reopened.SeedAsync("e", "task", null, null, 10)).Select(n => n.Content));
        Assert.Null(await reopened.ReceiptAsync("e", "task", "sup-1", _now));
        Assert.True(File.Exists(JournalPath + ".torn"));
    }

    [Fact]
    public async Task A_supersession_committed_to_the_journal_finishes_the_predecessors_file_at_the_next_start()
    {
        var (paris, result, parisFile, before) = await Supersede();
        File.WriteAllText(parisFile, before);   // the crash fell between the commit and the file

        var reopened = Open(_temp.Reopen());

        var ended = (await reopened.GetAsync("e", paris))!;
        Assert.Equal(("moved", result.SuccessorId), (ended.EndedReason, ended.SupersededBy));
        Assert.Equal(result.Predecessors.Single().Revision, ended.Revision);
        Assert.Contains("endedReason", File.ReadAllText(parisFile), StringComparison.Ordinal);   // and the file is caught up
        Assert.NotNull(await reopened.ReceiptAsync("e", "task", "sup-1", _now));
        Assert.Equal(["lives in Rome"], (await reopened.SeedAsync("e", "task", null, "Rome", 10)).Select(n => n.Content));
    }

    [Fact]
    public async Task A_predecessors_file_that_cannot_be_written_does_not_undo_a_committed_supersession()
    {
        var store = Open(_temp.Root);
        var paris = await store.UpsertAsync(Write("lives in Paris") with { ValidFrom = _now.AddDays(-30) });
        var parisFile = FileHolding("lives in Paris");
        var before = File.ReadAllText(parisFile);
        File.Delete(parisFile);
        Directory.CreateDirectory(parisFile);   // the rename onto it cannot land

        var result = await store.SupersedeWithAsync(Write("lives in Rome") with { ValidFrom = _now },
            [new GraphPredecessor(paris, (await store.GetAsync("e", paris))!.Revision!.Value)], "moved", _now, null);

        Assert.True(result.Applied);
        Assert.Equal("moved", (await store.GetAsync("e", paris))!.EndedReason);
        Directory.Delete(parisFile);
        File.WriteAllText(parisFile, before);
        Assert.Equal("moved", (await Open(_temp.Reopen()).GetAsync("e", paris))!.EndedReason);   // the journal still holds it
    }

    // A keyed refresh of an existing memory appends its receipt after the file takes the refresh, so a file that cannot be written
    // leaves no receipt to answer a repeat for a change that never landed.
    [Fact]
    public async Task A_keyed_refresh_whose_file_cannot_be_written_leaves_no_receipt_and_the_repeat_applies()
    {
        var store = Open(_temp.Root);
        var id = (await store.UpsertKeyedAsync(Write("lives in Paris"), Keyed("k1", MemoryOperationKind.Remember))).Value;
        var file = FileHolding("lives in Paris");
        var before = File.ReadAllText(file);
        var reworded = Write("lives in Paris") with { Headline = "reworded", HeadlineStated = true };
        File.Delete(file);
        Directory.CreateDirectory(file);   // the rename onto it cannot land

        await Assert.ThrowsAnyAsync<Exception>(() => store.UpsertKeyedAsync(reworded, Keyed("k2", MemoryOperationKind.Remember)));

        Directory.Delete(file);
        File.WriteAllText(file, before);
        var reopened = Open(_temp.Reopen());
        Assert.Null(await reopened.ReceiptAsync("e", "task", "k2", _now));
        var again = await reopened.UpsertKeyedAsync(reworded, Keyed("k2", MemoryOperationKind.Remember));
        Assert.False(again.Replayed);
        Assert.Equal(("reworded", MemoryOperationOutcome.Refreshed), ((await reopened.GetAsync("e", id))!.Headline, again.Receipt!.Outcome));
    }

    // A keyed end or confirmation writes its memory file, then ONE journal line holding the effect and the receipt (D407): a line
    // that cannot be journaled takes the file back, so the call is untaken in this process and after a restart, and its repeat
    // applies once.
    [Fact]
    public async Task A_keyed_end_whose_line_cannot_be_journaled_takes_back_its_file_and_takes_no_effect()
    {
        var store = Open(_temp.Root);
        var id = await store.UpsertAsync(Write("lives in Paris"));
        var revision = (await store.GetAsync("e", id))!.Revision!.Value;
        var file = FileHolding("lives in Paris");
        File.SetAttributes(JournalPath, FileAttributes.ReadOnly);   // the append refuses; the memory file is another file

        try
        {
            await Assert.ThrowsAnyAsync<Exception>(() =>
                store.EndKeyedAsync("e", new GraphEnd(id, "moved", _now, null, revision), Keyed("k1", MemoryOperationKind.End)));
        }
        finally { File.SetAttributes(JournalPath, FileAttributes.Normal); }

        Assert.Null((await store.GetAsync("e", id))!.EndedReason);
        Assert.Null(await store.ReceiptAsync("e", "task", "k1", _now));
        Assert.DoesNotContain("endedReason", File.ReadAllText(file), StringComparison.Ordinal);
        var reopened = Open(_temp.Reopen());
        Assert.Null((await reopened.GetAsync("e", id))!.EndedReason);
        var again = await reopened.EndKeyedAsync("e", new GraphEnd(id, "moved", _now, null, revision), Keyed("k1", MemoryOperationKind.End));
        Assert.Equal((GraphEndOutcome.Ended, false, revision + 1), (again.Value.Outcome, again.Replayed, again.Value.Revision));
    }

    [Fact]
    public async Task A_keyed_confirmation_whose_line_cannot_be_journaled_takes_back_its_file_and_takes_no_effect()
    {
        var (store, id, revision, file, _) = await HeldEntry();
        File.SetAttributes(JournalPath, FileAttributes.ReadOnly);

        try
        {
            await Assert.ThrowsAnyAsync<Exception>(() =>
                store.ConfirmKeyedAsync("e", new GraphConfirm(id, _now, revision), Keyed("c1", MemoryOperationKind.Confirm)));
        }
        finally { File.SetAttributes(JournalPath, FileAttributes.Normal); }

        Assert.Null((await store.GetAsync("e", id))!.ConfirmedAt);
        Assert.Null(await store.ReceiptAsync("e", "task", "c1", _now));
        Assert.DoesNotContain("confirmedAt", File.ReadAllText(file), StringComparison.Ordinal);
        var reopened = Open(_temp.Reopen());
        Assert.Null(await reopened.ReceiptAsync("e", "task", "c1", _now));
        var again = await reopened.ConfirmKeyedAsync("e", new GraphConfirm(id, _now, revision), Keyed("c1", MemoryOperationKind.Confirm));
        Assert.Equal((GraphConfirmOutcome.Stamped, false, revision + 1), (again.Value.Outcome, again.Replayed, again.Value.Revision));
    }

    // An append that landed and still reported failure (its flush threw, and cutting it failed too) while nothing can compact the
    // journal: the line, receipt and all, may stand on disk, so the effect stands in this process too, with no receipt. A later write
    // moves the entry on from the end, and the receipt, read after a restart, answers for an end the entry has.
    [Theory]
    [InlineData("end")]
    [InlineData("confirm")]
    public async Task KeyedCall_LineLandedButReportedFailedAndCompactionRefused_TheEffectStandsSoTheReceiptNeverAnswersAlone(string kind)
    {
        var (store, id, revision, _, _) = await HeldEntry();
        var obstacle = Directory.CreateDirectory(JournalPath + ".tmp");   // a compaction writes this sibling first
        _temp.Root.AfterAppend = f =>
        {
            if (Path.GetFileName(f) == "journal.jsonl") throw new IOException("the flush reported failure after the bytes landed");
        };
        try
        {
            await Assert.ThrowsAsync<IOException>(() => kind == "end"
                ? (Task)store.EndKeyedAsync("e", new GraphEnd(id, "moved", _now, null, revision), Keyed("k1", MemoryOperationKind.End))
                : store.ConfirmKeyedAsync("e", new GraphConfirm(id, _now, revision), Keyed("k1", MemoryOperationKind.Confirm)));
        }
        finally { _temp.Root.AfterAppend = null; }

        var held = (await store.GetAsync("e", id))!;
        Assert.Equal(revision + 1, held.Revision);
        if (kind == "end") Assert.Equal("moved", held.EndedReason); else Assert.Equal(_now, held.ConfirmedAt);
        Assert.Null(await store.ReceiptAsync("e", "task", "k1", _now));
        await store.UpsertAsync(Write("lives in Paris", headline: "reworded"));
        obstacle.Delete();

        var reopened = Open(_temp.Reopen());

        var after = (await reopened.GetAsync("e", id))!;
        if (kind == "end") Assert.Equal("moved", after.EndedReason); else Assert.Equal(_now, after.ConfirmedAt);
        Assert.Equal(revision + 1, (await reopened.ReceiptAsync("e", "task", "k1", _now))?.Revision);
    }

    // The memory file refuses the end, which goes first: nothing is journaled, so no line can answer for an end that never landed.
    [Fact]
    public async Task A_keyed_end_whose_file_cannot_be_written_takes_no_effect_and_journals_nothing()
    {
        var store = Open(_temp.Root);
        var id = await store.UpsertAsync(Write("lives in Paris"));
        var revision = (await store.GetAsync("e", id))!.Revision!.Value;
        var file = FileHolding("lives in Paris");
        var before = File.ReadAllText(file);
        File.Delete(file);
        Directory.CreateDirectory(file);   // the rename onto it cannot land

        await Assert.ThrowsAnyAsync<Exception>(() =>
            store.EndKeyedAsync("e", new GraphEnd(id, "moved", _now, null, revision), Keyed("k1", MemoryOperationKind.End)));

        Assert.Null((await store.GetAsync("e", id))!.EndedReason);
        Assert.Null(await store.ReceiptAsync("e", "task", "k1", _now));
        Assert.DoesNotContain("{\"receipt\"", File.ReadAllText(JournalPath), StringComparison.Ordinal);
        Directory.Delete(file);
        File.WriteAllText(file, before);
        var again = await Open(_temp.Reopen()).EndKeyedAsync("e", new GraphEnd(id, "moved", _now, null, revision),
            Keyed("k1", MemoryOperationKind.End));
        Assert.Equal((GraphEndOutcome.Ended, false), (again.Value.Outcome, again.Replayed));
    }

    private async Task<(FileSystemMemoryGraphStore Store, long Id, long Revision, string File, string Before)> HeldEntry()
    {
        var store = Open(_temp.Root);
        var id = await store.UpsertAsync(Write("lives in Paris"));
        var file = FileHolding("lives in Paris");
        return (store, id, (await store.GetAsync("e", id))!.Revision!.Value, file, File.ReadAllText(file));
    }

    // A crash after a keyed call's memory file and before its line, modelled by putting the journal back as it was: the effect
    // stands with no receipt, so the repeat is a new call, and it finds the effect already there rather than applying it twice.
    [Fact]
    public async Task KeyedEnd_CrashAfterFileBeforeLine_RestartHoldsTheEndAndNoReceiptAndTheRepeatEndsNothingTwice()
    {
        var (store, id, revision, _, _) = await HeldEntry();
        var journal = File.ReadAllText(JournalPath);
        Assert.Equal(GraphEndOutcome.Ended, (await store.EndKeyedAsync("e", new GraphEnd(id, "moved", _now, null, revision),
            Keyed("k1", MemoryOperationKind.End))).Value.Outcome);
        File.WriteAllText(JournalPath, journal);

        var reopened = Open(_temp.Reopen());

        Assert.Null(await reopened.ReceiptAsync("e", "task", "k1", _now));
        Assert.Equal(("moved", revision + 1), ((await reopened.GetAsync("e", id))!.EndedReason, (await reopened.GetAsync("e", id))!.Revision));
        // the repeat names the revision the first call read, which the effect moved: it is told so, and writes nothing
        var again = await reopened.EndKeyedAsync("e", new GraphEnd(id, "moved", _now, null, revision), Keyed("k1", MemoryOperationKind.End));
        Assert.Equal((GraphEndOutcome.Changed, false), (again.Value.Outcome, again.Replayed));
        Assert.Equal(revision + 1, (await reopened.GetAsync("e", id))!.Revision);
    }

    [Fact]
    public async Task KeyedConfirm_CrashAfterFileBeforeLine_RestartHoldsTheStampAndNoReceiptAndTheRepeatStampsNothingTwice()
    {
        var (store, id, revision, _, _) = await HeldEntry();
        var journal = File.ReadAllText(JournalPath);
        Assert.Equal(GraphConfirmOutcome.Stamped, (await store.ConfirmKeyedAsync("e", new GraphConfirm(id, _now, revision),
            Keyed("c1", MemoryOperationKind.Confirm))).Value.Outcome);
        File.WriteAllText(JournalPath, journal);

        var reopened = Open(_temp.Reopen());

        Assert.Null(await reopened.ReceiptAsync("e", "task", "c1", _now));
        var held = (await reopened.GetAsync("e", id))!;
        Assert.Equal((_now, revision + 1), (held.ConfirmedAt, held.Revision));
        var again = await reopened.ConfirmKeyedAsync("e", new GraphConfirm(id, _now, revision), Keyed("c1", MemoryOperationKind.Confirm));
        Assert.Equal((GraphConfirmOutcome.Changed, false), (again.Value.Outcome, again.Replayed));
        Assert.Equal(revision + 1, (await reopened.GetAsync("e", id))!.Revision);
    }

    // The line holds the effect as well as the receipt, so a memory file left behind it (a take-back after a commit that landed, or a
    // hand restoring it) is caught up from the journal at the next start, and the receipt answers for the effect it now has.
    [Fact]
    public async Task KeyedEnd_CommittedLineWithAFileBehindIt_RestartRebuildsTheEndFromTheJournal()
    {
        var (store, id, revision, file, before) = await HeldEntry();
        var ended = await store.EndKeyedAsync("e", new GraphEnd(id, "moved", _now, null, revision), Keyed("k1", MemoryOperationKind.End));
        File.WriteAllText(file, before);

        var reopened = Open(_temp.Reopen());

        var held = (await reopened.GetAsync("e", id))!;
        Assert.Equal(("moved", _now, ended.Value.Revision), (held.EndedReason, held.ValidTo, held.Revision));
        Assert.Null(held.SupersededAt);
        Assert.Contains("endedReason", File.ReadAllText(file), StringComparison.Ordinal);
        var again = await reopened.EndKeyedAsync("e", new GraphEnd(id, "moved", _now, null, revision), Keyed("k1", MemoryOperationKind.End));
        Assert.True(again.Replayed);
        Assert.Equal(ended.Value.Revision, (await Open(_temp.Reopen()).GetAsync("e", id))!.Revision);
    }

    [Fact]
    public async Task KeyedConfirm_CommittedLineWithAFileBehindIt_RestartRebuildsTheStampFromTheJournal()
    {
        var (store, id, revision, file, before) = await HeldEntry();
        var stamped = await store.ConfirmKeyedAsync("e", new GraphConfirm(id, _now, revision), Keyed("c1", MemoryOperationKind.Confirm));
        File.WriteAllText(file, before);

        var reopened = Open(_temp.Reopen());

        var held = (await reopened.GetAsync("e", id))!;
        Assert.Equal((_now, stamped.Value.Revision), (held.ConfirmedAt, held.Revision));
        Assert.Contains("confirmedAt", File.ReadAllText(file), StringComparison.Ordinal);
        Assert.NotNull(await reopened.ReceiptAsync("e", "task", "c1", _now));
        var again = (await Open(_temp.Reopen()).GetAsync("e", id))!;
        Assert.Equal((_now, stamped.Value.Revision), (again.ConfirmedAt, again.Revision));
    }

    // A compaction that runs while a memory file still lags its committed line keeps the line a restart catches the file up from — a
    // confirmation's, or an end's, including one that states only the ValidTo it closed — so it never drops the only record of the
    // effect.
    [Theory]
    [InlineData("end")]
    [InlineData("confirm")]
    public async Task A_compaction_while_a_memory_file_lags_keeps_the_line_that_catches_it_up(string kind)
    {
        var (store, id, revision, file, before) = await HeldEntry();
        if (kind == "end")   // a store caller may pass no reason (GraphEnd documents it required, and the store does not check it)
            await store.EndKeyedAsync("e", new GraphEnd(id, null!, _now, null, revision), Keyed("k1", MemoryOperationKind.End));
        else
            await store.ConfirmKeyedAsync("e", new GraphConfirm(id, _now, revision), Keyed("k1", MemoryOperationKind.Confirm));
        File.WriteAllText(file, before);
        var obstacle = Directory.CreateDirectory(file + ".tmp");   // the next start cannot catch the file up
        var reopened = Open(_temp.Reopen(), floor: 0);
        var other = await reopened.UpsertAsync(Write("beta"));
        for (var i = 0; i < 10 && File.ReadLines(JournalPath).Any(l => l.StartsWith("{\"commit\"", StringComparison.Ordinal)); i++)
            await reopened.TouchAsync("e", [new GraphTouch(other, 4 + i)]);
        Assert.DoesNotContain(File.ReadLines(JournalPath), l => l.StartsWith("{\"commit\"", StringComparison.Ordinal));   // compacted
        obstacle.Delete();

        var held = (await Open(_temp.Reopen()).GetAsync("e", id))!;

        Assert.Equal(revision + 1, held.Revision);
        if (kind == "end") Assert.Equal(_now, held.ValidTo); else Assert.Equal(_now, held.ConfirmedAt);
    }

    // A journal the receipt-first code wrote (D364): the receipt is a line of its own, journaled before its memory file, and a
    // confirmation has no line at all. It loads as it always did — the receipt answers where the file reached its revision, and is
    // dropped where it did not, so the repeat applies.
    private async Task<(long Id, long Revision, long Ended, string File, string Before)> OldShapeKeyedEnd(string kind)
    {
        var (store, id, revision, file, before) = await HeldEntry();
        var journal = File.ReadAllText(JournalPath);
        var result = kind == "end"
            ? (await store.EndKeyedAsync("e", new GraphEnd(id, "moved", _now, null, revision), Keyed("k1", MemoryOperationKind.End))).Value.Revision!.Value
            : (await store.ConfirmKeyedAsync("e", new GraphConfirm(id, _now, revision), Keyed("k1", MemoryOperationKind.Confirm))).Value.Revision!.Value;
        var receipt = ReceiptOf(File.ReadAllLines(JournalPath)[^1]);
        File.WriteAllText(JournalPath, PreviousSchema(journal) + receipt + "\n");
        return (id, revision, result, file, before);
    }

    // the receipt a line holds, as the receipt-first code journaled it: on a line of its own
    private static string ReceiptOf(string line)
    {
        using var doc = System.Text.Json.JsonDocument.Parse(line);
        if (doc.RootElement.TryGetProperty("receipt", out _)) return line;
        return doc.RootElement.GetProperty("commit").EnumerateArray().Single(e => e.TryGetProperty("receipt", out _)).GetRawText();
    }

    [Theory]
    [InlineData("end")]
    [InlineData("confirm")]
    public async Task OldJournal_AReceiptWhoseFileLandedLoadsAndAnswers(string kind)
    {
        var (id, _, ended, _, _) = await OldShapeKeyedEnd(kind);
        Assert.DoesNotContain("\"ended\"", File.ReadAllText(JournalPath), StringComparison.Ordinal);

        var reopened = Open(_temp.Reopen());

        Assert.Equal(ended, (await reopened.ReceiptAsync("e", "task", "k1", _now))?.Revision);
        var held = (await reopened.GetAsync("e", id))!;
        Assert.Equal(ended, held.Revision);
        if (kind == "end") Assert.Equal("moved", held.EndedReason); else Assert.Equal(_now, held.ConfirmedAt);
    }

    [Theory]
    [InlineData("end")]
    [InlineData("confirm")]
    public async Task OldJournal_AReceiptAheadOfItsFileIsDroppedAndTheRepeatApplies(string kind)
    {
        var (id, revision, _, file, before) = await OldShapeKeyedEnd(kind);
        File.WriteAllText(file, before);

        var reopened = Open(_temp.Reopen());

        Assert.Null(await reopened.ReceiptAsync("e", "task", "k1", _now));
        if (kind == "end")
        {
            Assert.Null((await reopened.GetAsync("e", id))!.EndedReason);
            var again = await reopened.EndKeyedAsync("e", new GraphEnd(id, "moved", _now, null, revision), Keyed("k1", MemoryOperationKind.End));
            Assert.Equal((GraphEndOutcome.Ended, false), (again.Value.Outcome, again.Replayed));
        }
        else
        {
            Assert.Null((await reopened.GetAsync("e", id))!.ConfirmedAt);
            var again = await reopened.ConfirmKeyedAsync("e", new GraphConfirm(id, _now, revision), Keyed("k1", MemoryOperationKind.Confirm));
            Assert.Equal((GraphConfirmOutcome.Stamped, false), (again.Value.Outcome, again.Replayed));
        }
    }

    // The restart that drops an old journal's orphan receipt compacts it out, so a later write that brings the entry to the revision
    // the orphan named cannot make it answer at the next start.
    [Fact]
    public async Task OrphanReceipt_DoesNotAnswerAfterALaterWriteReachesItsRevision()
    {
        var (id, _, orphan, file, before) = await OldShapeKeyedEnd("end");
        File.WriteAllText(file, before);

        var reopened = Open(_temp.Reopen());
        Assert.Null(await reopened.ReceiptAsync("e", "task", "k1", _now));
        await reopened.UpsertAsync(Write("lives in Paris", headline: "reworded"));
        Assert.Equal(orphan, (await reopened.GetAsync("e", id))!.Revision);

        Assert.Null(await Open(_temp.Reopen()).ReceiptAsync("e", "task", "k1", _now));
    }

    // A receipt expires by the clock of the engine that asks (docs/memory.md §9): a store whose own clock runs ahead keeps, across a
    // restart, a receipt the caller still counts live.
    [Fact]
    public async Task FileStore_Restart_KeepsAReceiptTheCallersClockStillCountsLive()
    {
        var first = await Open(_temp.Root).UpsertKeyedAsync(Write("lives in Paris"), Keyed("k1", MemoryOperationKind.Remember));
        var caller = _now.AddDays(1);
        _now = _now.AddDays(60);   // past the receipt's thirty days, by the store's clock only

        var held = await Open(_temp.Reopen()).ReceiptAsync("e", "task", "k1", caller);

        Assert.Equal(first.Value, held?.NodeId);
    }

    // A refreshed successor's file takes its refresh BEFORE the commit line, so a torn commit leaves the refresh and not the
    // supersession; the repeat applies it.
    [Fact]
    public async Task A_supersession_torn_from_the_journal_keeps_a_refreshed_successors_refresh_and_a_repeat_applies()
    {
        var store = Open(_temp.Root);
        var paris = await store.UpsertAsync(Write("lives in Paris") with { ValidFrom = _now.AddDays(-30) });
        var rome = await store.UpsertAsync(Write("lives in Rome") with { ValidFrom = _now });
        var reviewed = new GraphPredecessor(paris, (await store.GetAsync("e", paris))!.Revision!.Value);
        var refreshed = Write("lives in Rome") with { ValidFrom = _now, Headline = "Rome now", HeadlineStated = true };
        var parisFile = FileHolding("lives in Paris");
        var parisBefore = File.ReadAllText(parisFile);
        var result = await store.SupersedeWithAsync(refreshed, [reviewed], "moved", _now, Keyed("sup-1", MemoryOperationKind.Supersede));
        Assert.Equal(rome, result.SuccessorId);
        var lines = File.ReadAllLines(JournalPath);
        Assert.StartsWith("{\"commit\"", lines[^1], StringComparison.Ordinal);
        File.WriteAllText(JournalPath, string.Join("\n", lines[..^1]) + "\n" + lines[^1][..60]);
        File.WriteAllText(parisFile, parisBefore);   // the crash had not reached the predecessor's file

        var reopened = Open(_temp.Reopen());

        Assert.Null((await reopened.GetAsync("e", paris))!.EndedReason);
        Assert.Null(await reopened.ReceiptAsync("e", "task", "sup-1", _now));
        Assert.Equal("Rome now", (await reopened.GetAsync("e", rome))!.Headline);
        var revision = (await reopened.GetAsync("e", paris))!.Revision!.Value;
        var again = await reopened.SupersedeWithAsync(refreshed, [new GraphPredecessor(paris, revision)], "moved", _now,
            Keyed("sup-1", MemoryOperationKind.Supersede));
        Assert.True(again.Applied);
        Assert.False(again.Replayed);
        Assert.Equal("moved", (await reopened.GetAsync("e", paris))!.EndedReason);
    }

    // A keyed write commits its state and its receipt as ONE line, so a crash that tears it leaves neither: the memory file written
    // before it has no state and is skipped, and the key is a new call.
    [Fact]
    public async Task A_keyed_write_whose_commit_a_crash_tore_is_set_aside_and_its_key_is_a_new_call()
    {
        var store = Open(_temp.Root);
        var first = await store.UpsertKeyedAsync(Write("lives in Paris"), Keyed("k1", MemoryOperationKind.Remember));
        var lines = File.ReadAllLines(JournalPath);
        Assert.StartsWith("{\"commit\"", lines[^1], StringComparison.Ordinal);
        File.WriteAllText(JournalPath, string.Join("\n", lines[..^1]) + "\n" + lines[^1][..40]);

        var reopened = Open(_temp.Reopen());

        Assert.Null(await reopened.ReceiptAsync("e", "task", "k1", _now));
        Assert.Null(await reopened.GetAsync("e", first.Value));
        Assert.True(File.Exists(JournalPath + ".torn"));
        var again = await reopened.UpsertKeyedAsync(Write("lives in Paris"), Keyed("k1", MemoryOperationKind.Remember));
        Assert.False(again.Replayed);
        Assert.Equal("lives in Paris", (await reopened.GetAsync("e", again.Value))!.Content);
    }
}
