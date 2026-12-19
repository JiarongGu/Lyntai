using FluentMigrator;

namespace Lyntai.Storage.Postgres.Migrations;

/// <summary>Each memory's metadata as one row per pair (<c>lyntai_memory_node_meta</c>), so the entry written just before
/// another under the same value of a key a caller names at run time is one index seek (<c>docs/DECISIONS.md</c> D386).
/// Indexed on the key and the FIRST 256 characters of the value, as <c>M202611151010_CuratedMetaPrefixIndex</c> does,
/// since a btree entry is refused past about 2.7 KB; a match compares the whole value after. Kept by a trigger on the node
/// table, so every write path keeps it without knowing it exists; a deleted node takes its rows by cascade. Backfilled
/// from <c>metadata</c>, which is JSON text; a cell <c>jsonb</c> cannot read, malformed or holding the escape <c>\u0000</c>, is
/// left unindexed rather than refusing the write.</summary>
[Migration(202611281851)]
[Tags(nameof(StorageFeature.Memory), StorageFeatures.AllTag)]
public sealed class M202611281851_MemoryNodeMeta : Migration
{
    public override void Up()
    {
        Execute.Sql("""
            CREATE TABLE lyntai_memory_node_meta (
                node_id BIGINT NOT NULL REFERENCES lyntai_memory_node(id) ON DELETE CASCADE,
                key TEXT NOT NULL,
                value TEXT NOT NULL,
                PRIMARY KEY (node_id, key)
            )
            """);
        Execute.Sql("CREATE INDEX ix_lyntai_memory_node_meta_kp ON lyntai_memory_node_meta(key, left(value, 256), node_id)");
        Execute.Sql("""
            CREATE FUNCTION lyntai_memory_node_meta_sync() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN
                IF TG_OP = 'UPDATE' THEN
                    DELETE FROM lyntai_memory_node_meta WHERE node_id = OLD.id;
                END IF;
                IF NEW.metadata IS NOT NULL THEN
                    BEGIN
                        INSERT INTO lyntai_memory_node_meta (node_id, key, value)
                        SELECT NEW.id, j.key, j.value FROM jsonb_each_text(NEW.metadata::jsonb) j WHERE j.value IS NOT NULL;
                    -- a cell jsonb cannot read (malformed, or a NUL escape) indexes nothing rather than refusing the write
                    EXCEPTION WHEN invalid_text_representation OR invalid_parameter_value OR untranslatable_character THEN NULL;
                    END;
                END IF;
                RETURN NULL;
            END
            $$
            """);
        Execute.Sql("""
            CREATE TRIGGER lyntai_memory_node_meta_sync AFTER INSERT OR UPDATE OF metadata ON lyntai_memory_node
            FOR EACH ROW EXECUTE FUNCTION lyntai_memory_node_meta_sync()
            """);
        // the backfill runs through the trigger, so a cell an older database holds that jsonb cannot read is skipped the same way
        Execute.Sql("UPDATE lyntai_memory_node SET metadata = metadata WHERE metadata IS NOT NULL");
    }

    public override void Down()
    {
        Execute.Sql("DROP TRIGGER IF EXISTS lyntai_memory_node_meta_sync ON lyntai_memory_node");
        Execute.Sql("DROP FUNCTION IF EXISTS lyntai_memory_node_meta_sync()");
        Execute.Sql("DROP TABLE IF EXISTS lyntai_memory_node_meta");
    }
}
