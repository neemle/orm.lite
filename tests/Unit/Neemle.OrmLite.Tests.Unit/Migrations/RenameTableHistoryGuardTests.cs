using System.Data;
using System.Data.Common;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Neemle.OrmLite.Tests.Unit.Doubles;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// ORML-287 (AC5), the refusal of a rename of a table that carries row history. Row history is one shared table keyed by
// the table's name as text, so a rename would split it (PostgreSQL) or leave two sets of triggers (SQLite); the rename is
// refused by name instead. SQLite: the planner reads the catalog, here a scripted one, and plans nothing. PostgreSQL: the
// statement is a guarded block that checks pg_trigger, raises, and only then renames; read, not run.
public sealed class RenameTableHistoryGuardTests
{
    private sealed class Transaction(DbConnection connection) : DbTransaction
    {
        public override IsolationLevel IsolationLevel => IsolationLevel.Serializable;

        protected override DbConnection DbConnection => connection;

        public override void Commit()
        {
        }

        public override void Rollback()
        {
        }
    }

    private static DataTable Schema(params (string Type, string Name, string Table)[] objects) =>
        FakeDatabase.Rows(objects.Select(o => new (string, object?)[]
            { ("type", o.Type), ("name", o.Name), ("tbl_name", o.Table), ("sql", "CREATE " + o.Type + " " + o.Name) }).ToArray());

    private static DataTable Marker(string spec) => FakeDatabase.Rows([("marker", spec)]);

    private static (string Type, string Name, string Table) Trigger(string name, string table) => ("trigger", name, table);

    private static readonly (string Type, string Name, string Table) MarkerTable = ("table", "orm_object_markers", "orm_object_markers");

    private static async Task<IReadOnlyList<string>> PlanAsync(FakeDatabase store, Node operation)
    {
        await using var connection = new FakeConnection(store);
        await using var unit = await SqliteProvider.Instance.Planner!.BeginUnitAsync(connection, [operation], CancellationToken.None);
        return (await unit.PlanAsync(operation, new Transaction(connection), CancellationToken.None)).Select(s => s.Text).ToList();
    }

    [Fact(DisplayName = "SQLite plans a rename of a table with no history trigger as exactly one ALTER TABLE statement")]
    public async Task A_table_without_history_renames()
    {
        var store = new FakeDatabase().Answer(Schema(("table", "t", "t"), ("index", "ix_t", "t")));

        var plan = await PlanAsync(store, new RenameTable("t", "u"));

        Assert.Equal(["ALTER TABLE \"t\" RENAME TO \"u\""], plan);
    }

    [Fact(DisplayName = "SQLite does not count the history triggers of another table")]
    public async Task Another_tables_history_is_not_this_tables()
    {
        var store = new FakeDatabase().Answer(Schema(
            ("table", "t", "t"), Trigger("orm_history_other_u", "other"), Trigger("orm_history_other_d", "other")));

        Assert.Equal(["ALTER TABLE \"t\" RENAME TO \"u\""], await PlanAsync(store, new RenameTable("t", "u")));
    }

    [Fact(DisplayName = "SQLite does not count a trigger of the table that the library did not write")]
    public async Task A_users_trigger_is_not_history()
    {
        var store = new FakeDatabase().Answer(Schema(("table", "t", "t"), Trigger("t_audit", "t")));

        Assert.Equal(["ALTER TABLE \"t\" RENAME TO \"u\""], await PlanAsync(store, new RenameTable("t", "u")));
    }

    [Fact(DisplayName = "SQLite refuses a rename of a table with unmarked history triggers by name, naming the table and the triggers, and plans nothing")]
    public async Task Unmarked_history_is_refused()
    {
        var store = new FakeDatabase().Answer(Schema(
            ("table", "t", "t"), Trigger("orm_history_t_u", "t"), Trigger("orm_history_t_d", "t")));

        var refusal = await Assert.ThrowsAsync<NotSupportedException>(() => PlanAsync(store, new RenameTable("t", "u")));

        Assert.Contains("table 't'", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("orm_history_t_u, orm_history_t_d", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("MigrationBuilder.Raw", refusal.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(store.Executed, c => c.Text.Contains("RENAME", StringComparison.Ordinal));
    }

    [Fact(DisplayName = "SQLite refuses a rename of a table whose history marker lists its triggers, and does not offer the new name")]
    public async Task Marked_history_is_refused()
    {
        var table = Schema(("table", "t", "t"), Trigger("orm_history_t_u", "t"), Trigger("orm_history_t_d", "t"), MarkerTable);
        var store = new FakeDatabase().Answer(table).Answer(table).Answer(Marker("1:id:deleted_at::"));

        var refusal = await Assert.ThrowsAsync<NotSupportedException>(() => PlanAsync(store, new RenameTable("t", "u")));

        Assert.Contains("orm_history_t_u, orm_history_t_d", refusal.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("'u'", refusal.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "SQLite refuses on a single owned trigger: a table with only the delete trigger carries history")]
    public async Task One_owned_trigger_is_enough()
    {
        var store = new FakeDatabase().Answer(Schema(("table", "t", "t"), Trigger("orm_history_t_d", "t")));

        var refusal = await Assert.ThrowsAsync<NotSupportedException>(() => PlanAsync(store, new RenameTable("t", "u")));

        Assert.Contains("orm_history_t_d", refusal.Message, StringComparison.Ordinal);
    }

    private static string Block(string from, string to) =>
        Assert.Single(new MigrationBuilder(PostgresProvider.Instance).RenameTable(from, to).Render(PostgresProvider.Instance));

    [Fact(DisplayName = "PostgreSQL renders a rename as one block: the catalog check of both history triggers, the refusal, then ALTER TABLE, in that order")]
    public void Postgres_guards_the_rename()
    {
        var text = Block("a", "b");

        var check = text.IndexOf("pg_trigger", StringComparison.Ordinal);
        // ORML-387: the block raises for a non-table before the history check; the refusal pinned here is the history
        // one.
        var raise = text.IndexOf("RAISE EXCEPTION 'cannot rename table", StringComparison.Ordinal);
        var rename = text.IndexOf("ALTER TABLE \"a\" RENAME TO \"b\"", StringComparison.Ordinal);
        Assert.StartsWith("DO $", text, StringComparison.Ordinal);
        Assert.InRange(check, 1, raise - 1);
        Assert.InRange(raise, check + 1, rename - 1);
        Assert.Contains("to_regclass('\"a\"')", text, StringComparison.Ordinal);
        Assert.Contains("'row_history_u'", text, StringComparison.Ordinal);
        Assert.Contains("'row_history_d'", text, StringComparison.Ordinal);
        Assert.Equal(1, text.Split("ALTER TABLE", StringSplitOptions.None).Length - 1);
    }

    [Fact(DisplayName = "the PostgreSQL refusal names the table through the RAISE argument, so a name with a percent sign or a quote cannot change the message")]
    public void The_message_takes_the_name_as_an_argument()
    {
        var text = Block("100%\"it's\"", "b");

        Assert.Contains("RAISE EXCEPTION '", text, StringComparison.Ordinal);
        Assert.Contains(", '100%\"it''s\"'", text, StringComparison.Ordinal);
        Assert.Contains("MigrationBuilder.Raw", text, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the derived Down of a rename is the reverse rename and is guarded in the same way")]
    public void The_derived_down_is_guarded()
    {
        var down = Assert.Single(MigrationOps.DeriveDown([new RenameTable("a", "b")])!);

        var text = Assert.Single(DdlCompiler.Render([down], PostgresProvider.Instance));

        Assert.Equal(Block("b", "a"), text);
        Assert.Contains("pg_trigger", text, StringComparison.Ordinal);
        Assert.Contains("ALTER TABLE \"b\" RENAME TO \"a\"", text, StringComparison.Ordinal);
    }
}
