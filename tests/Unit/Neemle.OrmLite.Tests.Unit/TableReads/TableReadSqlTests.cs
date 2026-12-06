namespace Neemle.OrmLite.Tests.Unit.TableReads;

/// <summary>
/// ORML-291 U3 (AC5, AC10, AC13): the one data statement of a read, per provider, as golden text: the catalogue's columns in the
/// catalogue's order and never a star, quoted names, NULLS LAST on every order term, LIMIT and OFFSET as the provider writes
/// them, the predicate as ORML-280 renders it, and a hostile table name as one quoted identifier. The statement that ran is the
/// one the ORML-290 guard admitted: it is a read.
/// </summary>
public sealed class TableReadSqlTests
{
    private static readonly ScriptColumn[] Columns = [new("id", "integer", true), new("name", "text"), new("rank", "integer")];

    private static async Task<string> DataTextAsync(string engine, string table, TableReadOptions? options, ScriptColumn[]? columns = null)
    {
        await using var open = await OpenTable.OpenAsync(engine, "context", TableScripts.For(engine, table, columns ?? Columns));

        var read = await open.Context.ReadTableAsync(table, options);

        Assert.Empty(read.Rows);
        return Assert.Single(open.Store.Commands, c => TableScripts.IsData(c.Text)).Text;
    }

    [Theory(DisplayName = "ORML-291 AC7 AC13 an unfiltered read selects the catalogue's columns, in order, by quoted name and never a star")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task The_plain_statement(string engine) =>
        Assert.Equal("SELECT \"id\", \"name\", \"rank\" FROM \"items\"", await DataTextAsync(engine, "items", null));

    [Theory(DisplayName = "ORML-291 AC2 AC10 a predicate, two order terms with NULLS LAST, a limit and an offset are written as ORML-280 and the library write them")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task The_full_statement(string engine)
    {
        var options = new TableReadOptions
        {
            Where = ColumnPredicate.And(
                ColumnPredicate.Equal(ColumnValue.Column("name"), ColumnValue.Text("o'neil")),
                ColumnPredicate.Greater(ColumnValue.Column("rank"), ColumnValue.Integer(3))),
            OrderBy = [new TableOrder("rank"), new TableOrder("id", true)],
            Limit = 5,
            Offset = 2,
        };

        Assert.Equal(
            "SELECT \"id\", \"name\", \"rank\" FROM \"items\" WHERE (\"name\" = 'o''neil' AND \"rank\" > 3) "
            + "ORDER BY \"rank\" ASC NULLS LAST, \"id\" DESC NULLS LAST LIMIT 5 OFFSET 2",
            await DataTextAsync(engine, "items", options));
    }

    [Theory(DisplayName = "ORML-291 AC10 an offset alone and a limit of 0 are written as the provider writes them")]
    [InlineData("sqlite", " LIMIT -1 OFFSET 4")]
    [InlineData("postgres", " OFFSET 4")]
    public async Task Offset_alone_and_limit_zero(string engine, string offsetOnly)
    {
        Assert.Equal("SELECT \"id\", \"name\", \"rank\" FROM \"items\"" + offsetOnly, await DataTextAsync(engine, "items", new TableReadOptions { Offset = 4 }));
        Assert.Equal("SELECT \"id\", \"name\", \"rank\" FROM \"items\" LIMIT 0", await DataTextAsync(engine, "items", new TableReadOptions { Limit = 0 }));
        // ORML-353 (D2): SQLite writes the flag of Always as 1.
        var always = engine == "sqlite" ? "1" : "true";
        var every = new TableReadOptions { Where = ColumnPredicate.Always() };
        Assert.Equal(
            "SELECT \"id\", \"name\", \"rank\" FROM \"items\" WHERE " + always,
            await DataTextAsync(engine, "items", every));
    }

    [Theory(DisplayName = "ORML-291 AC5 AC7 a hostile table name and hostile column spellings are one quoted identifier each, and an order is written with the catalogue's spelling of the column")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task Hostile_names_are_quoted(string engine)
    {
        var columns = new ScriptColumn[] { new("i\"d", "integer", true), new("Name", "text") };
        var options = new TableReadOptions { OrderBy = [new TableOrder("i\"d")] };

        Assert.Equal(
            "SELECT \"i\"\"d\", \"Name\" FROM \"x\"\"; DROP TABLE y; --\" ORDER BY \"i\"\"d\" ASC NULLS LAST",
            await DataTextAsync(engine, "x\"; DROP TABLE y; --", options, columns));
    }

    [Fact(DisplayName = "ORML-291 AC7 AC10 on SQLite an order is written with the catalogue's spelling when the caller spells the column in another case")]
    public async Task The_catalogue_spelling_wins_on_sqlite()
    {
        var columns = new ScriptColumn[] { new("Id", "integer", true), new("Name", "text") };

        Assert.Equal(
            "SELECT \"Id\", \"Name\" FROM \"items\" ORDER BY \"Name\" DESC NULLS LAST",
            await DataTextAsync("sqlite", "items", new TableReadOptions { OrderBy = [new TableOrder("NAME", true)] }, columns));
    }

    [Theory(DisplayName = "ORML-291 AC13 the statement that ran is a read of the one table and no statement but the catalogue reads came before it")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task One_data_statement_after_the_catalogue(string engine)
    {
        await using var open = await OpenTable.OpenAsync(engine, "context", TableScripts.For(engine, "items", Columns));

        await open.Context.ReadTableAsync("items");

        var texts = open.Store.Commands.Select(c => c.Text).ToList();
        Assert.True(TableScripts.IsData(texts[^1]));
        Assert.All(texts.Take(texts.Count - 1), t => Assert.False(TableScripts.IsData(t)));
        Assert.Equal(1, open.Store.Opened);
    }
}
