using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Neemle.OrmLite.Tests.Unit.Migrations;

namespace Neemle.OrmLite.Tests.Unit.DataOps;

// ORML-284 AC5 on the Unit tier: a migration does not change the rows of a table the library keeps for itself with an
// UpdateData or a DeleteDataWhere, on the path the constraint-drop refusal of ORML-277 takes: DdlCompiler runs the rule
// of the provider's id on every node it validates or compiles, so the refusal comes before any statement of the unit.
public sealed class DataOpOwnedTests
{
    public static TheoryData<string, string> Tables() => new()
    {
        { "postgres", MigrationRunner.HistoryTable },
        { "postgres", RowHistoryDdl.TableName },
        { "sqlite", MigrationRunner.HistoryTable },
        { "sqlite", RowHistoryDdl.TableName },
        { "sqlite", "orm_object_markers" },
        { "sqlite", "ORM_OBJECT_MARKERS" },
        { "sqlite", "Schema_Migrations" },
    };

    private static ISqlProvider Provider(string id) => id == "postgres" ? PostgresProvider.Instance : SqliteProvider.Instance;

    private static readonly Node Always = new BoolLit(true);

    private static Node Update(string table) => new UpdateData(table, [new Assignment(new ColumnRef("a"), new IntLit(1))], Always);

    private static Node Delete(string table) => new DeleteDataWhere(table, Always);

    [Theory(DisplayName = "ORML-284 AC5 UpdateData and DeleteDataWhere on a library-owned table are refused by name before any statement, also inside a script")]
    [MemberData(nameof(Tables))]
    public async Task Refused(string provider, string table)
    {
        foreach (var node in new[] { Update(table), Delete(table), new Script([Update(table)]), new Script([Delete(table)]) })
        {
            var refusal = Assert.Throws<LibraryOwnedObjectException>(() => DdlCompiler.Validate(node, Provider(provider)));
            Assert.Equal(table, refusal.Name);
            Assert.Equal("table", refusal.Kind);
            Assert.Equal(provider, refusal.Provider);
            Assert.Equal(
                $"the table '{table}' belongs to the library on provider '{provider}', so a migration cannot change its rows with "
                + (node is Script script ? script.Statements[0].Name : node.Name) + "; nothing was executed.",
                refusal.Message);
            Assert.Throws<LibraryOwnedObjectException>(() => DdlCompiler.Compile(node, Provider(provider)));

            var log = new UnitLog();
            await using var source = new Migrations.UnitSource(log);
            await Assert.ThrowsAsync<LibraryOwnedObjectException>(() => MigrationRunner.ApplyAsync(source, Provider(provider), [node]));
            Assert.Empty(log.Lines);
        }
    }

    [Theory(DisplayName = "ORML-284 AC5 a table that is not owned passes on both providers, and a similar name is no owned name")]
    [InlineData("postgres")]
    [InlineData("sqlite")]
    public void Not_owned(string provider)
    {
        foreach (var table in new[] { "orders", "schema_migrations_old", "orm_object_markers_x", "row_history_x", "t" })
        {
            DdlCompiler.Validate(Update(table), Provider(provider));
            DdlCompiler.Validate(Delete(table), Provider(provider));
        }
    }

    [Fact(DisplayName = "ORML-284 AC5 PostgreSQL compares the name exactly, so a spelling in another case is a different table, and it keeps no marker table")]
    public void Postgres_is_exact()
    {
        foreach (var table in new[] { "Schema_Migrations", "SCHEMA_MIGRATIONS", "orm_object_markers", "ORM_OBJECT_MARKERS" })
        {
            DdlCompiler.Validate(Update(table), PostgresProvider.Instance);
            DdlCompiler.Validate(Delete(table), PostgresProvider.Instance);
        }
    }

    [Theory(DisplayName = "ORML-284 AC5 the existing InsertData and the IN-list DeleteData on an owned table still pass: the runner writes its own history through them")]
    [InlineData("postgres")]
    [InlineData("sqlite")]
    public void The_existing_data_nodes_are_not_changed(string provider)
    {
        DdlCompiler.Validate(new InsertData(MigrationRunner.HistoryTable, [new StringLit("version")], [new DataRow([new IntLit(1)])]), Provider(provider));
        DdlCompiler.Validate(new DeleteData(MigrationRunner.HistoryTable, "version", [new IntLit(1)]), Provider(provider));
    }

    [Theory(DisplayName = "ORML-284 AC5 the refusal of a constraint drop keeps its message byte for byte")]
    [InlineData("postgres")]
    [InlineData("sqlite")]
    public void The_constraint_message_is_unchanged(string provider)
    {
        var refusal = Assert.Throws<LibraryOwnedObjectException>(
            () => DdlCompiler.Validate(new DropConstraint(MigrationRunner.HistoryTable, "k"), Provider(provider)));

        Assert.Equal(
            $"the table 'schema_migrations' belongs to the library on provider '{provider}', so a migration cannot change its constraints with DropConstraint; nothing was executed.",
            refusal.Message);
    }

    [Fact(DisplayName = "ORML-284 AC5 reading an owned table is never refused: the source of a read is not a write")]
    public void A_read_is_not_a_data_write()
    {
        var select = new Select([new IntLit(1)], new TableRef(MigrationRunner.HistoryTable));

        DdlCompiler.Validate(new UpdateData("t", [new Assignment(new ColumnRef("a"), new ScalarSubquery(select))], Always), PostgresProvider.Instance);
        DdlCompiler.Validate(new DeleteDataWhere("t", new Exists(select)), SqliteProvider.Instance);
    }
}
