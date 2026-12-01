using System.Data;
using System.Data.Common;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Neemle.OrmLite.Tests.Unit.Doubles;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// QA probe for ORML-287 (not part of the item).
public sealed class QaProbe287UnitTests
{
    private sealed class Transaction(DbConnection connection) : DbTransaction
    {
        public override IsolationLevel IsolationLevel => IsolationLevel.Serializable;
        protected override DbConnection DbConnection => connection;
        public override void Commit() { }
        public override void Rollback() { }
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

    [Fact]
    public async Task Sqlite_guard_is_case_insensitive_on_the_table_name()
    {
        var store = new FakeDatabase().Answer(Schema(("table", "t", "t"), ("trigger", "orm_history_t_u", "t"), ("trigger", "orm_history_t_d", "t")));

        await Assert.ThrowsAsync<NotSupportedException>(() => PlanAsync(store, new RenameTable("T", "u")));
    }

    [Fact]
    public void Sequence_nodes_carry_the_capability_and_rename_does_not()
    {
        Assert.Equal([Capability.Sequence], new CreateSequence("s").Requires());
        Assert.Equal([Capability.Sequence], new DropSequence("s").Requires());
        Assert.Empty(new RenameTable("a", "b").Requires());
        Assert.Equal(Support.Native, PostgresProvider.Instance.Capabilities.Of(Capability.Sequence));
        Assert.Equal(Support.None, SqliteProvider.Instance.Capabilities.Of(Capability.Sequence));
        Assert.Equal(OpClass.Lossy, MigrationOps.ClassOf(new DropSequence("s")));
        Assert.Null(MigrationOps.DeriveDown([new DropSequence("s")]));
        Assert.Equal(new DropSequence("s"), MigrationOps.Inverse(new CreateSequence("s", 3, 4, false)));
    }

    [Fact]
    public void Multibyte_names_are_counted_in_bytes_on_postgres()
    {
        var name = new string('é', 32); // 64 bytes
        Assert.Throws<IdentifierTooLongException>(() => PostgresProvider.Instance.Planner!.Validate([new RenameTable("a", name)]));
        Assert.Throws<IdentifierTooLongException>(() => PostgresProvider.Instance.Planner!.Validate([new CreateSequence(name)]));
        PostgresProvider.Instance.Planner!.Validate([new RenameTable(name, "ok"), new DropSequence(name)]);
    }
}
