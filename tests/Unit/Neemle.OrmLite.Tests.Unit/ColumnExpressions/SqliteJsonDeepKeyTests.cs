using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.ColumnExpressions;

// ORML-523: a read of a key at the top of a document is not refused because an unrelated member nests deeper than the 1000
// levels the whole-document reads (normalise, concatenate, remove) keep. The deep member itself is still refused where it would
// have to be built.
public sealed class SqliteJsonDeepKeyTests
{
    private static string Deep(int depth) => new string('[', depth) + new string(']', depth);

    private static string Document(int depth, string members = "\"k\": 7") => "{" + members + ", \"deep\": " + Deep(depth) + "}";

    [Theory(DisplayName = "ORML-523 AC3 a shallow key reads beside a member nested over 1000 deep")]
    [InlineData(999)]
    [InlineData(1000)]
    [InlineData(1100)]
    [InlineData(4_999)]
    public void A_shallow_key_reads_beside_a_deep_member(int depth)
    {
        var document = Document(depth);
        Assert.Equal("7", SqliteJsonFunctions.ExtractText(document, "k"));
        Assert.Equal(1L, SqliteJsonFunctions.KeyExists(document, "k"));
        Assert.Equal(1L, SqliteJsonFunctions.KeyExists(document, "deep"));
        Assert.Equal(0L, SqliteJsonFunctions.KeyExists(document, "other"));
        Assert.Null(SqliteJsonFunctions.ExtractText(document, "other"));
        Assert.Equal(7d, SqliteJsonFunctions.FieldValue(document, "k", SqliteJsonFunctions.KindNumber));
        Assert.Null(SqliteJsonFunctions.FieldValue(document, "k", SqliteJsonFunctions.KindText));
        Assert.Equal(1L, SqliteJsonFunctions.FieldValue(document, "deep", SqliteJsonFunctions.KindPresent));
        Assert.Null(SqliteJsonFunctions.FieldValue(document, "deep", SqliteJsonFunctions.KindText));
        Assert.Null(SqliteJsonFunctions.ArrayContains(document, "other", "x"));
    }

    [Fact(DisplayName = "ORML-523 AC3 an array of strings reads beside a deep member and the deep member itself is refused")]
    public void A_shallow_array_reads_and_the_deep_member_is_refused()
    {
        var document = "{\"tags\": [\"a\", \"b\"], \"deep\": " + Deep(1500) + "}";
        Assert.Equal(1L, SqliteJsonFunctions.ArrayContains(document, "tags", "b"));
        Assert.Equal(0L, SqliteJsonFunctions.ArrayContains(document, "tags", "c"));
        Assert.Throws<FormatException>(() => SqliteJsonFunctions.ExtractText(document, "deep"));
        Assert.Throws<FormatException>(() => SqliteJsonFunctions.ArrayContains(document, "deep", "x"));
    }

    [Fact(DisplayName = "ORML-523 AC3 a document of more than 1000 levels is still refused by the whole-document reads")]
    public void A_deep_document_is_refused_by_the_whole_document_reads()
    {
        var document = Document(1100);
        Assert.Throws<FormatException>(() => SqliteJsonFunctions.NormalizeText(document));
        Assert.Throws<FormatException>(() => SqliteJsonFunctions.RemoveKey(document, "k"));
    }

    [Fact(DisplayName = "ORML-523 AC3 a key read still refuses a bad document wherever the fault is")]
    public void A_key_read_refuses_what_the_whole_read_refuses()
    {
        Assert.Throws<FormatException>(() => SqliteJsonFunctions.ExtractText("{\"k\": 7, \"deep\": " + Deep(1100) + ", ", "k"));
        Assert.Throws<FormatException>(() => SqliteJsonFunctions.ExtractText("{\"k\": 7, \"deep\": [" + Deep(1100) + ", 1e999999999999]}", "k"));
        Assert.Throws<FormatException>(() => SqliteJsonFunctions.ExtractText("{\"k\": 7, \"d\": [" + Deep(1100) + ", \"\\u0000\"]}", "k"));
        Assert.Throws<FormatException>(() => SqliteJsonFunctions.ExtractText("{\"k\": 7, \"d\": 1e999999999999}", "k"));
        Assert.Throws<FormatException>(() => SqliteJsonFunctions.KeyExists("{\"k\": 7, \"\\u0000\": 1}", "k"));
    }

    [Fact(DisplayName = "ORML-523 AC3 the last duplicate key wins and a root array or string reads as before")]
    public void Duplicates_and_other_roots_read_as_before()
    {
        Assert.Equal("2", SqliteJsonFunctions.ExtractText("{\"k\": 1, \"k\": 2}", "k"));
        Assert.Equal(1L, SqliteJsonFunctions.KeyExists("[\"k\", 1]", "k"));
        Assert.Equal(0L, SqliteJsonFunctions.KeyExists("[1, " + Deep(1100) + "]", "k"));
        Assert.Equal(1L, SqliteJsonFunctions.KeyExists("\"k\"", "k"));
        Assert.Equal(0L, SqliteJsonFunctions.KeyExists("3", "k"));
        Assert.Null(SqliteJsonFunctions.ExtractText("[1]", "k"));
    }

    [Fact(DisplayName = "ORML-523 a document just under the depth cap reads a shallow key in a bounded time and one over it is refused")]
    public void The_depth_cap_bounds_the_cost_of_a_key_read()
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        Assert.Equal("7", SqliteJsonFunctions.ExtractText(Document(4_999), "k"));
        watch.Stop();
        Assert.True(watch.ElapsedMilliseconds < 1000, $"read after {watch.ElapsedMilliseconds} ms");
        watch.Restart();
        Assert.Throws<FormatException>(() => SqliteJsonFunctions.ExtractText(Document(100_000), "k"));
        watch.Stop();
        Assert.True(watch.ElapsedMilliseconds < 1000, $"refused after {watch.ElapsedMilliseconds} ms");
    }
}
