using Microsoft.Data.Sqlite;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

// ORML-286 on real SQLite: a composite key and named UNIQUE constraints in CreateTable, and the add to an existing table, which is
// one rebuild of the table that keeps rows, indexes, views, triggers and the foreign keys of other tables.
public sealed class SqliteUniqueConstraintTests
{
    private static async Task Run(Func<UniqueConstraintScenario, Task> body)
    {
        using var files = new SqliteFiles();
        var path = files.Path("unique.db");
        var options = new OrmLiteOptions { Provider = "sqlite", Path = path };
        var source = SqliteProviderFactory.Instance.CreateDataSource(options, DbLaneKind.Request);
        var provider = SqliteProviderFactory.Instance.CreateProvider(options);
        await body(new UniqueConstraintScenario(
            source,
            provider,
            () => new SqliteConnection("Data Source=" + path + ";Pooling=False"),
            "PRAGMA foreign_keys = ON"));
    }

    [Fact(DisplayName = "SQLite: a composite key keeps the call order as key positions, refuses a repeated pair and takes a pair that differs in one column; the key has no name there")]
    public Task Composite_key() => Run(s => s.CompositeKeyAsync());

    [Fact(DisplayName = "SQLite: the key positions of a three-column key follow the call order, not the declaration order")]
    public Task Key_position() => Run(s => s.KeyPositionFollowsCallOrderAsync());

    [Fact(DisplayName = "SQLite: a named UNIQUE constraint in CreateTable is found by name, refuses a repeated tuple, lets NULL tuples repeat and keeps its column order in the stored text")]
    public Task Unique_in_create_table() => Run(s => s.UniqueInCreateTableAsync());

    [Fact(DisplayName = "SQLite: AddUniqueConstraint rebuilds the table with its rows, indexes, view, trigger and child foreign keys, and the constraint is enforced")]
    public Task Add_over_rows() => Run(s => s.AddOverRowsAsync());

    [Fact(DisplayName = "SQLite: the single-column add and the list add write the columns in the order given")]
    public Task Add_single_and_order() => Run(s => s.AddSingleColumnAndOrderAsync());

    [Fact(DisplayName = "SQLite: rows that repeat the tuple, a name any constraint carries, an undeclared column and an absent table each fail and change nothing")]
    public Task Refusals() => Run(s => s.RefusalsChangeNothingAsync());

    [Fact(DisplayName = "SQLite: a guarded add of a present name of any kind is a no-op, nothing is rebuilt, and the same add run twice, and twice in one migration, changes nothing more")]
    public Task Guarded() => Run(s => s.GuardedAsync());

    [Fact(DisplayName = "SQLite: a skipped guarded add keeps the rowids and a plain add rebuilds the table, which compacts them")]
    public Task Guarded_skip_keeps_rowids() => Run(s => s.GuardedSkipKeepsRowidsAsync());

    [Fact(DisplayName = "SQLite: the derived Down of a plain add drops the constraint and leaves the schema as it was; a guarded add has no Down and its revert is refused")]
    public Task Derived_down() => Run(s => s.DerivedDownAsync());

    [Fact(DisplayName = "SQLite: the kind-checked inverse refuses a name that carries another kind, with and without ifExists, and drops a unique constraint")]
    public Task Kind_checked_inverse() => Run(s => s.KindCheckedInverseAsync());

    [Fact(DisplayName = "SQLite: DropConstraint of a constraint made by CreateTable and of one made by the add drops both")]
    public Task Drop_of_made_constraints() => Run(s => s.DropOfMadeConstraintsAsync());

    [Fact(DisplayName = "SQLite: the add on the library's own tables is refused by name")]
    public Task Library_tables() => Run(s => s.LibraryTablesAsync());

    [Fact(DisplayName = "SQLite: a foreign key over two columns references a composite key and a unique constraint made by the builder")]
    public Task Foreign_keys() => Run(s => s.ForeignKeysToBuilderKeysAsync());
}
