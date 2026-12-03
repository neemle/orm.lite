using Microsoft.Data.Sqlite;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

// ORML-281 on real SQLite: CHECK constraints in CreateTable, and the add and the drop on an existing table, which are one rebuild of the
// table that keeps rows, indexes, views, triggers and the foreign keys of other tables.
public sealed class SqliteCheckConstraintTests
{
    private static async Task Run(Func<CheckConstraintScenario, Task> body)
    {
        using var files = new SqliteFiles();
        var path = files.Path("check.db");
        var options = new OrmLiteOptions { Provider = "sqlite", Path = path };
        var source = SqliteProviderFactory.Instance.CreateDataSource(options, DbLaneKind.Request);
        var provider = SqliteProviderFactory.Instance.CreateProvider(options);
        await body(new CheckConstraintScenario(
            source,
            provider,
            () => new SqliteConnection("Data Source=" + path + ";Pooling=False"),
            "PRAGMA foreign_keys = ON"));
    }

    [Fact(DisplayName = "SQLite: a table-level and a column-level check in CreateTable refuse a violating insert as a Check violation, accept a satisfying row and a NULL predicate, and are found by name as Check")]
    public Task Create_table() => Run(s => s.CreateTableAsync());

    [Fact(DisplayName = "SQLite: the library's own inline CHECKs of a decimal and a JSON column stay beside the named column check")]
    public Task Inline_checks_kept() => Run(s => s.InlineChecksKeptAsync());

    [Fact(DisplayName = "SQLite: AddCheckConstraint keeps rows, indexes, view, trigger, child foreign keys and every earlier constraint, enforces the check, and a later AddForeignKey keeps it")]
    public Task Add_over_rows() => Run(s => s.AddOverRowsAsync());

    [Fact(DisplayName = "SQLite: rows that violate the check, a name any constraint carries, an undeclared column and an absent table each fail and change nothing")]
    public Task Refusals() => Run(s => s.RefusalsChangeNothingAsync());

    [Fact(DisplayName = "SQLite: DropCheckConstraint drops a check by name, refuses a unique, foreign key or primary key by name, is a no-op for an absent name with ifExists and an error without it")]
    public Task Drop() => Run(s => s.DropAsync());

    [Fact(DisplayName = "SQLite: DropCheckConstraint cuts an inline column check and keeps the column's NOT NULL and DEFAULT")]
    public Task Drop_inline() => Run(s => s.DropInlineAsync());

    [Fact(DisplayName = "SQLite: a guarded add of a present name of any kind is a no-op and a guarded add with a guarded drop run twice changes nothing more")]
    public Task Guarded() => Run(s => s.GuardedAsync());

    [Fact(DisplayName = "SQLite: a skipped guarded add keeps the rowids and a plain add rebuilds the table, which compacts them")]
    public Task Guarded_skip_keeps_rowids() => Run(s => s.GuardedSkipKeepsRowidsAsync());

    [Fact(DisplayName = "SQLite: the derived Down of a plain add drops the check, a guarded add has no Down, and the kind-checked inverse refuses another kind")]
    public Task Derived_down() => Run(s => s.DerivedDownAsync());

    [Fact(DisplayName = "SQLite: DropColumn of a column with a column-level check works and the check goes with it")]
    public Task Drop_column_column_check() => Run(s => s.DropColumnWithColumnCheckAsync());

    [Fact(DisplayName = "SQLite: DropColumn of a column a table-level check names is the engine's behaviour, pinned as observed")]
    public Task Drop_column_table_check() => Run(s => s.DropColumnWithTableCheckAsync());

    [Fact(DisplayName = "SQLite: the add and every drop form on the library's own tables are refused by name")]
    public Task Library_tables() => Run(s => s.LibraryTablesAsync());

    [Fact(DisplayName = "SQLite: a 64-byte constraint name is refused in every form on PostgreSQL and 63 bytes are accepted; SQLite has no limit")]
    public Task Long_names() => Run(s => s.LongNamesAsync());

    [Fact(DisplayName = "SQLite: the predicate matrix accepts and rejects the same rows at create time and at add time")]
    public Task Predicate_matrix() => Run(s => s.PredicateMatrixAsync());

    [Fact(DisplayName = "SQLite: decimal(12,2) rows are accepted and refused alike by the same predicates at create time and at add time")]
    public Task Decimal_parity() => Run(s => s.DecimalParityAsync());

    [Fact(DisplayName = "SQLite: a JSON key read in Number order inside a CHECK, as observed")]
    public Task Json_number_order() => Run(s => s.JsonNumberOrderAsync());
}
