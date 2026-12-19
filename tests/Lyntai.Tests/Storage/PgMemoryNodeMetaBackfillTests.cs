using Dapper;
using FluentMigrator.Runner;
using FluentMigrator.Runner.Initialization;
using Lyntai.Storage;
using Lyntai.Storage.Postgres;
using Lyntai.Storage.Postgres.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;

namespace Lyntai.Tests.Storage;

/// <summary><c>M202611281851_MemoryNodeMeta</c>'s backfill runs over rows an older database already holds, which a fresh
/// database never has. This pauses the Postgres run just before it, seeds a node whose metadata holds a NUL character
/// (the JSON escape <c>\u0000</c>, which <c>jsonb</c> refuses), then finishes migrating.</summary>
[Collection("postgres")]
public sealed class PgMemoryNodeMetaBackfillTests(PostgresFixture pg)
{
    private const long BeforeMemoryNodeMeta = 202611281825;

    [SkippableFact]
    public async Task The_metadata_backfill_survives_a_row_holding_a_NUL_character()
    {
        pg.Require();
        var database = "lyntai_nul_backfill_" + Guid.NewGuid().ToString("N")[..12];
        await using (var admin = new NpgsqlConnection(pg.ConnectionString))
            await admin.ExecuteAsync($"CREATE DATABASE {database}");
        try
        {
            var cs = new NpgsqlConnectionStringBuilder(pg.ConnectionString) { Database = database, Pooling = false }.ToString();
            RunTo(cs, BeforeMemoryNodeMeta);
            await using (var conn = new NpgsqlConnection(cs))
            {
                await conn.ExecuteAsync("""
                    INSERT INTO lyntai_memory_node (engine, task_key, scope, content, content_hash, headline, grade,
                        stability, last_recalled_position, created_at, metadata)
                    VALUES ('e', 't', 's', 'nul', 'h-nul', 'nul', 0, 1, 0, now(), '{"source":"a\u0000b"}'),
                           ('e', 't', 's', 'plain', 'h-plain', 'plain', 0, 1, 0, now(), '{"source":"web"}')
                    """);
            }

            RunTo(cs, null);

            await using var check = new NpgsqlConnection(cs);
            var indexed = (await check.QueryAsync<string>(
                "SELECT n.content FROM lyntai_memory_node_meta m JOIN lyntai_memory_node n ON n.id = m.node_id ORDER BY n.content")).ToList();
            Assert.Equal(["plain"], indexed); // the NUL row is kept and simply not indexed by its metadata
            Assert.Equal(2, await check.ExecuteScalarAsync<int>("SELECT count(*) FROM lyntai_memory_node"));
        }
        finally
        {
            NpgsqlConnection.ClearAllPools();
            await using var admin = new NpgsqlConnection(pg.ConnectionString);
            await admin.ExecuteAsync($"DROP DATABASE IF EXISTS {database} WITH (FORCE)");
        }
    }

    // MigrationRunnerService's single All pass, but stopping at a version so a test can seed rows mid-history
    private static void RunTo(string connectionString, long? version)
    {
        var services = new ServiceCollection()
            .AddFluentMigratorCore()
            .ConfigureRunner(rb => rb
                .AddPostgres()
                .WithGlobalConnectionString(connectionString)
                .ScanIn(typeof(MigrationRunnerService).Assembly).For.All());
        services.Configure<RunnerOptions>(opt => opt.Tags = [StorageFeatures.AllTag]);
        using var provider = services.BuildServiceProvider(validateScopes: false);
        using var scope = provider.CreateScope();
        var runner = scope.ServiceProvider.GetRequiredService<IMigrationRunner>();
        if (version is long v) runner.MigrateUp(v); else runner.MigrateUp();
    }
}
