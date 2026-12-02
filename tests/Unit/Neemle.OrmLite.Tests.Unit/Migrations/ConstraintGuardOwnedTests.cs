using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// ORML-277 (section 803 F-3): a migration does not drop a constraint of a table the library keeps for itself, on the same
// path the owned-name refusal of a row-history trigger takes: DdlCompiler runs the rule of the provider's id on every node
// it validates or compiles, so the refusal comes before any statement and before a unit begins.
public sealed class ConstraintGuardOwnedTests
{
    public static TheoryData<string, string> Tables() => new()
    {
        { "postgres", MigrationRunner.HistoryTable },
        { "postgres", RowHistoryDdl.TableName },
        { "sqlite", MigrationRunner.HistoryTable },
        { "sqlite", RowHistoryDdl.TableName },
        { "sqlite", "orm_object_markers" },
        { "sqlite", "ORM_OBJECT_MARKERS" },
    };

    private static ISqlProvider Provider(string id) => id == "postgres" ? PostgresProvider.Instance : SqliteProvider.Instance;

    private static IEnumerable<Node> Drops(string table) =>
    [
        new DropConstraint(table, "any_name", true),
        new DropConstraint(table, "any_name", false),
        new DropForeignKey("any_name", table),
        new DropForeignKey("any_name", table) { IfExists = true },
    ];

    [Theory(DisplayName = "dropping a constraint of a library-owned table is refused by name before any statement, on every form, also inside a script")]
    [MemberData(nameof(Tables))]
    public async Task Refused(string provider, string table)
    {
        foreach (var node in Drops(table).Append(new Script([new DropConstraint(table, "any_name", true)])))
        {
            var refusal = Assert.Throws<LibraryOwnedObjectException>(() => DdlCompiler.Validate(node, Provider(provider)));
            Assert.Equal(table, refusal.Name);
            Assert.Equal(provider, refusal.Provider);
            Assert.Matches("with Drop(Constraint|ForeignKey);", refusal.Message);

            var log = new UnitLog();
            await using var source = new UnitSource(log);
            await Assert.ThrowsAsync<LibraryOwnedObjectException>(() => MigrationRunner.ApplyAsync(source, Provider(provider), [node]));
            Assert.Empty(log.Lines);
        }
    }

    [Theory(DisplayName = "a constraint of any other table is not owned, and the guarded add of a key on a library table is not a drop")]
    [InlineData("postgres")]
    [InlineData("sqlite")]
    public void Not_owned(string provider)
    {
        foreach (var node in Drops("orders")) DdlCompiler.Validate(node, Provider(provider));
        DdlCompiler.Validate(new AddForeignKey("fk", MigrationRunner.HistoryTable, [new ColumnRef("a")], "p", [new ColumnRef("id")]) { IfNotExists = true }, Provider(provider));
    }

    [Fact(DisplayName = "PostgreSQL compares the table name exactly, and a table that only resembles an owned name is not owned")]
    public void Postgres_is_exact()
    {
        DdlCompiler.Validate(new DropConstraint("SCHEMA_MIGRATIONS", "x", true), PostgresProvider.Instance);
        DdlCompiler.Validate(new DropConstraint("row_history_x", "x", true), PostgresProvider.Instance);
        DdlCompiler.Validate(new DropConstraint("orm_object_markers", "x", true), PostgresProvider.Instance);
    }

    [Fact(DisplayName = "the existing trigger and function refusal keeps its message")]
    public void Trigger_message_is_unchanged()
    {
        var refusal = Assert.Throws<LibraryOwnedObjectException>(() => DdlCompiler.Validate(new DropTrigger("orders", RowHistoryDdl.UpdateTrigger), PostgresProvider.Instance));

        Assert.Contains("with DropTrigger or DropFunction", refusal.Message, StringComparison.Ordinal);
    }
}
