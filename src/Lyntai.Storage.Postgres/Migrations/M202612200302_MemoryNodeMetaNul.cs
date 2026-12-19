using FluentMigrator;

namespace Lyntai.Storage.Postgres.Migrations;

/// <summary>Replaces the metadata index's trigger function (<c>M202611281851_MemoryNodeMeta</c>) with one that also skips a cell
/// <c>jsonb</c> cannot hold: a value carrying a NUL character is the JSON escape <c>\u0000</c>, which raises
/// <c>untranslatable_character</c>, so the write failed. Such an entry is not indexed by its metadata, as a malformed cell is not.
/// <para><b>Postgres-only.</b> SQLite's <c>json_each</c> reads the escape.</para></summary>
[Migration(202612200302)]
[Tags(nameof(StorageFeature.Memory), StorageFeatures.AllTag)]
public sealed class M202612200302_MemoryNodeMetaNul : Migration
{
    public override void Up() => Execute.Sql(Function("invalid_text_representation OR invalid_parameter_value OR untranslatable_character"));

    public override void Down() => Execute.Sql(Function("invalid_text_representation OR invalid_parameter_value"));

    private static string Function(string skipped) => $$"""
        CREATE OR REPLACE FUNCTION lyntai_memory_node_meta_sync() RETURNS trigger LANGUAGE plpgsql AS $$
        BEGIN
            IF TG_OP = 'UPDATE' THEN
                DELETE FROM lyntai_memory_node_meta WHERE node_id = OLD.id;
            END IF;
            IF NEW.metadata IS NOT NULL THEN
                BEGIN
                    INSERT INTO lyntai_memory_node_meta (node_id, key, value)
                    SELECT NEW.id, j.key, j.value FROM jsonb_each_text(NEW.metadata::jsonb) j WHERE j.value IS NOT NULL;
                -- a cell jsonb cannot read indexes nothing rather than refusing the write: reading it still works or fails loudly
                EXCEPTION WHEN {{skipped}} THEN NULL;
                END;
            END IF;
            RETURN NULL;
        END
        $$
        """;
}
