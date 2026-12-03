using System.Data;

namespace Neemle.OrmLite.Tests.Unit.TableReads;

/// <summary>
/// ORML-291 U8 (AC7): TableRow, TableSchema and TableReadResult as a caller sees them: a value by position and by name (the name
/// compared the way the provider compares it), the pairs in column order, an unknown name, and a ToString that never prints a value.
/// </summary>
public sealed class TableReadRowTests
{
    private static readonly ScriptColumn[] Items = [new("Id", "bigint", true), new("name", "text")];

    private static async Task<TableReadResult> ReadAsync(string engine, ScriptColumn[]? columns = null)
    {
        var shape = columns ?? (engine == "sqlite" ? [new ScriptColumn("Id", "integer", true), new ScriptColumn("name", "text")] : Items);
        var data = TableScripts.Data([("Id", typeof(long)), ("name", typeof(string))], [1L, "SECRET-ann"], [2L, null]);
        await using var open = await OpenTable.OpenAsync(engine, "context", TableScripts.For(engine, "items", shape, data));
        return await open.Context.ReadTableAsync("items");
    }

    [Theory(DisplayName = "ORML-291 AC7 a row answers by position and by name, in column order, with NULL as null, and its pairs are in the order of the columns")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task Position_name_and_pairs(string engine)
    {
        var read = await ReadAsync(engine);
        var row = read.Rows[0];

        Assert.Equal(2, row.Count);
        Assert.Equal(1L, row[0]);
        Assert.Equal("SECRET-ann", row[1]);
        Assert.Equal(1L, row["Id"]);
        Assert.Equal("SECRET-ann", row["name"]);
        Assert.Equal([KeyValuePair.Create<string, object?>("Id", 1L), KeyValuePair.Create<string, object?>("name", "SECRET-ann")], row.Pairs);
        Assert.Equal([1L, "SECRET-ann"], row.ToArray());
        Assert.Equal([2L, null], read.Rows[1].ToArray());
        Assert.Null(read.Rows[1]["name"]);
        Assert.Throws<IndexOutOfRangeException>(() => row[2]);
        Assert.Equal([false, true], read.Schema.Columns.Select(c => c.Nullable));
        Assert.Equal(["Id", "name"], read.Schema.Columns.Select(c => c.Name));
        var plain = ((System.Collections.IEnumerable)row).GetEnumerator();
        Assert.True(plain.MoveNext());
        Assert.Equal(1L, plain.Current);
        Assert.True(plain.MoveNext());
        Assert.Equal("SECRET-ann", plain.Current);
        Assert.False(plain.MoveNext());
        Assert.Same(read.Schema, row.Schema);
        Assert.Same(read.Schema, read.Rows[1].Schema);
        Assert.Equal("items", read.Schema.Table);
    }

    [Theory(DisplayName = "ORML-291 AC7 AC9 the name of a column is compared the way the provider compares it: ASCII case-insensitively on SQLite, exactly on PostgreSQL")]
    [InlineData("sqlite", 0, 1)]
    [InlineData("postgres", -1, -1)]
    public async Task Names_follow_the_provider(string engine, int upperId, int upperName)
    {
        var read = await ReadAsync(engine);

        Assert.Equal(upperId, read.Schema.IndexOf("ID"));
        Assert.Equal(upperName, read.Schema.IndexOf("NAME"));
        Assert.Equal(0, read.Schema.IndexOf("Id"));
        Assert.Equal(1, read.Schema.IndexOf("name"));
        Assert.Equal(-1, read.Schema.IndexOf("nope"));
        Assert.Equal(-1, read.Schema.IndexOf(null!));
        if (engine == "sqlite") Assert.Equal(1L, read.Rows[0]["ID"]);
        else Assert.Throws<KeyNotFoundException>(() => read.Rows[0]["ID"]);
    }

    [Fact(DisplayName = "ORML-291 AC7 an unknown column name is a KeyNotFoundException that names the table and the column and holds no value")]
    public async Task An_unknown_name()
    {
        var row = (await ReadAsync("postgres")).Rows[0];

        var error = Assert.Throws<KeyNotFoundException>(() => row["ghost"]);

        Assert.Equal("the table 'items' has no column 'ghost'.", error.Message);
    }

    [Theory(DisplayName = "ORML-291 AC7 ToString names the table and the number of fields and never prints a value")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task ToString_prints_no_value(string engine)
    {
        var row = (await ReadAsync(engine)).Rows[0];

        Assert.Equal("row of 'items' (2 fields)", row.ToString());
        Assert.DoesNotContain("SECRET", row.ToString(), StringComparison.Ordinal);
    }
}

/// <summary>ORML-291: the name comparer of the SQLite port folds the case of ASCII letters and of nothing else.</summary>
public sealed class TableReadNameComparerTests
{
    [Fact(DisplayName = "ORML-291 AC9 the SQLite name comparer folds ASCII letters only, hashes the folded name, and orders a missing name before any name")]
    public void The_sqlite_comparer()
    {
        var names = new Neemle.OrmLite.Sqlite.SqliteTableReads(Neemle.OrmLite.Sqlite.SqliteProvider.Instance).Names;

        Assert.True(names.Equals("Items", "iTEMS"));
        Assert.False(names.Equals("é", "É"));
        Assert.False(names.Equals("a", "ab"));
        Assert.False(names.Equals(null, "a"));
        Assert.False(names.Equals("a", null));
        Assert.True(names.Equals(null, null));
        Assert.Equal(names.GetHashCode("Items"), names.GetHashCode("iTEMS"));
        Assert.NotEqual(names.GetHashCode("é"), names.GetHashCode("É"));
    }
}
