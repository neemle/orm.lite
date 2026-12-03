using System.Data;

namespace Neemle.OrmLite.Tests.Unit.TableReads;

/// <summary>
/// ORML-291 U4 (AC7, AC8): the value map of each provider, row by row, through a reader double that answers as the driver
/// would: the native type the catalogue reports gives the kind and the CLR value, a NULL is null, a stored value the kind cannot
/// hold is UnreadableValue by the name of its column with no value in the message, and a native type the map does not hold is
/// UnsupportedColumnType by column.
/// </summary>
public sealed class TableReadValueMapTests
{
    private static readonly Guid Ident = Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e");

    private static readonly DateTime Moment = new(2024, 5, 6, 7, 8, 9, DateTimeKind.Utc);

    private static async Task<TableReadResult> ReadAsync(string engine, ScriptColumn[] columns, DataTable data, string? createText = null)
    {
        var route = engine == "sqlite"
            ? TableScripts.Sqlite("t", columns, data, createText: createText)
            : TableScripts.Postgres(columns, data);
        await using var open = await OpenTable.OpenAsync(engine, "context", route);
        return await open.Context.ReadTableAsync("t");
    }

    [Fact(DisplayName = "ORML-291 AC8 PostgreSQL maps every native type of the value map to its kind and CLR value, keeps the catalogue's type text and reads NULL as null")]
    public async Task The_postgres_map()
    {
        (string Type, TableValueKind Kind, Type Clr, object Value)[] map =
        [
            ("smallint", TableValueKind.Int16, typeof(short), (short)7),
            ("integer", TableValueKind.Int32, typeof(int), 70000),
            ("bigint", TableValueKind.Int64, typeof(long), 7_000_000_000L),
            ("real", TableValueKind.Single, typeof(float), 1.5f),
            ("double precision", TableValueKind.Double, typeof(double), 2.25d),
            ("numeric", TableValueKind.Decimal, typeof(decimal), 123456789012345678.0123456789m),
            ("numeric(12,2)", TableValueKind.Decimal, typeof(decimal), 1.50m),
            ("boolean", TableValueKind.Boolean, typeof(bool), true),
            ("text", TableValueKind.Text, typeof(string), "héllo"),
            ("character varying(20)", TableValueKind.Text, typeof(string), "varchar"),
            ("character(3)", TableValueKind.Text, typeof(string), "chr"),
            ("uuid", TableValueKind.Uuid, typeof(Guid), Ident),
            ("date", TableValueKind.Date, typeof(DateOnly), new DateOnly(2024, 5, 6)),
            ("timestamp with time zone", TableValueKind.Timestamp, typeof(DateTime), Moment),
            ("timestamp(3) with time zone", TableValueKind.Timestamp, typeof(DateTime), Moment),
            ("timestamp without time zone", TableValueKind.Timestamp, typeof(DateTime), new DateTime(2024, 5, 6, 7, 8, 9, DateTimeKind.Unspecified)),
            ("jsonb", TableValueKind.Json, typeof(Jsonb), "{\"a\":1}"),
            ("json", TableValueKind.Json, typeof(Jsonb), "{\"b\":2}"),
            ("bytea", TableValueKind.Bytes, typeof(byte[]), new byte[] { 1, 2, 255 }),
        ];
        var columns = map.Select((m, i) => new ScriptColumn("c" + i, m.Type)).ToArray();
        var clrOfDocument = (Type t) => t == typeof(Jsonb) ? typeof(string) : t;
        var data = TableScripts.Data(
            map.Select((m, i) => ("c" + i, clrOfDocument(m.Clr))).ToArray(),
            map.Select(m => m.Value).ToArray(), map.Select(_ => (object?)null).ToArray());

        var read = await ReadAsync("postgres", columns, data);

        Assert.Equal(2, read.Rows.Count);
        for (var i = 0; i < map.Length; i++)
        {
            var info = read.Schema.Columns[i];
            Assert.Equal(map[i].Type, info.NativeType);
            Assert.Equal(map[i].Kind, info.Kind);
            var value = read.Rows[0][i];
            Assert.IsType(map[i].Clr, value);
            if (value is Jsonb document) Assert.True(Jsonb.SameDocument(Jsonb.Parse((string)map[i].Value), document));
            else Assert.Equal(map[i].Value, value);
            Assert.Null(read.Rows[1][i]);
        }
        // The Kind of a moment is the driver's (the Integration tier reads it from a real server); a table of rows keeps none.
    }

    [Fact(DisplayName = "ORML-291 AC8 PostgreSQL refuses an array, an enum, a domain, interval, money, a range and every other native type by the column's name, quoting the type")]
    public async Task Postgres_refusals()
    {
        foreach (var type in new[] { "integer[]", "text[]", "mood", "\"MyEnum\"", "interval", "money", "tstzrange", "inet", "bit(3)", "point", "time without time zone", "xml" })
        {
            var columns = new[] { new ScriptColumn("id", "integer"), new ScriptColumn("odd", type) };
            await using var open = await OpenTable.OpenAsync("postgres", "context", TableScripts.Postgres(columns));

            var error = await Assert.ThrowsAsync<TableReadException>(() => open.Context.ReadTableAsync("t"));

            Assert.Equal(TableReadError.UnsupportedColumnType, error.Error);
            Assert.Equal("odd", error.Column);
            Assert.Contains("'" + type + "'", error.Message, StringComparison.Ordinal);
        }
    }

    [Fact(DisplayName = "ORML-291 AC8 SQLite maps the declared type by the engine's affinity rule, in the engine's order: INT, then CHAR CLOB TEXT, then BLOB, then REAL FLOA DOUB, and boolean exactly")]
    public async Task The_sqlite_affinity_map()
    {
        (string Declared, TableValueKind Kind, object Stored, object Expected)[] map =
        [
            ("integer", TableValueKind.Int64, 7L, 7L),
            ("INTEGER", TableValueKind.Int64, 8L, 8L),
            ("BIGINT", TableValueKind.Int64, 9L, 9L),
            ("int8", TableValueKind.Int64, 10L, 10L),
            ("unsigned big int", TableValueKind.Int64, 11L, 11L),
            ("boolean", TableValueKind.Boolean, 1L, true),
            ("Boolean", TableValueKind.Boolean, 0L, false),
            ("text", TableValueKind.Text, "abc", "abc"),
            ("TEXT", TableValueKind.Text, "abd", "abd"),
            ("varchar(20)", TableValueKind.Text, "abe", "abe"),
            ("nchar(5)", TableValueKind.Text, "abf", "abf"),
            ("clob", TableValueKind.Text, "abg", "abg"),
            ("blob", TableValueKind.Bytes, new byte[] { 1, 2 }, new byte[] { 1, 2 }),
            ("real", TableValueKind.Double, 1.5d, 1.5d),
            ("float", TableValueKind.Double, 2.5d, 2.5d),
            ("double precision", TableValueKind.Double, 3.5d, 3.5d),
            ("charint", TableValueKind.Int64, 12L, 12L),
        ];
        var columns = map.Select((m, i) => new ScriptColumn("c" + i, m.Declared)).ToArray();
        var data = TableScripts.Data(
            map.Select((m, i) => ("c" + i, m.Stored.GetType())).ToArray(),
            map.Select(m => m.Stored).ToArray(), map.Select(_ => (object?)null).ToArray());

        var read = await ReadAsync("sqlite", columns, data);

        for (var i = 0; i < map.Length; i++)
        {
            Assert.Equal(map[i].Kind, read.Schema.Columns[i].Kind);
            Assert.Equal(map[i].Declared, read.Schema.Columns[i].NativeType);
            Assert.Equal(map[i].Expected, read.Rows[0][i]);
            Assert.Null(read.Rows[1][i]);
        }
    }

    [Fact(DisplayName = "ORML-291 AC8 SQLite refuses by the column's name a declared type with NUMERIC affinity or no type: numeric, decimal(p,s), datetime, an empty type")]
    public async Task Sqlite_refusals()
    {
        foreach (var declared in new[] { "numeric", "decimal(10,2)", "datetime", "date", "" })
        {
            var columns = new[] { new ScriptColumn("id", "integer"), new ScriptColumn("odd", declared) };
            await using var open = await OpenTable.OpenAsync("sqlite", "context", TableScripts.Sqlite("t", columns));

            var error = await Assert.ThrowsAsync<TableReadException>(() => open.Context.ReadTableAsync("t"));

            Assert.Equal(TableReadError.UnsupportedColumnType, error.Error);
            Assert.Equal("odd", error.Column);
            Assert.Contains("'" + declared + "'", error.Message, StringComparison.Ordinal);
        }
    }

    [Fact(DisplayName = "ORML-291 OQ-2 SQLite reads a uuid, a timestamp and a date as the canonical text the library wrote, because all three are declared text")]
    public async Task The_sqlite_text_residual()
    {
        var columns = new[] { new ScriptColumn("u", "text"), new ScriptColumn("at", "text"), new ScriptColumn("day", "text") };
        var data = TableScripts.Data([("u", typeof(string)), ("at", typeof(string)), ("day", typeof(string))],
            [Ident.ToString("D"), "2024-05-06T07:08:09.0000000Z", "2024-05-06"]);

        var read = await ReadAsync("sqlite", columns, data);

        Assert.All(read.Schema.Columns, c => Assert.Equal(TableValueKind.Text, c.Kind));
        Assert.Equal([Ident.ToString("D"), "2024-05-06T07:08:09.0000000Z", "2024-05-06"], read.Rows[0].Select(v => (string)v!));
    }

    [Fact(DisplayName = "ORML-291 AC8 SQLite reads a text column with the orm_decimal collation as an exact decimal and one with the JSON validity check as a document, from the stored definition")]
    public async Task The_sqlite_stored_definition_kinds()
    {
        var columns = new[]
        {
            new ScriptColumn("d", "text", false, "COLLATE orm_decimal CHECK (orm_decimal_fits(\"d\", 28, 10))"),
            new ScriptColumn("doc", "text", false, "CHECK (json_valid(\"doc\"))"),
            new ScriptColumn("plain", "text"),
        };
        var data = TableScripts.Data([("d", typeof(string)), ("doc", typeof(string)), ("plain", typeof(string))],
            ["123456789012345678.0123456789", "{\"k\": [1, 2]}", "x"], [null, null, null]);

        var read = await ReadAsync("sqlite", columns, data);

        Assert.Equal([TableValueKind.Decimal, TableValueKind.Json, TableValueKind.Text], read.Schema.Columns.Select(c => c.Kind));
        Assert.Equal(123456789012345678.0123456789m, read.Rows[0][0]);
        Assert.True(Jsonb.SameDocument(Jsonb.Parse("{\"k\": [1, 2]}"), (Jsonb)read.Rows[0][1]!));
        Assert.Equal("x", read.Rows[0][2]);
        Assert.Equal([null, null, null], read.Rows[1]);
    }

    [Fact(DisplayName = "ORML-291 R6 a stored definition SQLite's column reader refuses does not fail the read: the decimal and JSON kinds of that column are unknown and it reads as its declared text; a column the stored text omits does too")]
    public async Task The_split_refusal_falls_back_to_the_declared_type()
    {
        var columns = new[] { new ScriptColumn("id", "integer"), new ScriptColumn("d", "text"), new ScriptColumn("ghost", "text") };
        const string stored = "CREATE TABLE \"t\" (\"id\" integer, \"d\" text COLLATE orm_decimal CHECK)";
        var data = TableScripts.Data([("id", typeof(long)), ("d", typeof(string)), ("ghost", typeof(string))], [1L, "1.50", "g"]);

        var read = await ReadAsync("sqlite", columns, data, stored);

        Assert.Equal([TableValueKind.Int64, TableValueKind.Text, TableValueKind.Text], read.Schema.Columns.Select(c => c.Kind));
        Assert.Equal([1L, "1.50", "g"], read.Rows[0]);
    }

    [Fact(DisplayName = "ORML-291 R6 a table that the schema no longer lists when the columns are planned (dropped by another connection after the existence check) reads its columns as declared")]
    public async Task A_table_that_vanished_from_the_schema()
    {
        var columns = new[] { new ScriptColumn("id", "integer"), new ScriptColumn("d", "text", false, "COLLATE orm_decimal") };
        var answer = TableScripts.Sqlite("t", columns, TableScripts.Data([("id", typeof(long)), ("d", typeof(string))], [1L, "1.50"]));
        var schemaReads = 0;
        Func<string, DataTable?> route = text =>
            text.Contains("\"sqlite_schema\"", StringComparison.Ordinal) && ++schemaReads > 1
                ? TableScripts.Data([("type", typeof(string)), ("name", typeof(string)), ("tbl_name", typeof(string)), ("sql", typeof(string))])
                : answer(text);
        await using var open = await OpenTable.OpenAsync("sqlite", "context", route);

        var read = await open.Context.ReadTableAsync("t");

        Assert.Equal([TableValueKind.Int64, TableValueKind.Text], read.Schema.Columns.Select(c => c.Kind));
        Assert.Equal([1L, "1.50"], read.Rows[0]);
    }

    [Fact(DisplayName = "ORML-291 AC8 a decimal out of the CLR range or not a number, a boolean that is neither 0 nor 1 and a text that is no decimal are UnreadableValue naming the column, naming the exception type of the driver and carrying neither the value nor the driver's exception")]
    public async Task Unreadable_values()
    {
        const string secret = "SECRET-9f3a";
        var onPostgres = await Assert.ThrowsAsync<TableReadException>(() => ReadAsync("postgres",
            [new ScriptColumn("n", "numeric")], TableScripts.Data([("n", typeof(string))], [secret])));
        var onSqliteDecimal = await Assert.ThrowsAsync<TableReadException>(() => ReadAsync("sqlite",
            [new ScriptColumn("d", "text", false, "COLLATE orm_decimal")], TableScripts.Data([("d", typeof(string))], [secret])));
        var onSqliteBoolean = await Assert.ThrowsAsync<TableReadException>(() => ReadAsync("sqlite",
            [new ScriptColumn("flag", "boolean")], TableScripts.Data([("flag", typeof(long))], [2L])));
        var onSqliteInteger = await Assert.ThrowsAsync<TableReadException>(() => ReadAsync("sqlite",
            [new ScriptColumn("n", "integer")], TableScripts.Data([("n", typeof(string))], [secret])));

        foreach (var (error, column) in new[] { (onPostgres, "n"), (onSqliteDecimal, "d"), (onSqliteBoolean, "flag"), (onSqliteInteger, "n") })
        {
            Assert.Equal(TableReadError.UnreadableValue, error.Error);
            Assert.Equal(column, error.Column);
            Assert.Equal("t", error.Table);
            Assert.Null(error.InnerException);
            Assert.Matches(@"\(\w+Exception\)\.$", error.Message);
            Assert.DoesNotContain(secret, error.Message, StringComparison.Ordinal);
            Assert.DoesNotContain(column == "flag" ? "2" : secret, error.Message, StringComparison.Ordinal);
        }
    }
}
