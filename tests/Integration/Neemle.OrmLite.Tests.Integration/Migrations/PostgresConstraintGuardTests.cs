using Neemle.OrmLite.Postgres;
using Npgsql;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

// ORML-277 on a real PostgreSQL: the guarded add reads pg_constraint inside the unit's transaction, the drops are one
// native statement, and the server enforces what was added.
public sealed class PostgresConstraintGuardTests
{
    private static async Task Run(Func<ConstraintGuardScenario, Task> body)
    {
        await using var server = PostgresServer.Require();
        var database = await server.CreateDatabaseAsync();
        await using var source = NpgsqlDataSource.Create(database);
        await body(new ConstraintGuardScenario(
            source,
            PostgresProvider.Instance,
            () => new NpgsqlConnection(database),
            null,
            e => e is PostgresException { SqlState: "23503" }));
    }

    [SkippableFact(DisplayName = "PostgreSQL: the lookup answers primary key, foreign key, unique and check by name, and null for what is not a constraint of the table")]
    public Task Lookup() => Run(s => s.LookupAsync());

    [SkippableFact(DisplayName = "PostgreSQL: the primary key the library writes has a name the lookup finds, and a drop of it by name is the server's")]
    public Task Library_primary_key() => Run(s => s.LibraryPrimaryKeyAsync());

    [SkippableFact(DisplayName = "PostgreSQL: a guarded add of a name that exists is a no-op whatever its kind, and an absent name adds a key the server enforces")]
    public Task Guarded_add() => Run(s => s.GuardedAddAsync());

    [SkippableFact(DisplayName = "PostgreSQL: a guarded add and the two drops on a table that does not exist fail with the server's error")]
    public Task Absent_table() => Run(s => s.GuardedAddOnAbsentTableAsync());

    [SkippableFact(DisplayName = "PostgreSQL: DropConstraint and DropForeignKey with ifExists drop what is there and leave what is not, and without it absence is an error that changes nothing")]
    public Task Drops() => Run(s => s.DropsAsync());

    [SkippableFact(DisplayName = "PostgreSQL: a key another table's foreign key depends on is not dropped and the unit changes nothing")]
    public Task Referenced_key() => Run(s => s.DropOfAReferencedKeyAsync());

    [SkippableFact(DisplayName = "PostgreSQL: dropping a unique constraint takes its backing index with it")]
    public Task Unique_index() => Run(s => s.UniqueDropRemovesItsIndexAsync());

    [SkippableFact(DisplayName = "PostgreSQL: the same body run in two versions, and twice in one version, leaves the schema the first run left")]
    public Task Rerun() => Run(s => s.RerunAsync());

    [SkippableFact(DisplayName = "PostgreSQL: a guarded add has no derived Down, so reverting one that skipped a pre-existing key is refused and keeps the key; a Down the author writes drops the key and does not fail when it is gone")]
    public Task Down_of_a_guarded_add() => Run(s => s.DownOfAGuardedAddAsync());

    [SkippableFact(DisplayName = "PostgreSQL: a constraint written inline with CONSTRAINT <name> is found, guarded against and dropped by name")]
    public Task Inline_constraints() => Run(s => s.InlineConstraintsAsync());

    [SkippableFact(DisplayName = "PostgreSQL: an exclusion constraint is found by name, a guarded add over it is a no-op, DropForeignKey refuses it and DropConstraint drops it")]
    public Task Exclusion_constraint() => Run(s => s.ExclusionConstraintAsync());

    [SkippableFact(DisplayName = "PostgreSQL: a plain add of a name an inline constraint carries is refused and the pre-existing key stays")]
    public Task Plain_add_over_an_inline_name() => Run(s => s.PlainAddOverAnInlineNameAsync());

    [SkippableFact(DisplayName = "PostgreSQL: a drop name over 63 bytes is refused in every form, so the constraint of the cut name survives")]
    public Task Long_drop_name() => Run(s => s.LongDropNameAsync());

    [SkippableFact(DisplayName = "PostgreSQL: a NOT NULL constraint row (version 18 and later) is found by name and DropForeignKey refuses it, pointing at AlterColumn")]
    public Task Not_null_rows() => Run(s => s.NotNullRowsAsync());

    [SkippableFact(DisplayName = "PostgreSQL: a drop of a constraint of the library's own tables is refused before any statement")]
    public Task Library_tables() => Run(s => s.LibraryTablesAsync());

    [SkippableFact(DisplayName = "PostgreSQL: a unit that fails after a guarded add leaves the key absent, and the second of two equal adds in one unit sees the first")]
    public Task Unit_atomicity() => Run(s => s.UnitAtomicityAsync());
}
