using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Tests.Integration.DataOps;

namespace Neemle.OrmLite.Tests.Integration.TableReads;

// ORML-291 I1 on a real engine: a table with NO entity class (made by the migration runner, plus the columns only a hand-made
// table has) is read whole, every column in the catalogue's order, each value of the CLR type the provider's value map names.
// Nothing here registers an entity, so the read cannot lean on one.
public sealed class TableReadTypeTests
{
    private static readonly Guid Ident = Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e");

    private static readonly DateTime Moment = new(2024, 5, 6, 7, 8, 9, DateTimeKind.Utc);

    private static async Task<DataOpDb> SeedAsync(string engine)
    {
        var db = await DataOpDb.OpenAsync(engine);
        await db.ApplyAsync(b => b
            .CreateTable("tr_typed", t => t
                .Column("id", ColumnType.Int64, false, true)
                .Column("t", ColumnType.Text)
                .Column("n32", ColumnType.Int32)
                .DecimalColumn("d", 12, 2)
                .DecimalColumn("wide", 28, 10)
                .Column("flag", ColumnType.Bool)
                .Column("dbl", ColumnType.Double)
                .Column("u", ColumnType.Uuid)
                .Column("at", ColumnType.Timestamp)
                .Column("day", ColumnType.Date)
                .JsonbColumn("doc"))
            .InsertData(
                "tr_typed", ["id", "t", "n32", "d", "wide", "flag", "dbl", "u", "at", "day", "doc"],
                [1L, "héllo 'wörld'", int.MaxValue, 1.50m, 123456789012345678.0123456789m, true, 2.5d, Ident, Moment, new DateTime(2024, 5, 6, 0, 0, 0, DateTimeKind.Utc), "{\"s\": \"hello\", \"n\": 7.5}"],
                [2L, null, int.MinValue, -0.05m, null, false, -0.25d, null, null, null, null]));
        await db.Scratch.ExecuteAsync(db.Postgres
            ? "ALTER TABLE tr_typed ADD COLUMN raw bytea; UPDATE tr_typed SET raw = '\\x0102ff'::bytea WHERE id = 1"
            : "ALTER TABLE tr_typed ADD COLUMN raw blob; UPDATE tr_typed SET raw = X'0102FF' WHERE id = 1");
        return db;
    }

    [SkippableTheory(DisplayName = "ORML-291 AC1 AC7 AC8 a table with no entity class reads every column in catalogue order, each value of the type the value map names, NULL as null")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task A_non_entity_table_reads_whole(string engine)
    {
        await using var db = await SeedAsync(engine);

        var read = await db.Db.ReadTableAsync("tr_typed", new TableReadOptions { OrderBy = [new TableOrder("id")] });

        var columns = read.Schema.Columns.Select(c => c.Name).ToArray();
        Assert.Equal(new[] { "id", "t", "n32", "d", "wide", "flag", "dbl", "u", "at", "day", "doc", "raw" }, columns);
        Assert.Equal("tr_typed", read.Schema.Table);
        Assert.Equal(2, read.Rows.Count);
        var first = read.Rows[0];
        Assert.Equal(1L, first["id"]);
        Assert.Equal("héllo 'wörld'", first["t"]);
        Assert.Equal(int.MaxValue, engine == "sqlite" ? Convert.ToInt32(first["n32"]) : first["n32"]);
        Assert.Equal(1.50m, first["d"]);
        Assert.Equal(123456789012345678.0123456789m, first["wide"]);
        Assert.Equal(true, first["flag"]);
        Assert.Equal(2.5d, first["dbl"]);
        Assert.True(Jsonb.SameDocument(Jsonb.Parse("{\"s\": \"hello\", \"n\": 7.5}"), (Jsonb)first["doc"]!));
        Assert.Equal(new byte[] { 1, 2, 255 }, first["raw"]);
        if (engine == "postgres")
        {
            Assert.Equal(int.MaxValue, first["n32"]);
            Assert.Equal(Ident, first["u"]);
            Assert.Equal(Moment, first["at"]);
            Assert.Equal(DateTimeKind.Utc, ((DateTime)first["at"]!).Kind);
            Assert.Equal(new DateOnly(2024, 5, 6), first["day"]);
        }
        else
        {
            Assert.Equal(Ident.ToString("D"), first["u"]);
            Assert.IsType<string>(first["at"]);
            Assert.IsType<string>(first["day"]);
        }
        var second = read.Rows[1];
        Assert.Equal(2L, second["id"]);
        foreach (var name in new[] { "t", "wide", "u", "at", "day", "doc", "raw" }) Assert.Null(second[name]);
        Assert.Equal(-0.05m, second["d"]);
        Assert.Equal(false, second["flag"]);
        Assert.Equal(-0.25d, second["dbl"]);
    }

    [SkippableTheory(DisplayName = "ORML-291 AC7 the schema reports the catalogue's name, native type, nullability and the kind of each column, and finds a column by name and by index")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task The_schema_reports_the_catalogue(string engine)
    {
        await using var db = await SeedAsync(engine);

        var schema = (await db.Db.ReadTableAsync("tr_typed", new TableReadOptions { Limit = 0 })).Schema;

        var byName = schema.Columns.ToDictionary(c => c.Name);
        Assert.Equal(TableValueKind.Int64, byName["id"].Kind);
        Assert.False(byName["id"].Nullable);
        Assert.True(byName["t"].Nullable);
        Assert.Equal(TableValueKind.Text, byName["t"].Kind);
        Assert.Equal(TableValueKind.Decimal, byName["d"].Kind);
        Assert.Equal(TableValueKind.Decimal, byName["wide"].Kind);
        Assert.Equal(TableValueKind.Boolean, byName["flag"].Kind);
        Assert.Equal(TableValueKind.Double, byName["dbl"].Kind);
        Assert.Equal(TableValueKind.Json, byName["doc"].Kind);
        Assert.Equal(TableValueKind.Bytes, byName["raw"].Kind);
        Assert.Equal(engine == "postgres" ? TableValueKind.Uuid : TableValueKind.Text, byName["u"].Kind);
        Assert.Equal(engine == "postgres" ? TableValueKind.Timestamp : TableValueKind.Text, byName["at"].Kind);
        Assert.Equal(engine == "postgres" ? TableValueKind.Date : TableValueKind.Text, byName["day"].Kind);
        Assert.Equal(engine == "postgres" ? TableValueKind.Int32 : TableValueKind.Int64, byName["n32"].Kind);
        Assert.Equal(engine == "postgres" ? "numeric(12,2)" : "text", byName["d"].NativeType.ToLowerInvariant());
        Assert.Equal(0, schema.IndexOf("id"));
        Assert.Equal(-1, schema.IndexOf("nope"));
    }
}
