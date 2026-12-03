using System.Data;

namespace Neemle.OrmLite.Tests.Unit.TableReads;

/// <summary>
/// ORML-291 U2 (AC3, AC6, AC8, AC9): what the catalogue refuses, refused by name after the lease and before the data statement:
/// an absent table and a view, a column of the predicate (however deep in the tree) or of the order that the table does not have,
/// and a column of a type the read does not map. The command log of each refusal holds catalogue commands only.
/// </summary>
public sealed class TableReadCatalogueTests
{
    public static TheoryData<string, string> Places => TableReadArgumentTests.Places;

    private static readonly ScriptColumn[] Items = [new("id", "integer", true), new("name", "text"), new("doc", "text")];

    private static ColumnValue Ghost => ColumnValue.Column("ghost");

    private static async Task<TableReadException> RefusedAsync(string engine, string where, TableReadOptions? options, ScriptColumn[]? columns = null,
        bool exists = true, Func<string, DataTable?>? route = null)
    {
        await using var open = await OpenTable.OpenAsync(engine, where, route ?? TableScripts.For(engine, "items", columns ?? Items, exists: exists));

        var buffered = await Assert.ThrowsAsync<TableReadException>(() => open.Target.ReadTableAsync("items", options));
        Assert.All(open.Store.Commands, c => Assert.False(TableScripts.IsData(c.Text), c.Text));
        // One connection did the whole call: a context leased it, a unit already had it.
        Assert.Equal(1, open.Store.Opened);

        var stream = open.Target.StreamTableAsync("items", options);
        await using var enumerator = stream.GetAsyncEnumerator();
        var streamed = await Assert.ThrowsAsync<QueryStreamException>(async () => await enumerator.MoveNextAsync());
        Assert.Equal(QueryStreamError.InvalidRequest, streamed.Error);
        var cause = Assert.IsType<TableReadException>(streamed.InnerException?.InnerException ?? streamed.InnerException);
        Assert.Equal(buffered.Error, cause.Error);
        Assert.Equal(buffered.Column, cause.Column);
        Assert.All(open.Store.Commands, c => Assert.False(TableScripts.IsData(c.Text), c.Text));
        return buffered;
    }

    [Theory(DisplayName = "ORML-291 AC3 AC6 an absent table is refused as UnknownTable naming it, with the catalogue read and nothing else")]
    [MemberData(nameof(Places))]
    public async Task An_absent_table(string engine, string where)
    {
        var error = await RefusedAsync(engine, where, null, exists: false);

        Assert.Equal(TableReadError.UnknownTable, error.Error);
        Assert.Equal("items", error.Table);
        Assert.Null(error.Column);
        Assert.Contains("'items'", error.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "ORML-291 AC6 a view is not a table: SQLite's schema lists it with another type and PostgreSQL's catalogue answers false, and both refuse it as UnknownTable")]
    public async Task A_view()
    {
        var onSqlite = TableScripts.Sqlite("items", Items);
        Func<string, DataTable?> asView = text => text.Contains("\"sqlite_schema\"", StringComparison.Ordinal)
            ? TableScripts.Data([("type", typeof(string)), ("name", typeof(string)), ("tbl_name", typeof(string)), ("sql", typeof(string))],
                ["view", "items", "items", "CREATE VIEW \"items\" AS SELECT 1"])
            : onSqlite(text);

        Assert.Equal(TableReadError.UnknownTable, (await RefusedAsync("sqlite", "context", null, route: asView)).Error);
        Assert.Equal(TableReadError.UnknownTable, (await RefusedAsync("postgres", "context", null, exists: false)).Error);
    }

    public static TheoryData<string, string, int> Trees()
    {
        var data = new TheoryData<string, string, int>();
        for (var i = 0; i < Predicates.Count; i++)
            foreach (var (engine, where) in new[] { ("sqlite", "context"), ("postgres", "context"), ("postgres", "unit") })
                data.Add(engine, where, i);
        return data;
    }

    // Each predicate hides the one unknown column at another depth of the tree, beside columns the table has.
    private static readonly IReadOnlyList<ColumnPredicate> Predicates =
    [
        ColumnPredicate.Equal(Ghost, ColumnValue.Integer(1)),
        ColumnPredicate.Equal(ColumnValue.Integer(1), Ghost),
        ColumnPredicate.And(ColumnPredicate.Equal(ColumnValue.Column("id"), ColumnValue.Integer(1)), ColumnPredicate.IsNull(Ghost)),
        ColumnPredicate.Or(ColumnPredicate.IsNotNull(ColumnValue.Column("name")), ColumnPredicate.Not(ColumnPredicate.IsNull(Ghost))),
        ColumnPredicate.In(ColumnValue.Column("id"), ColumnValue.Integer(1), Ghost),
        ColumnPredicate.Equal(ColumnValue.Lower(ColumnValue.Column("name")), ColumnValue.Lower(Ghost)),
        ColumnPredicate.Less(ColumnValue.Length(Ghost), ColumnValue.Integer(3)),
        ColumnPredicate.Equal(ColumnValue.Coalesce(ColumnValue.Column("name"), ColumnValue.Text("x"), ColumnValue.Lower(Ghost)), ColumnValue.Text("y")),
        ColumnPredicate.Equal(ColumnValue.JsonKeyValue("ghost", new JsonKey("k")), ColumnValue.Text("v")),
    ];

    [Theory(DisplayName = "ORML-291 AC3 AC9 an unknown column anywhere in the predicate (a comparison side, a nested and, or, not, in, coalesce, lower, length or a JSON key) is refused as UnknownColumn naming it")]
    [MemberData(nameof(Trees))]
    public async Task An_unknown_predicate_column(string engine, string where, int tree)
    {
        var error = await RefusedAsync(engine, where, new TableReadOptions { Where = Predicates[tree] });

        Assert.Equal(TableReadError.UnknownColumn, error.Error);
        Assert.Equal("ghost", error.Column);
        Assert.Equal("items", error.Table);
        Assert.Contains("'ghost'", error.Message, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "ORML-291 AC9 an unknown column of the order is refused as UnknownColumn naming it, and the predicate's columns are checked first")]
    [MemberData(nameof(Places))]
    public async Task An_unknown_order_column(string engine, string where)
    {
        var order = await RefusedAsync(engine, where, new TableReadOptions { OrderBy = [new TableOrder("id"), new TableOrder("phantom", true)] });
        Assert.Equal("phantom", order.Column);

        var both = await RefusedAsync(engine, where, new TableReadOptions
        {
            Where = ColumnPredicate.IsNull(Ghost),
            OrderBy = [new TableOrder("phantom")],
        });
        Assert.Equal("ghost", both.Column);
    }

    [Fact(DisplayName = "ORML-291 AC9 the column match is exact on PostgreSQL and ASCII case-insensitive on SQLite, in the predicate and in the order")]
    public async Task The_provider_compares_names()
    {
        var upper = new TableReadOptions { Where = ColumnPredicate.IsNull(ColumnValue.Column("NAME")), OrderBy = [new TableOrder("ID")] };

        var onPostgres = await RefusedAsync("postgres", "context", upper);
        Assert.Equal("NAME", onPostgres.Column);

        await using var sqlite = await OpenTable.OpenAsync("sqlite", "context", TableScripts.For("sqlite", "items", Items));
        var read = await sqlite.Context.ReadTableAsync("items", upper);
        Assert.Empty(read.Rows);
        Assert.Contains(sqlite.Store.Commands, c => TableScripts.IsData(c.Text));
    }

    [Theory(DisplayName = "ORML-291 AC9 Always() names no column and is accepted")]
    [MemberData(nameof(Places))]
    public async Task Always_is_accepted(string engine, string where)
    {
        await using var open = await OpenTable.OpenAsync(engine, where, TableScripts.For(engine, "items", Items));

        var read = await open.Target.ReadTableAsync("items", new TableReadOptions { Where = ColumnPredicate.Always() });

        Assert.Empty(read.Rows);
        Assert.Equal(3, read.Schema.Columns.Count);
    }

    [Theory(DisplayName = "ORML-291 AC8 a column of a type the map does not hold refuses the whole table by that column's name, though the read names only other columns")]
    [MemberData(nameof(Places))]
    public async Task An_unmapped_type_refuses_the_table(string engine, string where)
    {
        var columns = new[] { new ScriptColumn("id", "integer", true), new ScriptColumn("span", engine == "sqlite" ? "numeric" : "interval") };

        var error = await RefusedAsync(engine, where, new TableReadOptions { Where = ColumnPredicate.IsNull(ColumnValue.Column("id")) }, columns);

        Assert.Equal(TableReadError.UnsupportedColumnType, error.Error);
        Assert.Equal("span", error.Column);
        Assert.Contains(engine == "sqlite" ? "'numeric'" : "'interval'", error.Message, StringComparison.Ordinal);
    }
}
