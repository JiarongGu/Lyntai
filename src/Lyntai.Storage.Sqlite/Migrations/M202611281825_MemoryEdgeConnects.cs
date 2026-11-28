using FluentMigrator;

namespace Lyntai.Storage.Sqlite.Migrations;

/// <summary>Whether an edge counts as a connection of its source (<c>connects</c>, 1 or 0): degree, strength and the
/// strength ages read only the edges that do, so an edge every entry has is walked without slowing its forgetting
/// (<c>docs/DECISIONS.md</c> D385). An integer on both backends, so the shared node columns keep one spelling. Every
/// edge already held connects, as it always has.</summary>
[Migration(202611281825)]
[Tags(nameof(StorageFeature.Memory), StorageFeatures.AllTag)]
public sealed class M202611281825_MemoryEdgeConnects : Migration
{
    public override void Up() =>
        Execute.Sql("ALTER TABLE lyntai_memory_edge ADD COLUMN connects INTEGER NOT NULL DEFAULT 1");

    public override void Down() => Execute.Sql("ALTER TABLE lyntai_memory_edge DROP COLUMN connects");
}
