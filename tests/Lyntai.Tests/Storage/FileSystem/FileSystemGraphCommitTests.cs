using Lyntai.Memory;
using Lyntai.Storage.FileSystem;

namespace Lyntai.Tests.Storage.FileSystem;

/// <summary>The file graph store's one recovery rule, a failure at a time: a write's memory files the journal cannot rebuild land
/// BEFORE its one commit line, and the files it can rebuild after, so a failed step leaves this process and the next start agreeing
/// that the write landed whole or not at all. A crash, or a take-back that fails too, is not whole for a refresh
/// (<c>docs/DECISIONS.md</c> D402). A file is made unwritable by putting a directory where it goes; the journal by marking it
/// read-only.</summary>
public class FileSystemGraphCommitTests : IDisposable
{
    private readonly TempRoot _temp = new();
    private readonly DateTimeOffset _now = new(2026, 9, 23, 12, 0, 0, TimeSpan.Zero);

    public void Dispose() => _temp.Dispose();

    private FileSystemMemoryGraphStore Open(FileSystemRoot root) => new(root, () => _now);

    private static GraphNodeWrite Write(string content, string headline = "h") =>
        new("e", "task", "s", headline, content, MemoryGrade.Associative, InitialStability: 3, Advance: 1, Metadata: null);

    private string[] MemoryFiles() => Directory.GetFiles(Path.Combine(_temp.Directory, "graph"), "*.md", SearchOption.AllDirectories);

    private string JournalPath => Directory.GetFiles(Path.Combine(_temp.Directory, "graph"), "journal.jsonl", SearchOption.AllDirectories).Single();

    private string FileHolding(string text) =>
        MemoryFiles().Single(f => File.ReadAllText(f).Contains(text, StringComparison.Ordinal));

    // the path the store will write memory `id` to, in the scope the first memory went to
    private string NextFile(long id) => Path.Combine(Path.GetDirectoryName(MemoryFiles()[0])!, FileSystemRoot.IdFile(id));

    // a directory where the file goes: the rename onto it cannot land
    private static string Block(string file)
    {
        var text = File.Exists(file) ? File.ReadAllText(file) : null;
        if (text is not null) File.Delete(file);
        Directory.CreateDirectory(file);
        return text ?? "";
    }

    private static void Unblock(string file, string text)
    {
        Directory.Delete(file);
        if (text.Length > 0) File.WriteAllText(file, text);
    }

    private static GraphNodeImport Import(string content) =>
        new("s", "h", content, MemoryGrade.Associative, DateTimeOffset.UnixEpoch, 0, 3, 5, MemorySignals.Empty, 0, 0, null, [],
            0, 0, 0, 0);

    [Fact]
    public async Task A_new_memory_whose_file_cannot_be_written_ages_nothing_after_a_restart()
    {
        var store = Open(_temp.Root);
        var a = await store.UpsertAsync(Write("alpha"));
        Block(NextFile(a + 1));

        await Assert.ThrowsAnyAsync<Exception>(() => store.UpsertAsync(Write("beta")));

        Assert.Equal(0, (await store.GetAsync("e", a))!.Age);
        Assert.Equal(0, (await Open(_temp.Reopen()).GetAsync("e", a))!.Age);
    }

    [Fact]
    public async Task A_refresh_whose_file_cannot_be_written_changes_nothing_after_a_restart()
    {
        var store = Open(_temp.Root);
        var a = await store.UpsertAsync(Write("alpha"));
        var b = await store.UpsertAsync(Write("beta"));
        var file = FileHolding("alpha");
        var text = Block(file);

        await Assert.ThrowsAnyAsync<Exception>(() =>
            store.UpsertAsync(Write("alpha", headline: "reworded") with { HeadlineStated = true }));

        Unblock(file, text);
        var reopened = Open(_temp.Reopen());
        Assert.Equal(0, (await reopened.GetAsync("e", b))!.Age);
        Assert.Equal("h", (await reopened.GetAsync("e", a))!.Headline);
    }

    [Fact]
    public async Task A_new_memory_whose_commit_cannot_be_journaled_leaves_no_memory_file()
    {
        var store = Open(_temp.Root);
        await store.UpsertAsync(Write("alpha"));
        File.SetAttributes(JournalPath, FileAttributes.ReadOnly);

        try { await Assert.ThrowsAnyAsync<Exception>(() => store.UpsertAsync(Write("beta"))); }
        finally { File.SetAttributes(JournalPath, FileAttributes.Normal); }

        Assert.Single(MemoryFiles());
        Assert.Equal(["alpha"], (await Open(_temp.Reopen()).SeedAsync("e", "task", null, null, 10)).Select(n => n.Content));
    }

    [Fact]
    public async Task A_refresh_whose_commit_cannot_be_journaled_puts_its_memory_file_back()
    {
        var store = Open(_temp.Root);
        var a = await store.UpsertAsync(Write("alpha"));
        var b = await store.UpsertAsync(Write("beta"));
        File.SetAttributes(JournalPath, FileAttributes.ReadOnly);

        try
        {
            await Assert.ThrowsAnyAsync<Exception>(() =>
                store.UpsertAsync(Write("alpha", headline: "reworded") with { HeadlineStated = true }));
        }
        finally { File.SetAttributes(JournalPath, FileAttributes.Normal); }

        Assert.DoesNotContain("reworded", File.ReadAllText(FileHolding("alpha")), StringComparison.Ordinal);
        var reopened = Open(_temp.Reopen());
        Assert.Equal("h", (await reopened.GetAsync("e", a))!.Headline);
        Assert.Equal(0, (await reopened.GetAsync("e", b))!.Age);
    }

    [Fact]
    public async Task An_import_cut_short_by_a_file_lands_nothing_and_its_retry_lands_each_entry_once()
    {
        var store = Open(_temp.Root);
        var a = await store.UpsertAsync(Write("alpha"));
        var blocked = NextFile(a + 2);
        Block(blocked);
        IReadOnlyList<GraphNodeImport> nodes = [Import("one"), Import("two"), Import("three")];

        await Assert.ThrowsAnyAsync<Exception>(() => store.ImportNodesAsync("e", "task", nodes));
        Assert.Equal(["alpha"], (await store.SeedAsync("e", "task", null, null, 10)).Select(n => n.Content));
        Assert.Single(MemoryFiles());   // the entry written before the blocked one is taken back
        Unblock(blocked, "");
        await store.ImportNodesAsync("e", "task", nodes);

        var held = await Open(_temp.Reopen()).SeedAsync("e", "task", null, null, 10);
        Assert.Equal(["alpha", "one", "three", "two"], held.Select(n => n.Content).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task A_supersession_whose_second_file_cannot_be_written_holds_alike_in_this_process_and_after_a_restart()
    {
        var store = Open(_temp.Root);
        var p1 = await store.UpsertAsync(Write("lives in Paris"));
        var p2 = await store.UpsertAsync(Write("lives in Lyon"));
        var next = await store.UpsertAsync(Write("lives in Rome"));
        var file = FileHolding("lives in Lyon");
        var text = Block(file);

        try { await store.SupersedeAsync("e", [new GraphSupersession(p1, next, _now), new GraphSupersession(p2, next, _now)]); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* either answer is allowed; the views must agree */ }

        var here = ((await store.GetAsync("e", p1))!.SupersededBy, (await store.GetAsync("e", p2))!.SupersededBy);
        Unblock(file, text);
        var reopened = Open(_temp.Reopen());
        Assert.Equal(here, ((await reopened.GetAsync("e", p1))!.SupersededBy, (await reopened.GetAsync("e", p2))!.SupersededBy));
    }

    [Fact]
    public async Task A_superseding_write_whose_commit_cannot_be_journaled_leaves_no_successor_file()
    {
        var store = Open(_temp.Root);
        var paris = await store.UpsertAsync(Write("lives in Paris"));
        var revision = (await store.GetAsync("e", paris))!.Revision!.Value;
        File.SetAttributes(JournalPath, FileAttributes.ReadOnly);

        try
        {
            await Assert.ThrowsAnyAsync<Exception>(() => store.SupersedeWithAsync(Write("lives in Rome"),
                [new GraphPredecessor(paris, revision)], "moved", _now, null));
        }
        finally { File.SetAttributes(JournalPath, FileAttributes.Normal); }

        Assert.Single(MemoryFiles());
        Assert.Null((await store.GetAsync("e", paris))!.EndedReason);
    }
}
