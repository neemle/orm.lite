using Neemle.OrmLite.Nodes;
using Npgsql;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

// ORML-387 (F3 ADR, D3) on a real PostgreSQL: what the guarded rename block does that its text cannot show. A
// partitioned table and a partition are tables and still rename; a source that does not exist fails with the engine's
// own error; the derived Down of a rename is the same block and refuses a table that gained history after the rename;
// a name that came to belong to another relation while the rename waited for its lock is refused. The relation kinds,
// the shadowing catalogue and the concurrent history install are the held reviewer tests (SecondOpinion*).
public sealed class PostgresRenameGuardTests
{
    private static Task<Scratch> OpenAsync() => Scratch.OpenAsync("postgres");

    private static Task ApplyAsync(Scratch scratch, params Node[] operations) =>
        MigrationRunner.ApplyAsync(scratch.Db.DataSource, scratch.Db.Provider, operations);

    private static Task<string?> CountAsync(Scratch scratch, string name) =>
        scratch.ScalarAsync("SELECT count(*) FROM pg_catalog.pg_class WHERE relname = '" + name + "'");

    private static Task<string?> NameOfAsync(Scratch scratch, string oid) =>
        scratch.ScalarAsync("SELECT relname FROM pg_catalog.pg_class WHERE oid = " + oid);

    private static async Task<string> OidOfAsync(Scratch scratch, string name) =>
        (await scratch.ScalarAsync("SELECT pg_catalog.to_regclass('public." + name + "')::oid::text"))!;

    [SkippableTheory(DisplayName = "PostgreSQL: a partitioned table and a partition are tables, so RenameTable "
        + "renames both")]
    [InlineData("parent", "parent_moved")]
    [InlineData("child", "child_moved")]
    public async Task A_partitioned_table_and_a_partition_rename(string from, string to)
    {
        await using var scratch = await OpenAsync();
        await scratch.ExecuteAsync("CREATE TABLE parent(id integer, k integer) PARTITION BY RANGE (k)");
        await scratch.ExecuteAsync("CREATE TABLE child PARTITION OF parent FOR VALUES FROM (0) TO (10)");
        var oid = await OidOfAsync(scratch, from);

        await ApplyAsync(scratch, new RenameTable(from, to));

        Assert.Equal(to, await NameOfAsync(scratch, oid));
    }

    // The engine's LOCK refuses a materialized view, an index and a sequence in its own words; the library's message,
    // which names the relation and its kind, is what the block raises first.
    [SkippableTheory(DisplayName = "PostgreSQL: the refusal of a relation that is not a table is the library's, "
        + "naming the relation and its kind")]
    [InlineData("CREATE VIEW target AS SELECT 1 AS id", "a view")]
    [InlineData("CREATE MATERIALIZED VIEW target AS SELECT 1 AS id", "a materialized view")]
    [InlineData("CREATE TABLE backing(id integer); CREATE INDEX target ON backing(id)", "an index")]
    [InlineData("CREATE SEQUENCE target", "a sequence")]
    public async Task A_refusal_names_the_relation_and_its_kind(string setup, string kind)
    {
        await using var scratch = await OpenAsync();
        await scratch.ExecuteAsync(setup);

        var refusal = await Assert.ThrowsAsync<PostgresException>(
            () => ApplyAsync(scratch, new RenameTable("target", "moved")));

        Assert.Equal(PostgresErrorCodes.RaiseException, refusal.SqlState);
        Assert.Contains("cannot rename target: it is " + kind + ",", refusal.MessageText, StringComparison.Ordinal);
    }

    [SkippableFact(DisplayName = "PostgreSQL: a rename of a source that does not exist fails with the engine's own "
        + "error and changes nothing")]
    public async Task A_missing_source_keeps_the_engines_error()
    {
        await using var scratch = await OpenAsync();
        await scratch.ExecuteAsync("CREATE TABLE other(id integer)");

        var error = await Assert.ThrowsAsync<PostgresException>(
            () => ApplyAsync(scratch, new RenameTable("nope", "moved")));

        Assert.Equal(PostgresErrorCodes.UndefinedTable, error.SqlState);
        Assert.Contains("nope", error.MessageText, StringComparison.Ordinal);
        Assert.Equal("0", await CountAsync(scratch, "moved"));
    }

    [SkippableFact(DisplayName = "PostgreSQL: the derived Down of a rename is the same guarded block and refuses a "
        + "table that gained history")]
    public async Task The_derived_down_refuses_history()
    {
        await using var scratch = await OpenAsync();
        await scratch.ExecuteAsync("CREATE TABLE t(id uuid PRIMARY KEY, name text, deleted_at timestamptz)");
        var renamed = MigrationContribution.Of("0100_rename", Reversibility.Reversible, [new RenameTable("t", "u")]);
        await MigrationRunner.RunAsync(scratch.Db.DataSource, scratch.Db.Provider, [renamed]);
        await ApplyAsync(scratch, RowHistoryDdl.Install([new RowHistoryTable("u", "id", "deleted_at", "", [])]));
        var oid = await OidOfAsync(scratch, "u");

        var refusal = await Record.ExceptionAsync(() =>
            MigrationRunner.RevertAsync(scratch.Db.DataSource, scratch.Db.Provider, renamed));

        Assert.NotNull(refusal);
        Assert.Contains("history", refusal!.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("u", await NameOfAsync(scratch, oid));
        Assert.Equal("1", await scratch.ScalarAsync(
            "SELECT count(*) FROM schema_migrations WHERE version = '0100_rename'"));
    }

    [SkippableFact(DisplayName = "PostgreSQL: a table name with a percent sign, a quote and a dollar tag renames")]
    public async Task An_odd_name_renames()
    {
        await using var scratch = await OpenAsync();
        const string odd = "MiX.ed%\"'\\$rn$";
        var quoted = "\"" + odd.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
        await scratch.ExecuteAsync("CREATE TABLE " + quoted + "(id integer)");
        var oid = (await scratch.ScalarAsync(
            "SELECT oid::text FROM pg_catalog.pg_class WHERE relname = " + Literal(odd)))!;

        await ApplyAsync(scratch, new RenameTable(odd, "plain"));

        Assert.Equal("plain", await NameOfAsync(scratch, oid));
    }

    private static string Literal(string text) => "'" + text.Replace("'", "''", StringComparison.Ordinal) + "'";

    [SkippableFact(DisplayName = "PostgreSQL: a name that came to belong to a view while the rename waited for its "
        + "lock is refused, and the view is not renamed")]
    public async Task A_name_that_moved_during_the_wait_is_refused()
    {
        await using var scratch = await OpenAsync();
        await scratch.ExecuteAsync("CREATE TABLE t(id integer)");
        var table = await OidOfAsync(scratch, "t");
        await using var holder = new NpgsqlConnection(scratch.PostgresConnection);
        await holder.OpenAsync();
        await using var transaction = await holder.BeginTransactionAsync();
        await Run(holder, transaction, "LOCK TABLE t IN ACCESS EXCLUSIVE MODE");
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var rename = Record.ExceptionAsync(() => MigrationRunner.ApplyAsync(
            scratch.Db.DataSource, scratch.Db.Provider, [new RenameTable("t", "u")], deadline.Token));
        var committed = false;
        try
        {
            while (!await WaitsAsync(holder, transaction, deadline.Token))
            {
                Assert.False(rename.IsCompleted, "the rename ended before it waited for the lock");
                await Task.Delay(20, deadline.Token);
            }
            await Run(holder, transaction, "ALTER TABLE t RENAME TO t_old");
            await Run(holder, transaction, "CREATE VIEW t AS SELECT 1 AS id");
            await transaction.CommitAsync(deadline.Token);
            committed = true;

            var refusal = await rename.WaitAsync(deadline.Token);

            Assert.NotNull(refusal);
            Assert.Contains("another relation", refusal!.Message, StringComparison.Ordinal);
            Assert.Equal("t_old", await NameOfAsync(scratch, table));
            Assert.Equal("v", await scratch.ScalarAsync(
                "SELECT relkind::text FROM pg_catalog.pg_class WHERE relname = 't'"));
            Assert.Equal("0", await CountAsync(scratch, "u"));
        }
        finally
        {
            if (!committed) await transaction.RollbackAsync();
            deadline.Cancel();
            await rename.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    private static async Task Run(NpgsqlConnection connection, NpgsqlTransaction transaction, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection, transaction) { CommandTimeout = 10 };
        await command.ExecuteNonQueryAsync();
    }

    // The migration session is waiting for a relation lock that the holder's transaction blocks.
    private static async Task<bool> WaitsAsync(
        NpgsqlConnection holder, NpgsqlTransaction transaction, CancellationToken ct)
    {
        const string sql = """
            SELECT EXISTS (
                SELECT 1 FROM pg_catalog.pg_locks l
                WHERE l.locktype = 'relation' AND NOT l.granted AND @holder = ANY (pg_catalog.pg_blocking_pids(l.pid)))
            """;
        await using var command = new NpgsqlCommand(sql, holder, transaction) { CommandTimeout = 5 };
        command.Parameters.AddWithValue("holder", holder.ProcessID);
        return (bool)(await command.ExecuteScalarAsync(ct))!;
    }

    // Provenance (ORML-387, FULL, round 1): reviewer-authored, adopted as written except the helper name.
    [SkippableFact(DisplayName = "PostgreSQL: the rename of a partitioned table does not wait for a lock that another "
        + "session holds on one of its partitions (ALTER TABLE ... RENAME locks the parent only)")]
    public async Task A_busy_partition_does_not_block_the_rename_of_its_parent()
    {
        await using var scratch = await OpenAsync();
        await scratch.ExecuteAsync(
            "CREATE TABLE par(id integer, k integer) PARTITION BY RANGE (k); "
            + "CREATE TABLE par1 PARTITION OF par FOR VALUES FROM (0) TO (10)");
        await using var holder = new NpgsqlConnection(scratch.PostgresConnection);
        await holder.OpenAsync();
        await using var transaction = await holder.BeginTransactionAsync();
        await using (var read = new NpgsqlCommand("SELECT count(*) FROM par1", holder, transaction))
            await read.ExecuteScalarAsync();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var rename = Record.ExceptionAsync(() => MigrationRunner.ApplyAsync(
            scratch.Db.DataSource, scratch.Db.Provider, [new RenameTable("par", "par_moved")], deadline.Token));
        try
        {
            var finished = await Task.WhenAny(rename, Task.Delay(TimeSpan.FromSeconds(5)));
            Assert.True(
                ReferenceEquals(finished, rename),
                "the rename of the parent is waiting for a lock on its partition par1");
            Assert.Null(await rename);
        }
        finally
        {
            await transaction.RollbackAsync();
            deadline.Cancel();
            await rename.WaitAsync(TimeSpan.FromSeconds(20));
        }
    }
}
