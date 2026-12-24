using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Npgsql;
using Xunit.Abstractions;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

public sealed class PostgresOnlineIndexFailureTests(ITestOutputHelper output)
{
    private const string Present = "SELECT count(*) FROM pg_index WHERE indexrelid = to_regclass('items_email_ix')";

    private const string Valid = Present + " AND indisvalid";

    private const string Identity =
        "SELECT indexrelid::bigint FROM pg_index WHERE indexrelid = to_regclass('items_email_ix')";

    private const string History = "SELECT count(*) FROM schema_migrations";

    private static readonly CreateIndex Online =
        new("items_email_ix", "items", [new ColumnRef("email")]) { Concurrently = true };

    private static MigrationContribution Version(string version, params Node[] nodes) =>
        MigrationContribution.Of(version, Reversibility.Irreversible, nodes);

    private static async Task RunAsync(string connectionString, params MigrationContribution[] all)
    {
        await using var source = NpgsqlDataSource.Create(connectionString);
        using var guard = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        await MigrationRunner.RunAsync(source, PostgresProvider.Instance, all, guard.Token);
    }

    private static async Task<long> CountAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        return await MigrationRuns.ScalarAsync(connection, sql);
    }

    private static async Task<string> ItemsAsync(PostgresServer server, string shape = "")
    {
        var database = await server.CreateDatabaseAsync();
        await PostgresServer.ExecAsync(database, "CREATE TABLE items (id int NOT NULL, email text NOT NULL) " + shape);
        return database;
    }

    [SkippableFact(DisplayName = "a unique build over duplicates leaves an invalid index and no history row, the next run refuses by name and drops nothing, and after the remedy the run succeeds")]
    public async Task A_failed_build_is_refused_until_dropped()
    {
        await using var server = PostgresServer.Require();
        var database = await ItemsAsync(server);
        await PostgresServer.ExecAsync(database, "INSERT INTO items VALUES (1, 'a@example.test'), (2, 'a@example.test')");
        var unique = Version("0100_ix", Online with { Unique = true });

        var failure = await Assert.ThrowsAsync<PostgresException>(() => RunAsync(database, unique));
        var left = await CountAsync(database, Identity);

        output.WriteLine($"MEASURED failed CREATE UNIQUE INDEX CONCURRENTLY: {failure.SqlState} {failure.MessageText}");
        output.WriteLine($"MEASURED {Valid} after it: {await CountAsync(database, Valid)} of {await CountAsync(database, Present)}");
        Assert.Equal("23505", failure.SqlState);
        Assert.Equal(0, await CountAsync(database, Valid));
        Assert.Equal(0, await CountAsync(database, History));

        var refusal = await Assert.ThrowsAsync<ArgumentException>(() => RunAsync(database, unique));

        Assert.Contains("'items_email_ix'", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("'items'", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("DROP INDEX CONCURRENTLY", refusal.Message, StringComparison.Ordinal);
        Assert.Equal(left, await CountAsync(database, Identity));

        await PostgresServer.ExecAsync(database, "DROP INDEX items_email_ix");
        await PostgresServer.ExecAsync(database, "DELETE FROM items WHERE id = 2");
        await RunAsync(database, unique);

        Assert.Equal(1, await CountAsync(database, Valid));
        Assert.Equal(1, await CountAsync(database, History));
    }

    [SkippableFact(DisplayName = "a valid index of that name on that table is adopted and recorded without a second build")]
    public async Task A_hand_built_index_is_adopted()
    {
        await using var server = PostgresServer.Require();
        var database = await ItemsAsync(server);
        await PostgresServer.ExecAsync(database, "CREATE INDEX items_email_ix ON items (email)");
        var before = await CountAsync(database, Identity);

        await RunAsync(database, Version("0100_ix", Online));

        Assert.Equal(before, await CountAsync(database, Identity));
        Assert.Equal(1, await CountAsync(database, History));
    }

    [SkippableFact(DisplayName = "an index of that name on another table is refused by name and nothing is recorded")]
    public async Task Another_tables_index_is_refused()
    {
        await using var server = PostgresServer.Require();
        var database = await ItemsAsync(server);
        await PostgresServer.ExecAsync(database, "CREATE TABLE other (email text)");
        await PostgresServer.ExecAsync(database, "CREATE INDEX items_email_ix ON other (email)");

        var refusal = await Assert.ThrowsAsync<ArgumentException>(() => RunAsync(database, Version("0100_ix", Online)));

        Assert.Contains("'other'", refusal.Message, StringComparison.Ordinal);
        Assert.Equal(0, await CountAsync(database, History));
    }

    [SkippableFact(DisplayName = "a partitioned parent is refused by name before the build")]
    public async Task A_partitioned_parent_is_refused()
    {
        const string Statement = "CREATE INDEX CONCURRENTLY items_email_ix ON items (email)";
        await using var server = PostgresServer.Require();
        var database = await ItemsAsync(server, "PARTITION BY RANGE (id)");

        var engine = await Assert.ThrowsAsync<PostgresException>(() => PostgresServer.ExecAsync(database, Statement));
        var refusal = await Assert.ThrowsAsync<ArgumentException>(() => RunAsync(database, Version("0100_ix", Online)));

        output.WriteLine($"MEASURED {Statement} on a partitioned table: {engine.SqlState} {engine.MessageText}");
        Assert.Contains("'items' is partitioned", refusal.Message, StringComparison.Ordinal);
        Assert.Equal(0, await CountAsync(database, Present));
        Assert.Equal(0, await CountAsync(database, History));
    }

    [SkippableTheory(DisplayName = "an online index with a timeout, beside another operation or nested is refused before any pending statement")]
    [InlineData("lock")]
    [InlineData("statement")]
    [InlineData("mixed")]
    [InlineData("nested")]
    public async Task Unit_shapes_are_refused_offline(string shape)
    {
        await using var server = PostgresServer.Require();
        var database = await ItemsAsync(server);
        var first = Version("0100_first", new RawSql("postgres", "CREATE TABLE untouched (x int)"));
        var limit = TimeSpan.FromSeconds(1);
        var second = shape switch
        {
            "lock" => MigrationContribution.Of(
                "0200_ix", Reversibility.Irreversible, [Online], new MigrationOptions(LockTimeout: limit)),
            "statement" => MigrationContribution.Of(
                "0200_ix", Reversibility.Irreversible, [Online], new MigrationOptions(StatementTimeout: limit)),
            "mixed" => Version("0200_ix", Online, new RawSql("postgres", "SELECT 1")),
            _ => Version("0200_ix", new Script([Online])),
        };

        var refusal = await Assert.ThrowsAsync<InvalidOperationException>(() => RunAsync(database, first, second));

        Assert.Contains("'items_email_ix'", refusal.Message, StringComparison.Ordinal);
        Assert.Equal(0, await CountAsync(database, "SELECT count(*) FROM pg_tables WHERE tablename = 'untouched'"));
        Assert.Equal(0, await CountAsync(database, Present));
        Assert.Equal(0, await CountAsync(database, History));
    }

    [SkippableFact(DisplayName = "a reconciled index is still built inside the unit's transaction and without CONCURRENTLY")]
    public async Task A_reconciled_index_stays_transactional()
    {
        await using var server = PostgresServer.Require();
        var database = await ItemsAsync(server);
        var reconcile = new ReconcileIndexes(
            [new ReconcileIndex(Online with { Concurrently = false }, [new ColumnRef("email")])]);

        var failure = await Assert.ThrowsAsync<PostgresException>(
            () => RunAsync(database, Version("0100_ix", reconcile, new RawSql("postgres", "SELECT 1 / 0"))));

        Assert.Equal("22012", failure.SqlState);
        Assert.Equal(0, await CountAsync(database, Present));

        await RunAsync(database, Version("0100_ix", reconcile));

        Assert.Equal(1, await CountAsync(database, Valid));
        Assert.All(
            DdlCompiler.Render([reconcile], PostgresProvider.Instance),
            sql => Assert.DoesNotContain("CONCURRENTLY", sql, StringComparison.Ordinal));
    }
}
