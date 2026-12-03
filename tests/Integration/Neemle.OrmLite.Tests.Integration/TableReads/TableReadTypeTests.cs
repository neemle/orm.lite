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

    private static async Task ThroughTheLibraryAsync(DataOpDb db, string sql)
    {
        await using var connection = await db.Db.DataSource.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    [SkippableFact(DisplayName = "ORML-291 AC8 SQLite maps a hand-made table by the engine's affinity rule on the declared type, in any spelling and case")]
    public async Task Sqlite_declared_types()
    {
        await using var db = await DataOpDb.OpenAsync("sqlite");
        await db.Scratch.ExecuteAsync(
            "CREATE TABLE tr_decl (Id INTEGER PRIMARY KEY, a varchar(20), b CLOB, c FLOAT, d DOUBLE PRECISION, e BIGINT, f Boolean, g BLOB, h REAL, i TEXT, j NCHAR(4));"
            + "INSERT INTO tr_decl VALUES (1, 'va', 'cl', 1.5, 2.5, 9000000000, 1, X'0A0B', 3.5, 'tx', 'nc');"
            + "INSERT INTO tr_decl VALUES (2, NULL, NULL, NULL, NULL, NULL, 0, NULL, NULL, NULL, NULL)");

        var read = await db.Db.ReadTableAsync("tr_decl", new TableReadOptions { OrderBy = [new TableOrder("ID")] });

        Assert.Equal(
            [TableValueKind.Int64, TableValueKind.Text, TableValueKind.Text, TableValueKind.Double, TableValueKind.Double, TableValueKind.Int64,
                TableValueKind.Boolean, TableValueKind.Bytes, TableValueKind.Double, TableValueKind.Text, TableValueKind.Text],
            read.Schema.Columns.Select(c => c.Kind));
        Assert.Equal([1L, "va", "cl", 1.5d, 2.5d, 9000000000L, true, new byte[] { 10, 11 }, 3.5d, "tx", "nc"], read.Rows[0].ToArray());
        Assert.Equal([2L, null, null, null, null, null, false, null, null, null, null], read.Rows[1].ToArray());
        Assert.Equal(0, read.Schema.IndexOf("ID"));
    }

    [SkippableFact(DisplayName = "ORML-291 AC8 SQLite refuses by column a declared type with NUMERIC affinity or no type, on a real table")]
    public async Task Sqlite_unmapped_declared_types()
    {
        await using var db = await DataOpDb.OpenAsync("sqlite");
        await db.Scratch.ExecuteAsync("CREATE TABLE tr_odd (id integer, amount decimal(10,2))");

        var error = await Assert.ThrowsAsync<TableReadException>(() => db.Db.ReadTableAsync("tr_odd"));

        Assert.Equal(TableReadError.UnsupportedColumnType, error.Error);
        Assert.Equal("amount", error.Column);
    }

    [SkippableFact(DisplayName = "ORML-291 R6 a stored column definition SQLite's column reader refuses does not fail the read: the column reads as its declared text")]
    public async Task Sqlite_a_definition_the_column_reader_refuses()
    {
        await using var db = await DataOpDb.OpenAsync("sqlite");
        await ThroughTheLibraryAsync(db, "CREATE TABLE tr_split (id integer PRIMARY KEY, d text COLLATE orm_decimal CONSTRAINT stray)");
        await ThroughTheLibraryAsync(db, "INSERT INTO tr_split VALUES (1, '1.50')");

        var read = await db.Db.ReadTableAsync("tr_split");

        Assert.Equal([TableValueKind.Int64, TableValueKind.Text], read.Schema.Columns.Select(c => c.Kind));
        Assert.Equal([1L, "1.50"], read.Rows[0].ToArray());
    }

    [SkippableFact(DisplayName = "ORML-291 AC8 PostgreSQL maps the types a hand-made table has beyond the library's own: smallint, real, character varying, character, timestamp without time zone and json")]
    public async Task Postgres_hand_made_types()
    {
        await using var db = await DataOpDb.OpenAsync("postgres");
        await db.Scratch.ExecuteAsync(
            "CREATE TABLE tr_pg (a smallint, b real, c varchar(20), d char(3), e timestamp, f json, g numeric);"
            + "INSERT INTO tr_pg VALUES (7, 1.5, 'vc', 'ch', '2024-05-06 07:08:09', '{\"k\": 1}', 12.5)");

        var read = await db.Db.ReadTableAsync("tr_pg");

        Assert.Equal(
            [TableValueKind.Int16, TableValueKind.Single, TableValueKind.Text, TableValueKind.Text, TableValueKind.Timestamp, TableValueKind.Json, TableValueKind.Decimal],
            read.Schema.Columns.Select(c => c.Kind));
        var row = read.Rows[0];
        Assert.Equal((short)7, row[0]);
        Assert.Equal(1.5f, row[1]);
        Assert.Equal("vc", row[2]);
        Assert.Equal("ch ", row[3]);
        Assert.Equal(new DateTime(2024, 5, 6, 7, 8, 9), row[4]);
        Assert.Equal(DateTimeKind.Unspecified, ((DateTime)row[4]!).Kind);
        Assert.True(Jsonb.SameDocument(Jsonb.Parse("{\"k\": 1}"), (Jsonb)row[5]!));
        Assert.Equal(12.5m, row[6]);
    }

    [SkippableTheory(DisplayName = "ORML-291 AC8 a stored value the column's kind cannot hold is UnreadableValue naming the column, with no value in the message: a boolean that is neither 0 nor 1 and an integer holding text on SQLite, NaN in a numeric on PostgreSQL")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task Unreadable_values(string engine)
    {
        await using var db = await DataOpDb.OpenAsync(engine);
        await db.Scratch.ExecuteAsync(engine == "sqlite"
            ? "CREATE TABLE tr_bad (id integer, flag boolean, n integer); INSERT INTO tr_bad VALUES (1, 2, 5), (2, 1, 'SECRET-text')"
            : "CREATE TABLE tr_bad (id integer, amount numeric); INSERT INTO tr_bad VALUES (1, 'NaN')");

        var error = await Assert.ThrowsAsync<TableReadException>(() => db.Db.ReadTableAsync("tr_bad", new TableReadOptions { OrderBy = [new TableOrder("id")] }));

        Assert.Equal(TableReadError.UnreadableValue, error.Error);
        Assert.Equal(engine == "sqlite" ? "flag" : "amount", error.Column);
        Assert.Null(error.InnerException);
        Assert.DoesNotContain("SECRET", error.Message, StringComparison.Ordinal);
        if (engine == "sqlite")
        {
            var integer = await Assert.ThrowsAsync<TableReadException>(() => db.Db.ReadTableAsync("tr_bad", new TableReadOptions { Where = ColumnPredicate.Equal(ColumnValue.Column("id"), ColumnValue.Integer(2)) }));
            Assert.Equal("n", integer.Column);
            Assert.DoesNotContain("SECRET", integer.Message, StringComparison.Ordinal);
        }
    }
}
