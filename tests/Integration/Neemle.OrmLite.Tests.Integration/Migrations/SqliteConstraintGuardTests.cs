using Microsoft.Data.Sqlite;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

// ORML-277 on real SQLite: the guard and the drops are one rebuild of the table that holds the constraint, or none, decided
// from the table's stored text; rows survive, and no row is left that breaks a key.
public sealed class SqliteConstraintGuardTests
{
    private static async Task Run(Func<ConstraintGuardScenario, Task> body)
    {
        using var files = new SqliteFiles();
        var path = files.Path("guard.db");
        var options = new OrmLiteOptions { Provider = "sqlite", Path = path };
        var source = SqliteProviderFactory.Instance.CreateDataSource(options, DbLaneKind.Request);
        var provider = SqliteProviderFactory.Instance.CreateProvider(options);
        await body(new ConstraintGuardScenario(
            source,
            provider,
            () => new SqliteConnection("Data Source=" + path + ";Pooling=False"),
            "PRAGMA foreign_keys = ON",
            e => e is SqliteException { SqliteErrorCode: 19, SqliteExtendedErrorCode: 787 }));
    }

    [Fact(DisplayName = "SQLite: the lookup answers primary key, foreign key, unique and check by name, ASCII case-insensitively, and null for what is not a constraint of the table")]
    public Task Lookup() => Run(s => s.LookupAsync());

    [Fact(DisplayName = "ORML-515 SQLite: the lookup keeps apart tables whose names differ in non-ASCII case, and folds ASCII")]
    public async Task Lookup_of_a_non_ascii_table_name()
    {
        using var files = new SqliteFiles();
        await using var connection = new SqliteConnection("Data Source=" + files.Path("guard.db") + ";Pooling=False");
        await connection.OpenAsync();
        await using (var create = connection.CreateCommand())
        {
            create.CommandText =
                "CREATE TABLE \"\u00e9_t\" (\"a\" integer, CONSTRAINT uq_low UNIQUE (\"a\")); "
                + "CREATE TABLE \"\u00c9_t\" (\"a\" integer, CONSTRAINT uq_up UNIQUE (\"a\"))";
            await create.ExecuteNonQueryAsync();
        }
        var catalog = SqliteProvider.Instance.CreateCatalog(connection);

        Assert.Equal("uq_low", (await catalog.ConstraintAsync("\u00e9_T", "uq_low"))?.Name);
        Assert.Equal("uq_up", (await catalog.ConstraintAsync("\u00c9_T", "uq_up"))?.Name);
        Assert.Null(await catalog.ConstraintAsync("\u00e9_t", "uq_up"));
        Assert.Null(await catalog.ConstraintAsync("\u00c9_t", "uq_low"));
    }

    [Fact(DisplayName = "SQLite: the primary key the library writes has no name, so the lookup does not find it and a drop of it by name with ifExists changes nothing")]
    public Task Library_primary_key() => Run(s => s.LibraryPrimaryKeyAsync());

    [Fact(DisplayName = "SQLite: a guarded add of a name that exists is a no-op whatever its kind, and an absent name adds a key the engine enforces")]
    public Task Guarded_add() => Run(s => s.GuardedAddAsync());

    [Fact(DisplayName = "SQLite: a guarded add and the two drops on a table that does not exist fail with the rebuild's error")]
    public Task Absent_table() => Run(s => s.GuardedAddOnAbsentTableAsync());

    [Fact(DisplayName = "SQLite: DropConstraint and DropForeignKey with ifExists drop what is there and leave what is not, and without it absence is an error that changes nothing")]
    public Task Drops() => Run(s => s.DropsAsync());

    [Fact(DisplayName = "SQLite: a key another table's foreign key depends on is not dropped and the unit changes nothing")]
    public Task Referenced_key() => Run(s => s.DropOfAReferencedKeyAsync());

    [Fact(DisplayName = "SQLite: the same body run in two versions, and twice in one version, leaves the schema the first run left")]
    public Task Rerun() => Run(s => s.RerunAsync());

    [Fact(DisplayName = "SQLite: a guarded add has no derived Down, so reverting one that skipped a pre-existing key is refused and keeps the key; a Down the author writes drops the key and does not fail when it is gone")]
    public Task Down_of_a_guarded_add() => Run(s => s.DownOfAGuardedAddAsync());

    [Fact(DisplayName = "SQLite: a constraint written inline with CONSTRAINT <name> is found, guarded against and cut out of its column by name, rows kept")]
    public Task Inline_constraints() => Run(s => s.InlineConstraintsAsync());

    [Fact(DisplayName = "SQLite: a plain add of a name an inline constraint carries is refused and the pre-existing key stays")]
    public Task Plain_add_over_an_inline_name() => Run(s => s.PlainAddOverAnInlineNameAsync());

    [Fact(DisplayName = "SQLite: dropping a name cuts only the constraint of that kind, keeps a NOT NULL that carries the same name, and refuses a name two constraints carry")]
    public Task Duplicate_name_in_one_column() => Run(s => s.DuplicateNameInOneColumnAsync());

    [Fact(DisplayName = "SQLite: a drop of a constraint of the library's own tables is refused before any statement")]
    public Task Library_tables() => Run(s => s.LibraryTablesAsync());

    [Fact(DisplayName = "SQLite: a unit that fails after a guarded add leaves the key absent, and the second of two equal adds in one unit sees the first")]
    public Task Unit_atomicity() => Run(s => s.UnitAtomicityAsync());

    [Fact(DisplayName = "SQLite: the rebuild keeps rows and leaves the foreign key check clean, a named primary key drops, and a WITHOUT ROWID primary key is refused by name")]
    public Task Rebuild() => Run(s => s.RebuildAsync());
}
