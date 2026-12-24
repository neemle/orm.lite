using System.Data;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Sqlite;
using Neemle.OrmLite.Tests.Unit.Doubles;

namespace Neemle.OrmLite.Tests.Unit.Sequences;

public sealed class SqliteSequencePlanTests
{
    private const string Ensure =
        "CREATE TABLE IF NOT EXISTS \"orm_sequences\" (\"name\" text NOT NULL PRIMARY KEY, \"start\" integer NOT NULL, "
        + "\"increment\" integer NOT NULL, \"last\" integer, \"created_by\" text NOT NULL)";

    private const string Insert =
        "INSERT INTO \"orm_sequences\" (\"name\", \"start\", \"increment\", \"last\", \"created_by\") "
        + "VALUES ('s', 10, -5, NULL, '0100_seq')";

    private const string Delete = "DELETE FROM \"orm_sequences\" WHERE \"name\" = 's'";

    private const string DeleteOwn = "DELETE FROM \"orm_sequences\" WHERE (\"name\" = 's' AND \"created_by\" = '0100_seq')";

    private static readonly string[] Library = ["name", "start", "increment", "last", "created_by"];

    private static DataTable Schema() => FakeDatabase.Rows(
        [new (string, object?)[] { ("type", "table"), ("name", "orm_sequences"), ("tbl_name", "orm_sequences"),
            ("sql", "CREATE TABLE orm_sequences") }]);

    private static DataTable Columns(string[] names) => FakeDatabase.Rows(names.Select((n, i) => new (string, object?)[]
    {
        ("cid", (long)i), ("name", n), ("type", "text"), ("notnull", 0L), ("dflt_value", null), ("pk", 0L), ("hidden", 0L),
    }).ToArray());

    private static RoutedCatalog Catalog(bool table, string? stored = null, string[]? columns = null) => new(text =>
    {
        if (text.Contains("sqlite_schema", StringComparison.Ordinal)) return table ? Schema() : null;
        if (text.Contains("table_xinfo", StringComparison.Ordinal)) return Columns(columns ?? Library);
        return stored is not null && text.Contains("'" + stored + "'", StringComparison.Ordinal)
            ? FakeDatabase.Rows([("name", stored)])
            : null;
    });

    private static async Task<List<string>> PlanAsync(RoutedCatalog catalog, Node operation)
    {
        await using var connection = catalog.Connection();
        var planner = (IVersionedMigrationPlanner)SqliteProvider.Instance.Planner!;
        await using var unit = (SqliteMigrationUnit)await planner.BeginUnitAsync(
            connection, [operation], "0100_seq", CancellationToken.None);
        var read = new SqliteCatalog(SqliteProvider.Instance, connection, new RoutedCatalog.Transaction(connection));
        var planned = operation is CreateSequence create
            ? await unit.CreateSequenceAsync(read, create, CancellationToken.None)
            : await unit.DropSequenceAsync(read, (DropSequence)operation, CancellationToken.None);
        return planned.Select(s => s.Text).ToList();
    }

    private static async Task<List<string>> PlanThroughUnitAsync(RoutedCatalog catalog, Node operation)
    {
        await using var connection = catalog.Connection();
        var planner = (IVersionedMigrationPlanner)SqliteProvider.Instance.Planner!;
        await using var unit = await planner.BeginUnitAsync(connection, [operation], "0100_seq", CancellationToken.None);
        var planned = await unit.PlanAsync(operation, new RoutedCatalog.Transaction(connection), CancellationToken.None);
        return planned.Select(s => s.Text).ToList();
    }

    [Fact(DisplayName = "ORML-610 the unit's PlanAsync plans a CreateSequence and a DropSequence against the catalogue")]
    public async Task The_unit_plans_both_operations()
    {
        var create = await PlanThroughUnitAsync(Catalog(false), new CreateSequence("s", 10, -5));
        var drop = await PlanThroughUnitAsync(Catalog(true, "s"), new DropSequence("s"));

        Assert.Equal(new[] { Ensure, Insert }, create);
        Assert.Equal(new[] { Delete }, drop);
    }

    [Theory(DisplayName = "ORML-610 a create makes the table when it is missing and inserts the row with the migration version")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_create_inserts_the_row(bool table)
    {
        var plan = await PlanAsync(Catalog(table), new CreateSequence("s", 10, -5));

        Assert.Equal(new[] { Ensure, Insert }, plan);
    }

    [Fact(DisplayName = "ORML-610 a guarded create of a sequence that is there plans nothing, a strict one is refused by name")]
    public async Task A_duplicate_is_skipped_or_refused()
    {
        var guarded = await PlanAsync(Catalog(true, "s"), new CreateSequence("s"));
        var strict = await Assert.ThrowsAsync<InvalidOperationException>(
            () => PlanAsync(Catalog(true, "s"), new CreateSequence("s", IfNotExists: false)));

        Assert.Empty(guarded);
        Assert.Contains("'s'", strict.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "ORML-610 an increment of zero is refused")]
    public async Task A_zero_increment_is_refused() =>
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => PlanAsync(Catalog(false), new CreateSequence("s", Increment: 0)));

    [Fact(DisplayName = "ORML-610 a drop deletes the row of a sequence that is there")]
    public async Task A_drop_deletes_the_row() =>
        Assert.Equal(new[] { Delete }, await PlanAsync(Catalog(true, "s"), new DropSequence("s")));

    [Theory(DisplayName = "ORML-610 a drop of a missing sequence plans nothing when guarded and is refused by name when strict")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_missing_sequence_is_skipped_or_refused(bool table)
    {
        var guarded = await PlanAsync(Catalog(table), new DropSequence("s"));
        var strict = await Assert.ThrowsAsync<UnknownSequenceException>(
            () => PlanAsync(Catalog(table), new DropSequence("s", false)));

        Assert.Empty(guarded);
        Assert.Equal(("sqlite", "s"), (strict.Provider, strict.Name));
    }

    [Fact(DisplayName = "ORML-610 the derived inverse of a guarded create deletes only the row its own migration made")]
    public async Task The_inverse_deletes_only_its_own_row()
    {
        var inverse = Assert.IsType<DropSequence>(MigrationOps.Inverse(new CreateSequence("s")));

        Assert.Equal(new[] { DeleteOwn }, await PlanAsync(Catalog(true, "s"), inverse));
        Assert.Empty(await PlanAsync(Catalog(false), inverse));
        Assert.Equal(OpClass.Lossy, MigrationOps.ClassOf(new DropSequence("s")));
        Assert.Equal(OpClass.Reversible, MigrationOps.ClassOf(new CreateSequence("s")));
    }

    [Fact(DisplayName = "ORML-610 a table of the library's name with other columns is refused by name")]
    public async Task A_foreign_table_of_that_name_is_refused()
    {
        var refusal = await Assert.ThrowsAsync<InvalidOperationException>(
            () => PlanAsync(Catalog(true, columns: ["id"]), new CreateSequence("s")));

        Assert.Contains("'orm_sequences'", refusal.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "ORML-614 a Script of two sequence operations on SQLite is refused, the second reading what the first writes")]
    public void A_script_of_two_sequence_operations_is_refused()
    {
        var script = new Script([new CreateSequence("a"), new CreateSequence("b")]);

        var refusal = Assert.Throws<NotSupportedException>(() => SqliteProvider.Instance.Planner!.Validate([script]));

        Assert.Contains(nameof(CreateSequence), refusal.Message, StringComparison.Ordinal);
        Assert.Contains("sequences", refusal.Message, StringComparison.Ordinal);
    }
}
