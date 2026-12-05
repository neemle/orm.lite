using Neemle.OrmLite.Sql;

namespace Neemle.OrmLite.Tests.Unit.SqlText;

// ORML-367 (FULL round 1): the writer's refusal said "which no SQL text literal can carry" about a NAME too. The defect
// text names what was refused: a name says name, a string literal says string literal.
public sealed class SqlWriterDefectWordingTests
{
    [Theory(DisplayName = "the refusal of a name says name, never text literal")]
    [InlineData(0)]
    [InlineData(0xD800)]
    public void A_name_refusal_speaks_of_a_name(int unit)
    {
        var error = Assert.Throws<ArgumentException>(() => new SqlWriter().Ident("a" + (char)unit + "b"));

        Assert.DoesNotContain("text literal", error.Message, StringComparison.Ordinal);
        Assert.Contains("SQL name", error.Message, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "the refusal of a string literal says string literal")]
    [InlineData(0)]
    [InlineData(0xD800)]
    public void A_literal_refusal_speaks_of_a_string_literal(int unit)
    {
        var error = Assert.Throws<ArgumentException>(() => new SqlWriter().Str("a" + (char)unit + "b"));

        Assert.DoesNotContain("text literal", error.Message, StringComparison.Ordinal);
        Assert.Contains("SQL string literal", error.Message, StringComparison.Ordinal);
    }
}
