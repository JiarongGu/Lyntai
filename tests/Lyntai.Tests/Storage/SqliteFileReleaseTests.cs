using Lyntai.Memory;
using Lyntai.Storage;
using Lyntai.Storage.Sqlite.Migrations;
using Microsoft.Extensions.DependencyInjection;

namespace Lyntai.Tests.Storage;

/// <summary>A database file <c>UseSqliteStorage</c> opened is released when its container is disposed, and a
/// migration leaves none of its connections pooled — so a host can move, back up or delete the file at once.</summary>
public class SqliteFileReleaseTests
{
    // The last connection to a WAL database removes its -wal file as it closes, on every platform; a pooled one
    // keeps it, and on Windows also keeps the delete from succeeding.
    private static void AssertReleased(string path)
    {
        Assert.False(File.Exists(path + "-wal"), "a connection to the database is still open");
        File.Delete(path);
        Assert.False(File.Exists(path));
    }

    private static ServiceProvider Build(Action<LyntaiBuilder> wire)
    {
        var services = new ServiceCollection();
        services.AddLyntai(wire);
        return services.BuildServiceProvider();
    }

    [Fact]
    public async Task Disposing_the_container_releases_the_file_its_stores_used()
    {
        using var db = new TempDbPath("release");
        var sp = Build(b => b.UseSqliteStorage(db.Path));

        await sp.GetRequiredService<IKeyValueStore>().SetAsync("k", "v");
        await sp.DisposeAsync();

        AssertReleased(db.Path);
    }

    [Fact]
    public void A_migration_leaves_no_connection_to_the_file()
    {
        using var db = new TempDbPath("release-migrate");

        MigrationRunnerService.MigrateUp(db.Path);

        AssertReleased(db.Path);
    }

    [Fact]
    public async Task Disposing_the_container_releases_every_wiring_file()
    {
        using var memory = new TempDbPath("release-memory");
        using var rest = new TempDbPath("release-rest");
        var sp = Build(b => b
            .UseSqliteStorage(memory.Path, StorageFeature.Memory)
            .UseSqliteStorage(rest.Path, StorageFeature.KeyValue));

        await sp.GetRequiredService<IMemoryStore>().RememberAsync("t", "s", "a fact");
        await sp.GetRequiredService<IKeyValueStore>().SetAsync("k", "v");
        await sp.DisposeAsync();

        AssertReleased(memory.Path);
        AssertReleased(rest.Path);
    }

    [Fact]
    public async Task Disposing_the_container_releases_the_file_a_vector_store_used()
    {
        using var db = new TempDbPath("release-vectors");
        var sp = Build(b => b.UseSqliteStorage(db.Path).UseSqliteVectorStore());

        await sp.GetRequiredService<IVectorStore>().UpsertAsync("c", "1", [1f, 0f], "text");
        await sp.DisposeAsync();

        AssertReleased(db.Path);
    }
}
