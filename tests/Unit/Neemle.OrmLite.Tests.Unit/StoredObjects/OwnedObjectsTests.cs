using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Neemle.OrmLite.Tests.Unit.Doubles;

namespace Neemle.OrmLite.Tests.Unit.StoredObjects;

// ORML-288 on the Unit tier (AC3): the objects row history installs are refused by name before any statement, the whole
// tree included, and nothing else is. The lists are compared with what the install code writes, so a rename fails here.
public sealed class OwnedObjectsTests
{
    private static LibraryOwnedObjectException Refused(IMigrationPlanner planner, params Node[] operations) =>
        Assert.Throws<LibraryOwnedObjectException>(() => planner.Validate(operations));

    private static IMigrationPlanner Postgres => PostgresProvider.Instance.Planner!;

    private static IMigrationPlanner Sqlite => SqliteProvider.Instance.Planner!;

    [Theory(DisplayName = "PostgreSQL refuses the two history triggers on any table and the capture function, naming provider, kind and name")]
    [InlineData("row_history_u", "orders")]
    [InlineData("row_history_d", "orders")]
    [InlineData("row_history_u", "anything_else")]
    public void Postgres_refuses_the_history_triggers(string trigger, string table)
    {
        var refusal = Refused(Postgres, new DropTrigger(table, trigger, false));

        Assert.Equal(("postgres", "trigger", trigger), (refusal.Provider, refusal.Kind, refusal.Name));
        Assert.Contains($"'{trigger}'", refusal.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "PostgreSQL refuses the capture function")]
    public void Postgres_refuses_the_capture_function()
    {
        var refusal = Refused(Postgres, new DropFunction("row_history_capture"));

        Assert.Equal(("postgres", "function", "row_history_capture"), (refusal.Provider, refusal.Kind, refusal.Name));
    }

    [Fact(DisplayName = "PostgreSQL refuses an owned name inside a Script, as a later operation, and does not for another case or another provider's names")]
    public void Postgres_reads_the_whole_tree_and_compares_exactly()
    {
        Refused(Postgres, new Script([new DropTrigger("t", "row_history_d")]));
        Refused(Postgres, new DropTrigger("t", "tr_ok"), new Script([new DropFunction("row_history_capture")]));
        Postgres.Validate([new DropTrigger("t", "ROW_HISTORY_U"), new DropFunction("ROW_HISTORY_CAPTURE")]);
        Postgres.Validate([new DropTrigger("orders", "orm_history_orders_u"), new DropFunction("row_history_capture_x")]);
    }

    [Theory(DisplayName = "SQLite refuses the exact pair of the stated table ignoring case, and refuses nothing else")]
    [InlineData("orm_history_orders_u")]
    [InlineData("orm_history_orders_d")]
    [InlineData("ORM_HISTORY_ORDERS_U")]
    public void Sqlite_refuses_the_pair_of_the_stated_table(string trigger)
    {
        var refusal = Refused(Sqlite, new DropTrigger("orders", trigger, false));

        Assert.Equal(("sqlite", "trigger", trigger), (refusal.Provider, refusal.Kind, refusal.Name));
    }

    [Theory(DisplayName = "SQLite does not refuse another table's pair, a lookalike that only starts with the prefix, or the PostgreSQL names")]
    [InlineData("other", "orm_history_orders_u")]
    [InlineData("orders", "orm_history_orders_x")]
    [InlineData("orders", "orm_history_custom")]
    [InlineData("orders", "row_history_u")]
    public void Sqlite_leaves_other_names_to_the_catalogue_rule(string table, string trigger) =>
        Sqlite.Validate([new DropTrigger(table, trigger)]);

    [Fact(DisplayName = "SQLite refuses an owned name inside a Script")]
    public void Sqlite_reads_the_whole_tree() =>
        Refused(Sqlite, new Script([new DropTrigger("orders", "orm_history_orders_d")]));

    [Fact(DisplayName = "the capability refusal wins over the owned-name refusal on one operation")]
    public void The_capability_comes_first() =>
        Assert.Throws<CapabilityNotSupportedException>(() => Sqlite.Validate([new Script([new DropFunction("row_history_capture")])]));

    [Fact(DisplayName = "a run refuses an owned name after an earlier operation before it opens a connection, on both providers")]
    public async Task A_run_refuses_before_any_connection()
    {
        foreach (var (provider, trigger) in new (ISqlProvider, string)[]
                 { (PostgresProvider.Instance, "row_history_u"), (SqliteProvider.Instance, "orm_history_orders_u") })
        {
            var source = new ScriptedDataSource();

            await Assert.ThrowsAsync<LibraryOwnedObjectException>(() => MigrationRunner.ApplyAsync(
                source, provider, [new DropTrigger("orders", "tr_ok"), new DropTrigger("orders", trigger, false)]));

            Assert.Empty(source.Executed);
        }
    }

    [Fact(DisplayName = "the PostgreSQL owned names are the ones the install writes")]
    public void The_postgres_names_match_the_install()
    {
        var table = new RowHistoryTable("orders", "id", "deleted_at", "", []);
        var install = string.Join("\n", RowHistoryDdl.Reconcile(PostgresProvider.Instance, [table]));

        Assert.Contains(RowHistoryDdl.FunctionName, install, StringComparison.Ordinal);
        Assert.Contains(RowHistoryDdl.UpdateTrigger, install, StringComparison.Ordinal);
        Assert.Contains(RowHistoryDdl.DeleteTrigger, install, StringComparison.Ordinal);
        Assert.Equal(["row_history_capture", "row_history_u", "row_history_d"],
            [RowHistoryDdl.FunctionName, RowHistoryDdl.UpdateTrigger, RowHistoryDdl.DeleteTrigger]);
    }

    [Fact(DisplayName = "the SQLite owned pair is the pair of trigger names the install writes for a table")]
    public void The_sqlite_pair_matches_the_install()
    {
        var spec = new SqliteHistorySpec("id", "deleted_at", null, []);
        var written = spec.Triggers("orders", ["id", "note", "deleted_at"])
            .Select(t => StatementCompiler.Compile(t, SqliteProvider.Instance, StatementKind.Ddl).Text).ToList();

        Assert.Equal(2, written.Count);
        foreach (var name in SqliteHistorySpec.TriggerNames("orders"))
            Assert.Single(written, text => text.Contains("\"" + name + "\"", StringComparison.Ordinal));
    }
}
