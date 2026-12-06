using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// ORML-353 (D3) and ORML-435 (F1): two different index declarations never share an identity text. The shape of an index
// (its terms and its filter) and the outer identity of an index set (table, index, live column and columns) are checked
// over a cross product of the values and the characters that carry the structure.
public sealed class IndexIdentityInjectivityTests
{
    private static readonly string[] Columns = ["status", "c", "d", "a:b", "a,b", "a|b", "a\\", "c:IsNull and d"];

    private static readonly object[] Values =
    [
        "", "a", "True", "true", "1", "a and status Equal b", "5:abcde", ":", ",", "|", "\\", "\\:", "s:1:a",
        0L, 1L, -1L, 5L, long.MaxValue, true, false,
    ];

    private static readonly IndexFilterOp[] Operators = [IndexFilterOp.Equal, IndexFilterOp.Less];

    private static List<IndexCondition> Conditions()
    {
        var all = new List<IndexCondition>();
        foreach (var column in Columns)
        {
            all.Add(IndexCondition.Null(column));
            all.Add(IndexCondition.NotNull(column));
            foreach (var op in Operators)
                foreach (var value in Values) all.Add(new IndexCondition(column, op, value));
        }
        return all;
    }

    private static string Shape(IndexTerm term, params IndexCondition[] filter) =>
        new IndexDescriptor("ix", false, false, [term], filter).Shape;

    [Fact(DisplayName = "every condition of the cross product of columns, operators and values has its own identity")]
    public void Every_condition_has_its_own_identity()
    {
        var all = Conditions();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var condition in all) Assert.True(seen.Add(condition.Identity), condition.Identity);

        Assert.Equal(Columns.Length * (2 + Operators.Length * Values.Length), seen.Count);
    }

    [Fact(DisplayName = "no list of one or two conditions has the shape of another list, whatever the values hold")]
    public void No_condition_list_forges_another()
    {
        var all = Conditions();
        var term = IndexTerm.Asc("email");
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var first in all)
        {
            Assert.True(seen.Add(Shape(term, first)), first.Identity);
            foreach (var second in all)
                Assert.True(seen.Add(Shape(term, first, second)), first.Identity + " + " + second.Identity);
        }

        Assert.Equal(all.Count + all.Count * all.Count, seen.Count);
    }

    [Fact(DisplayName = "a value that spells two conditions is not two conditions, and the other way round")]
    public void A_value_cannot_spell_a_condition_list()
    {
        var one = Shape("email", IndexCondition.Of("status", IndexFilterOp.Equal, "a and status Equal b"));
        var two = Shape(
            "email",
            IndexCondition.Of("status", IndexFilterOp.Equal, "a"),
            IndexCondition.Of("status", IndexFilterOp.Equal, "b"));
        var spelled = Shape(
            "email", IndexCondition.Of("status", IndexFilterOp.Equal, "a:Equal:s:1:a and status:Equal:s:1:b"));

        Assert.NotEqual(one, two);
        Assert.NotEqual(spelled, two);
        Assert.NotEqual(
            Shape("email", IndexCondition.Of("c", IndexFilterOp.Equal, "5:abcde")),
            Shape("email", IndexCondition.Of("c", IndexFilterOp.Equal, "5:abcd"), IndexCondition.Null("e")));
    }

    [Fact(DisplayName = "a collation, column or filter value cannot forge another part of the shape")]
    public void Terms_and_filters_do_not_forge_each_other()
    {
        string[] collations =
        [
            "x", "x|c:Equal:s:1:1", "x|c:Equal:s:1:", "x|c Equal 1", ":", ",", "|", "\\", "x:plain:asc:Unspecified:",
        ];
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var count = 0;

        foreach (var collation in collations)
        {
            var term = IndexTerm.Asc("doc").Collate(collation);
            Assert.True(seen.Add(Shape(term)), collation);
            count++;
            foreach (var condition in Conditions())
            {
                Assert.True(seen.Add(Shape(term, condition)), collation + " / " + condition.Identity);
                count++;
            }
        }

        Assert.Equal(count, seen.Count);
    }

    [Fact(DisplayName = "a term writes the backslash, the colon, the comma and the bar of its free text escaped")]
    public void A_term_escapes_the_four_structural_characters()
    {
        Assert.Equal("a\\|b:plain:asc:Unspecified:c\\|d", IndexTerm.Asc("a|b").Collate("c|d").Identity);
        Assert.Equal("a\\,b:plain:asc:Unspecified:c\\:d", IndexTerm.Asc("a,b").Collate("c:d").Identity);
        Assert.Equal("a\\\\:plain:asc:Unspecified:", IndexTerm.Asc("a\\").Identity);
        Assert.Equal("a:plain:asc:Unspecified::json:Text:3:k\\|\\:", IndexTerm.JsonKeyOf("a", "k|:").Identity);
    }
}
