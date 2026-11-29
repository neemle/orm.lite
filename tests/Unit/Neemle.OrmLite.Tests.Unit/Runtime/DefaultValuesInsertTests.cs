using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Tests.Unit.Doubles;

namespace Neemle.OrmLite.Tests.Unit.Runtime;

/// <summary>
/// ORML-266 (fresh §803 pass 3 round 2 P3R2-F3): an insert row that names no column takes every column's default. It
/// renders as the standard DEFAULT VALUES on both providers (it used to render "()" VALUES "()", a syntax error on
/// both). DEFAULT VALUES is exactly one row, so an insert of several such rows, or an upsert of one (SQLite has no ON
/// CONFLICT after DEFAULT VALUES), is refused before any SQL on every provider alike.
/// </summary>
public sealed class DefaultValuesInsertTests
{
    private sealed class Defaulted
    {
        public long Id { get; set; }

        public string Note { get; set; } = "";
    }

    static DefaultValuesInsertTests() =>
        OrmMeta.Register<Defaulted>(EntityDescriptor.Of("Defaulted", "unit_defaulted", true)
            .Property("Id", "id", ColumnType.Int64, false, true)
            .Property("Note", "note", ColumnType.Text, false, false)
            .GeneratedKey());

    private static Query<Defaulted> Query(FakeDatabase store, ISqlProvider provider) =>
        new(new OrmContext(store.Source(), provider), _ => new Defaulted());

    public static TheoryData<string> Providers => ["sqlite", "postgres"];

    private static ISqlProvider Provider(string name) => name == "sqlite"
        ? Sqlite.SqliteProvider.Instance
        : Postgres.PostgresProvider.Instance;

    [Theory(DisplayName = "ORML-266 a row that names no column renders INSERT ... DEFAULT VALUES on both providers")]
    [MemberData(nameof(Providers))]
    public void A_row_naming_no_column_is_default_values(string provider)
    {
        var statement = Query(new FakeDatabase(), Provider(provider)).CompileInsertMany([new Row<Defaulted>()]);

        Assert.Equal("INSERT INTO \"unit_defaulted\" DEFAULT VALUES", statement.Text);
        Assert.Empty(statement.Parameters);
    }

    [Theory(DisplayName = "ORML-266 one statement of several rows naming no column, or an upsert of one, is refused before any SQL")]
    [MemberData(nameof(Providers))]
    public async Task Several_default_rows_in_one_statement_or_an_upsert_are_refused(string provider)
    {
        var store = new FakeDatabase();
        var query = Query(store, Provider(provider));

        var several = Assert.Throws<InvalidOperationException>(
            () => query.CompileInsertMany([new Row<Defaulted>(), new Row<Defaulted>()]));
        var upsert = await Assert.ThrowsAsync<InvalidOperationException>(
            () => query.UpsertAsync(new Row<Defaulted>(), [d => d.Id], OnConflict.DoNothing));

        Assert.Equal("an insert that names no column takes every column's default (DEFAULT VALUES), which is one row "
            + "per statement and has no ON CONFLICT clause; this insert has 2 row(s), so it is refused before any SQL.",
            several.Message);
        Assert.Equal("an insert that names no column takes every column's default (DEFAULT VALUES), which is one row "
            + "per statement and has no ON CONFLICT clause; this insert has 1 row(s) and an ON CONFLICT clause, so it is "
            + "refused before any SQL.", upsert.Message);
        Assert.Empty(store.Executed);
    }

    [Fact(DisplayName = "ORML-266 InsertManyAsync of several rows naming no column is refused before any SQL")]
    public async Task Several_default_rows_through_insert_many_are_refused()
    {
        var store = new FakeDatabase();

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => Query(store, Postgres.PostgresProvider.Instance)
            .InsertManyAsync([new Row<Defaulted>(), new Row<Defaulted>(), new Row<Defaulted>()]));

        Assert.Contains("this insert has 3 row(s), so it is refused before any SQL.", error.Message, StringComparison.Ordinal);
        Assert.Empty(store.Executed);
    }

    [Fact(DisplayName = "ORML-266 an InsertManyAsync of no row is refused before any SQL")]
    public async Task No_row_is_refused()
    {
        var store = new FakeDatabase();

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => Query(store, Postgres.PostgresProvider.Instance).InsertManyAsync([]));

        Assert.Equal("InsertManyAsync needs at least one row.", error.Message);
        Assert.Empty(store.Executed);
    }

    [Fact(DisplayName = "ORML-266 InsertManyAsync of rows naming only a database-clock column is one statement of several rows")]
    public async Task Clock_only_rows_stay_one_statement()
    {
        var store = new FakeDatabase().Answer(2);

        Assert.Equal(2, await Query(store, Postgres.PostgresProvider.Instance).InsertManyAsync([
            new Row<Defaulted>().WithNow(d => d.Note), new Row<Defaulted>().WithNow(d => d.Note),
        ]));

        var executed = Assert.Single(store.Executed);
        Assert.StartsWith("INSERT INTO \"unit_defaulted\" (\"note\") VALUES (", executed.Text, StringComparison.Ordinal);
        Assert.Equal(2, executed.Text.Split("), (").Length);
    }
}
