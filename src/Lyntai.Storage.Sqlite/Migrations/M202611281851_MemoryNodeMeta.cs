using FluentMigrator;

namespace Lyntai.Storage.Sqlite.Migrations;

/// <summary>Each memory's metadata as one row per pair (<c>lyntai_memory_node_meta</c>), indexed on
/// <c>(key, value, node_id)</c>, so the entry written just before another under the same value of a key a caller names at
/// run time is one index seek (<c>docs/DECISIONS.md</c> D386). Kept by triggers on the node table, so every write path —
/// an upsert, a refresh, a keyed write, an import — keeps it without knowing it exists; a deleted node takes its rows by
/// cascade. Backfilled from <c>metadata</c>.</summary>
[Migration(202611281851)]
[Tags(nameof(StorageFeature.Memory), StorageFeatures.AllTag)]
public sealed class M202611281851_MemoryNodeMeta : Migration
{
    public override void Up()
    {
        Execute.Sql("""
            CREATE TABLE lyntai_memory_node_meta (
                node_id INTEGER NOT NULL REFERENCES lyntai_memory_node(id) ON DELETE CASCADE,
                key TEXT NOT NULL,
                value TEXT NOT NULL,
                PRIMARY KEY (node_id, key)
            )
            """);
        Execute.Sql("CREATE INDEX ix_lyntai_memory_node_meta_kv ON lyntai_memory_node_meta(key, value, node_id)");
        // A malformed cell indexes nothing rather than refusing the write: reading it still fails loudly
        Execute.Sql("""
            CREATE TRIGGER lyntai_memory_node_meta_ai AFTER INSERT ON lyntai_memory_node
            WHEN NEW.metadata IS NOT NULL
            BEGIN
                INSERT INTO lyntai_memory_node_meta (node_id, key, value)
                SELECT NEW.id, j.key, CAST(j.value AS TEXT)
                FROM json_each(CASE WHEN json_valid(NEW.metadata) THEN NEW.metadata ELSE '{}' END) j
                WHERE j.value IS NOT NULL;
            END
            """);
        Execute.Sql("""
            CREATE TRIGGER lyntai_memory_node_meta_au AFTER UPDATE OF metadata ON lyntai_memory_node
            BEGIN
                DELETE FROM lyntai_memory_node_meta WHERE node_id = OLD.id;
                INSERT INTO lyntai_memory_node_meta (node_id, key, value)
                SELECT NEW.id, j.key, CAST(j.value AS TEXT)
                FROM json_each(CASE WHEN json_valid(NEW.metadata) THEN NEW.metadata ELSE '{}' END) j
                WHERE j.value IS NOT NULL;
            END
            """);
        Execute.Sql("""
            INSERT INTO lyntai_memory_node_meta (node_id, key, value)
            SELECT n.id, j.key, CAST(j.value AS TEXT)
            FROM lyntai_memory_node n, json_each(CASE WHEN json_valid(n.metadata) THEN n.metadata ELSE '{}' END) j
            WHERE n.metadata IS NOT NULL AND j.value IS NOT NULL
            """);
    }

    public override void Down()
    {
        Execute.Sql("DROP TRIGGER IF EXISTS lyntai_memory_node_meta_au");
        Execute.Sql("DROP TRIGGER IF EXISTS lyntai_memory_node_meta_ai");
        Execute.Sql("DROP TABLE IF EXISTS lyntai_memory_node_meta");
    }
}
