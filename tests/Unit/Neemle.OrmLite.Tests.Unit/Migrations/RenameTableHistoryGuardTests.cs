using System.Data;
using System.Data.Common;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Neemle.OrmLite.Tests.Unit.Doubles;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// ORML-287 (AC5), the rename of a table. SQLite: the planner reads the catalog, here a scripted one, and plans one ALTER
// TABLE statement. PostgreSQL: the statement is a guarded block that raises for a name that is not a table, and only then
// renames; read, not run.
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

    private static string Block(string from, string to) =>
        Assert.Single(new MigrationBuilder(PostgresProvider.Instance).RenameTable(from, to).Render(PostgresProvider.Instance));

    [Fact(DisplayName = "the PostgreSQL refusal names the table through the RAISE argument, so a name with a percent sign or a quote cannot change the message")]
    public void The_message_takes_the_name_as_an_argument()
    {
        var text = Block("100%\"it's\"", "b");

        Assert.Contains("RAISE EXCEPTION '", text, StringComparison.Ordinal);
        Assert.Contains(", '100%\"it''s\"'", text, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the derived Down of a rename is the reverse rename and is guarded in the same way")]
    public void The_derived_down_is_guarded()
    {
        var down = Assert.Single(MigrationOps.DeriveDown([new RenameTable("a", "b")])!);

        var text = Assert.Single(DdlCompiler.Render([down], PostgresProvider.Instance));

        Assert.Equal(Block("b", "a"), text);
        Assert.Contains("ALTER TABLE \"b\" RENAME TO \"a\"", text, StringComparison.Ordinal);
    }
}
