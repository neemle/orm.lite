using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Tests.Integration.Mapping;
using Npgsql;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

public sealed class PostgresOnlineIndexBaselineTests
{
    private const string Model = """
        [Table("orml603_accounts")]
        [Index("Town")]
        [Index("Email", Unique = true)]
        public sealed class Account
        {
            [Key] public Guid Id { get; set; }
            public string Email { get; set; } = "";
            public string Town { get; set; } = "";
        }
        """;

    private const string Secondary =
        "SELECT count(*) FROM pg_index WHERE indrelid = to_regclass('orml603_accounts') AND NOT indisprimary";

    private const string Recorded = "SELECT count(*) FROM schema_migrations WHERE version LIKE '0001_orm_indexes_%'";

    private const string Duplicates =
        "INSERT INTO orml603_accounts (id, email, town) VALUES "
        + "(gen_random_uuid(), 'a@example.test', 'x'), (gen_random_uuid(), 'a@example.test', 'y')";

    private static MigrationContribution[] Generated()
    {
        var fixture = MappingGenerator.Run(Model);
        var type = fixture.Load()
            .GetType("Neemle.OrmLite.Generated." + fixture.Output.AssemblyName + "Migrations", throwOnError: true)!;
        return (MigrationContribution[])type.GetField("Contributions")!.GetValue(null)!;
    }

    private static async Task RunAsync(string connectionString, IEnumerable<MigrationContribution> contributions)
    {
        await using var source = NpgsqlDataSource.Create(connectionString);
        using var guard = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        await MigrationRunner.RunAsync(source, PostgresProvider.Instance, contributions, guard.Token);
    }

    private static async Task<long> CountAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        return await MigrationRuns.ScalarAsync(connection, sql);
    }

    [SkippableFact(DisplayName = "the generated baseline's indexes are built inside the unit's transaction and no generated statement says CONCURRENTLY")]
    public async Task Generated_baseline_indexes_stay_transactional()
    {
        await using var server = PostgresServer.Require();
        var database = await server.CreateDatabaseAsync();
        var generated = Generated();
        var baseline = generated.Single(c => c.Version.StartsWith(OrmSchema.BaselinePrefix, StringComparison.Ordinal));
        var indexes = generated.Single(c => c.Version.StartsWith(OrmSchema.IndexesPrefix, StringComparison.Ordinal));
        var declared = indexes.Nodes!(PostgresProvider.Instance).Cast<CreateIndex>().ToList();

        Assert.Equal([false, true], declared.Select(i => i.Unique));
        Assert.All(declared, i => Assert.False(i.Concurrently));
        Assert.All(
            generated.SelectMany(c => c.Render(PostgresProvider.Instance)),
            sql => Assert.DoesNotContain("CONCURRENTLY", sql, StringComparison.Ordinal));

        await RunAsync(database, [baseline]);
        await PostgresServer.ExecAsync(database, Duplicates);

        var failure = await Assert.ThrowsAsync<PostgresException>(() => RunAsync(database, generated));

        Assert.Equal("23505", failure.SqlState);
        Assert.Equal(0, await CountAsync(database, Secondary));
        Assert.Equal(0, await CountAsync(database, Recorded));

        await PostgresServer.ExecAsync(database, "UPDATE orml603_accounts SET email = town || '@example.test'");
        await RunAsync(database, generated);

        Assert.Equal(2, await CountAsync(database, Secondary));
        Assert.Equal(1, await CountAsync(database, Recorded));
    }
}
