// Provenance (ORML-367, FULL, round 1): reviewer-authored, placed unchanged except this header.
using Neemle.OrmLite.Sql;

namespace Neemle.OrmLite.Tests.Unit.SqlText;

// NameRules.Text refuses a defect without repeating the text; SqlWriter.Whole repeats around a name's defect a window
// of up to 61 characters, but for a string literal it gives the code point and the index only, because the literal is
// caller data (a value, possibly a secret), not a name.
public sealed class SqlWriterLiteralValueNotEchoedTests
{
    [Fact(DisplayName = "the refusal of a literal names the position without echoing the value around it")]
    public void A_refused_literal_value_is_not_echoed()
    {
        var error = Assert.Throws<ArgumentException>(() => new SqlWriter().Str("hunter2\0hunter3"));

        Assert.Contains("U+0000 at index 7", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("hunter2", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("hunter3", error.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the refusal of a literal with a lone surrogate names the position without echoing the value")]
    public void A_refused_literal_with_a_lone_surrogate_is_not_echoed()
    {
        var error = Assert.Throws<ArgumentException>(() => new SqlWriter().Str("hunter2\uD800hunter3"));

        Assert.Contains("U+D800 at index 7", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("hunter2", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("hunter3", error.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a name keeps its window: the position alone would not say which name was meant")]
    public void A_refused_name_still_shows_its_window()
    {
        var error = Assert.Throws<ArgumentException>(() => new SqlWriter().Ident("docs\0list"));

        Assert.Contains("near \"docs<U+0000>list\"", error.Message, StringComparison.Ordinal);
    }
}
