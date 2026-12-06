using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// ORML-435 (F1) with ORML-353 (D3): the outer identity of an index (table, index name, live column and column list) is
// free text between "|" and ",", so it is written with the backslash, the comma and the bar escaped; a colon is no
// structure there, and a name without those characters keeps the identity, hence the hash, it always had.
public sealed class IndexSetIdentityTests
{
    private static readonly string[] Names = ["a", "b", "a|b", "a,b", "a\\", "\\", ":", "a:b", "b|a,b"];

    private static string Hash(string table, string index, params string[] columns) =>
        OrmSchema.Of("Tok", EntityDescriptor.Of("Gold.T", table, true).Index(index, false, false, columns))
            .IndexSetHash;

    [Fact(DisplayName = "table a|b with index c is not table a with index b|c")]
    public void A_bar_in_a_name_cannot_move_the_boundary()
    {
        Assert.NotEqual(Hash("a|b", "c", "x"), Hash("a", "b|c", "x"));
        Assert.NotEqual(Hash("a", "b,c", "x"), Hash("a", "b", "c,x"));
    }

    [Fact(DisplayName = "the column a,b is not the two columns a and b")]
    public void A_comma_in_a_column_is_not_a_list()
    {
        Assert.NotEqual(Hash("t", "ix", "a,b"), Hash("t", "ix", "a", "b"));
        Assert.NotEqual(Hash("t", "ix", "a\\", "b"), Hash("t", "ix", "a", "\\b"));
    }

    [Fact(DisplayName = "every table, index and column of a cross product of the structural characters is distinct")]
    public void Every_triple_of_names_has_its_own_hash()
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var table in Names)
            foreach (var index in Names)
                foreach (var column in Names)
                    Assert.True(seen.Add(Hash(table, index, column)), $"{table} / {index} / {column}");

        Assert.Equal(Names.Length * Names.Length * Names.Length, seen.Count);
    }

    [Fact(DisplayName = "names without a backslash, comma or bar keep the identity text they had, a colon included")]
    public void Ordinary_names_keep_their_hash()
    {
        Assert.Equal(OrmSchema.StableHash(["t:x|ix:y|plain||c:z"]), Hash("t:x", "ix:y", "c:z"));
        Assert.Equal(OrmSchema.StableHash(["t|ix|plain||a,b"]), Hash("t", "ix", "a", "b"));
        Assert.Equal(OrmSchema.StableHash(["a\\|b|ix|plain||c"]), Hash("a|b", "ix", "c"));
        Assert.Equal(OrmSchema.StableHash(["t|ix|plain||a\\,b"]), Hash("t", "ix", "a,b"));
        Assert.Equal(OrmSchema.StableHash(["t|ix|plain||a\\\\"]), Hash("t", "ix", "a\\"));
    }

    [Fact(DisplayName = "the live column of a live-only index is written escaped")]
    public void The_live_column_is_escaped()
    {
        EntityDescriptor Entity(string live, string index) => EntityDescriptor.Of("Gold.T", "t", true)
            .Property("DeletedAt", live, ColumnType.Timestamp, true, false)
            .Index(index, true, true, "c")
            .SoftDelete("DeletedAt", live, "t");

        Assert.Equal(
            OrmSchema.StableHash(["t|ix|unique|d\\|e|c"]),
            OrmSchema.Of("Tok", Entity("d|e", "ix")).IndexSetHash);
        Assert.NotEqual(
            OrmSchema.Of("Tok", Entity("d|e", "ix")).IndexSetHash,
            OrmSchema.Of("Tok", Entity("d", "e|ix")).IndexSetHash);
    }
}
