using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Neemle.OrmLite.Tests.Unit.Migrations;

namespace Neemle.OrmLite.Tests.Unit.InsertFromSelect;

// ORML-285 AC15 on the Unit tier: a migration does not insert into a table the library keeps for itself, on the path ORML-277
// and ORML-284 use (DdlCompiler runs the provider's rule on every node it validates or compiles, so the refusal comes before
// any statement of the unit). The rule is the shared helper of ORML-284 with one more arm, the target of an InsertSelect;
// a source on a library table is never refused.
public sealed class InsertSelectOwnedTests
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

    private static Node Insert(string target, string source = "src") =>
        new InsertSelect(target, [new ColumnRef("a")], new Select([new ColumnRef("a", new AliasRef("s"))], new TableRef(source, "s")));

    [Theory(DisplayName = "ORML-285 AC15 an InsertSelect into a library-owned table is refused by name before any statement, also inside a script")]
    [MemberData(nameof(Tables))]
    public async Task Refused(string provider, string table)
    {
        foreach (var node in new[] { Insert(table), new Script([Insert(table)]) })
        {
            var refusal = Assert.Throws<LibraryOwnedObjectException>(() => DdlCompiler.Validate(node, Provider(provider)));
            Assert.Equal(table, refusal.Name);
            Assert.Equal("table", refusal.Kind);
            Assert.Equal(provider, refusal.Provider);
            Assert.Equal(
                $"the table '{table}' belongs to the library on provider '{provider}', so a migration cannot change its rows with InsertSelect; nothing was executed.",
                refusal.Message);
            Assert.Throws<LibraryOwnedObjectException>(() => DdlCompiler.Compile(node, Provider(provider)));

            var log = new UnitLog();
            await using var source = new Migrations.UnitSource(log);
            await Assert.ThrowsAsync<LibraryOwnedObjectException>(() => MigrationRunner.ApplyAsync(source, Provider(provider), [node]));
            Assert.Empty(log.Lines);
        }
    }

    [Theory(DisplayName = "ORML-285 AC15 a table that is not owned passes on both providers, and a similar name is no owned name")]
    [InlineData("postgres")]
    [InlineData("sqlite")]
    public void Not_owned(string provider)
    {
        foreach (var table in new[] { "orders", "schema_migrations_old", "orm_object_markers_x", "row_history_x", "t" })
            DdlCompiler.Validate(Insert(table), Provider(provider));
    }

    [Fact(DisplayName = "ORML-285 AC15 PostgreSQL compares the name exactly, so a spelling in another case is a different table, and it keeps no marker table")]
    public void Postgres_is_exact()
    {
        foreach (var table in new[] { "Schema_Migrations", "SCHEMA_MIGRATIONS", "orm_object_markers", "ORM_OBJECT_MARKERS" })
            DdlCompiler.Validate(Insert(table), PostgresProvider.Instance);
    }

    [Theory(DisplayName = "ORML-285 AC15 a library table as the SOURCE of an InsertSelect, or a join of it, is never refused")]
    [InlineData("postgres")]
    [InlineData("sqlite")]
    public void A_library_table_may_be_read(string provider)
    {
        DdlCompiler.Validate(Insert("t", MigrationRunner.HistoryTable), Provider(provider));
        DdlCompiler.Validate(Insert("t", RowHistoryDdl.TableName), Provider(provider));
        var joined = new InsertSelect(
            "t", [new ColumnRef("a")],
            new Select([new ColumnRef("a", new AliasRef("s"))], new TableRef("src", "s"),
                Joins: [new LeftJoin(new TableRef(MigrationRunner.HistoryTable, "h"), new BoolLit(true))]));
        DdlCompiler.Validate(joined, Provider(provider));
    }

    [Theory(DisplayName = "ORML-285 AC15 the existing InsertData and the other data nodes behave as before: InsertData into an owned table still passes, the runner writes its history through it")]
    [InlineData("postgres")]
    [InlineData("sqlite")]
    public void InsertData_is_unchanged(string provider)
    {
        DdlCompiler.Validate(new InsertData(MigrationRunner.HistoryTable, [new StringLit("version")], [new DataRow([new IntLit(1)])]), Provider(provider));
        Assert.Throws<LibraryOwnedObjectException>(() => DdlCompiler.Validate(new UpdateData(MigrationRunner.HistoryTable, [new Assignment(new ColumnRef("a"), new IntLit(1))], new BoolLit(true)), Provider(provider)));
        Assert.Throws<LibraryOwnedObjectException>(() => DdlCompiler.Validate(new DeleteDataWhere(MigrationRunner.HistoryTable, new BoolLit(true)), Provider(provider)));
    }

    [Theory(DisplayName = "ORML-285 AC15 the refusal of a constraint drop keeps its message byte for byte")]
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
}
