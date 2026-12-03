using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Tests.Integration.DataOps;

namespace Neemle.OrmLite.Tests.Integration.TableReads;

// ORML-291 AC7 on a real engine: a row read from a real table answers by position and by name, in the catalogue's spelling, with
// the provider's name comparer, and prints no value.
public sealed class TableReadRowTests
{
    [SkippableTheory(DisplayName = "ORML-291 AC7 a row of a real table answers by position and name, lists its pairs and enumerates in column order, and never prints a value")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task A_row_of_a_real_table(string engine)
    {
        await using var db = await DataOpDb.OpenAsync(engine);
        await db.ApplyAsync(b => b
            .CreateTable("tr_row", t => t.Column("Id", ColumnType.Int64, false, true).Column("note", ColumnType.Text))
            .InsertData("tr_row", ["Id", "note"], [1L, "SECRET-note"], [2L, null]));

        var read = await db.Db.ReadTableAsync("tr_row", new TableReadOptions { OrderBy = [new TableOrder("Id")] });

        var row = read.Rows[0];
        Assert.Equal(2, row.Count);
        Assert.Equal([1L, "SECRET-note"], row.ToArray());
        Assert.Equal(1L, row[0]);
        Assert.Equal("SECRET-note", row["note"]);
        Assert.Equal([KeyValuePair.Create<string, object?>("Id", 1L), KeyValuePair.Create<string, object?>("note", "SECRET-note")], row.Pairs);
        var plain = ((System.Collections.IEnumerable)row).GetEnumerator();
        Assert.True(plain.MoveNext());
        Assert.Equal(1L, plain.Current);
        Assert.Equal("row of 'tr_row' (2 fields)", row.ToString());
        Assert.Null(read.Rows[1]["note"]);
        Assert.Same(read.Schema, row.Schema);
        Assert.Equal(["Id", "note"], read.Schema.Columns.Select(c => c.Name));
        Assert.Equal(engine == "sqlite" ? 0 : -1, read.Schema.IndexOf("ID"));
        Assert.Equal(-1, read.Schema.IndexOf(null!));
        Assert.Equal(1, read.Schema.IndexOf("note"));
        Assert.Throws<KeyNotFoundException>(() => row["ghost"]);
    }
}
