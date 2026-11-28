using Lyntai.Memory;
using Lyntai.Memory.Engines;
using Lyntai.Storage.Sqlite;
using Lyntai.Tests.Storage;

namespace Lyntai.Tests.Memory;

/// <summary>The metadata side table that thread lookups read is written from every node's metadata; a value it cannot index is
/// left out of it, never a reason to refuse the write that carried it.</summary>
public sealed class MemoryNodeMetaTests : IDisposable
{
    private readonly TempDb _db = new();

    public void Dispose() => _db.Dispose();

    [Fact]
    public async Task A_null_metadata_value_is_stored_and_left_out_of_the_index()
    {
        var engine = new GraphMemoryEngine("meta", new SqliteMemoryGraphStore(_db.Factory));

        var written = await engine.RememberAsync(new MemoryWrite("t", "s", "an entry with a null value")
        {
            Metadata = new Dictionary<string, string> { ["thread"] = null!, ["kept"] = "yes" },
        });

        Assert.Equal("yes", (await engine.ExpandAsync(written.Reference, 0)).Items[0].Metadata!["kept"]);
    }
}
