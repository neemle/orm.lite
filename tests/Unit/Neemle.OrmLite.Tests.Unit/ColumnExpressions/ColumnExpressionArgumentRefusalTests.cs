namespace Neemle.OrmLite.Tests.Unit.ColumnExpressions;

// ORML-280 AC3 I4 on the Integration tier (each tier is meant to exercise the changed lines on its own, so the matrix is written again here; coverage was not measured, deferred to ORML-352): every refusal of the builders, at the call, by the name of the argument and its
// position. A refusal builds no node (the call throws before a term or a predicate exists).
public sealed class ColumnExpressionArgumentRefusalTests
{
    private static readonly ColumnValue A = ColumnValue.Column("a");
    private static readonly ColumnValue Nothing = ColumnValue.NullLiteral();
    private static readonly ColumnPredicate P = ColumnPredicate.IsNull(A);

    // Named, not passed: a lone surrogate does not survive the serialization of test data.
    private static string Bad(string kind) => kind switch
    {
        "empty" => "",
        "space" => " ",
        "whitespace" => "\t\n",
        "nul inside" => "a\0b",
        "nul" => "\0",
        "high inside" => "a\uD83Db",
        "low" => "\uDE00",
        "high at the end" => "\uD83D",
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    public static TheoryData<string> Names() => ["empty", "space", "whitespace", "nul inside", "nul", "high inside", "low", "high at the end"];

    private static ArgumentException Refused(Action call, string parameter)
    {
        var refusal = Assert.ThrowsAny<ArgumentException>(call);
        Assert.Equal(parameter, refusal.ParamName);
        return refusal;
    }

    [Fact(DisplayName = "ORML-280 AC3 a null name is refused as a null argument naming it")]
    public void A_null_name()
    {
        Assert.IsType<ArgumentNullException>(Refused(() => ColumnValue.Column(null!), "name"));
        Assert.IsType<ArgumentNullException>(Refused(() => ColumnValue.JsonKeyValue(null!, new JsonKey("k")), "column"));
    }

    [Theory(DisplayName = "ORML-280 AC3 a name that is blank, or holds a NUL character or half of a surrogate pair, is refused by the argument's name")]
    [MemberData(nameof(Names))]
    public void An_invalid_name(string kind)
    {
        var name = Bad(kind);
        Refused(() => ColumnValue.Column(name), "name");
        Refused(() => ColumnValue.JsonKeyValue(name, new JsonKey("k")), "column");
    }

    [Theory(DisplayName = "ORML-280 AC3 a text with a NUL character or half of a surrogate pair is refused, and the refusal says what it holds")]
    [InlineData("nul inside", "NUL")]
    [InlineData("high inside", "surrogate")]
    [InlineData("low", "surrogate")]
    public void An_invalid_text(string kind, string defect)
    {
        var text = Bad(kind);
        var refusal = Refused(() => ColumnValue.Text(text), "value");

        Assert.Contains(defect, refusal.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "ORML-280 AC3 a null text is refused as a null argument that points at NullLiteral; text that is empty or blank is a text")]
    public void A_null_text()
    {
        var refusal = Assert.IsType<ArgumentNullException>(Refused(() => ColumnValue.Text(null!), "value"));

        Assert.Contains("NullLiteral", refusal.Message, StringComparison.Ordinal);
        Assert.Equal(ColumnValue.Text(""), ColumnValue.Text(""));
        ColumnValue.Text(" ");
    }

    [Fact(DisplayName = "ORML-280 AC3 a JSON key that was never constructed, or that holds a NUL or half a surrogate, or an undefined order, is refused by the argument's name")]
    public void An_invalid_json_key()
    {
        Refused(() => ColumnValue.JsonKeyValue("doc", default), "key");
        Refused(() => ColumnValue.JsonKeyValue("doc", new JsonKey("a\0b")), "key");
        Refused(() => ColumnValue.JsonKeyValue("doc", new JsonKey("a\uD83Db")), "key");
        Refused(() => ColumnValue.JsonKeyValue("doc", new JsonKey("k"), (JsonValueOrder)99), "order");
        Refused(() => ColumnValue.JsonKeyValue("doc", new JsonKey("k"), (JsonValueOrder)(-1)), "order");
    }

    [Fact(DisplayName = "ORML-280 AC3 Lower and Length refuse a null term")]
    public void A_null_function_argument()
    {
        Assert.IsType<ArgumentNullException>(Refused(() => ColumnValue.Lower(null!), "value"));
        Assert.IsType<ArgumentNullException>(Refused(() => ColumnValue.Length(null!), "value"));
    }

    [Fact(DisplayName = "ORML-280 AC3 Coalesce refuses a null list, fewer than two terms and a null term by its position")]
    public void Coalesce_refusals()
    {
        Assert.IsType<ArgumentNullException>(Refused(() => ColumnValue.Coalesce(null!), "terms"));
        Refused(() => ColumnValue.Coalesce(), "terms");
        Refused(() => ColumnValue.Coalesce(A), "terms");
        Assert.IsType<ArgumentNullException>(Refused(() => ColumnValue.Coalesce(A, null!), "terms[1]"));
        Assert.IsType<ArgumentNullException>(Refused(() => ColumnValue.Coalesce(null!, A, A), "terms[0]"));
    }

    public static TheoryData<string, Func<ColumnValue, ColumnValue, ColumnPredicate>> Comparisons() => new()
    {
        { "Equal", ColumnPredicate.Equal },
        { "NotEqual", ColumnPredicate.NotEqual },
        { "Less", ColumnPredicate.Less },
        { "LessOrEqual", ColumnPredicate.LessOrEqual },
        { "Greater", ColumnPredicate.Greater },
        { "GreaterOrEqual", ColumnPredicate.GreaterOrEqual },
    };

    [Theory(DisplayName = "ORML-280 AC3 a comparison refuses a null side by its name, and the null literal on either side with the way to test for it")]
    [MemberData(nameof(Comparisons))]
    public void Comparison_refusals(string name, Func<ColumnValue, ColumnValue, ColumnPredicate> compare)
    {
        Assert.IsType<ArgumentNullException>(Refused(() => compare(null!, A), "left"));
        Assert.IsType<ArgumentNullException>(Refused(() => compare(A, null!), "right"));
        var left = Refused(() => compare(Nothing, A), "left");
        var right = Refused(() => compare(A, Nothing), "right");

        Assert.IsType<ArgumentException>(left);
        Assert.Contains("IsNull", left.Message, StringComparison.Ordinal);
        Assert.Contains("IsNotNull", right.Message, StringComparison.Ordinal);
        Assert.True(name.Length > 0);
    }

    [Fact(DisplayName = "ORML-280 AC3 IsNull and IsNotNull refuse a null term")]
    public void Null_tests_refuse_null()
    {
        Assert.IsType<ArgumentNullException>(Refused(() => ColumnPredicate.IsNull(null!), "value"));
        Assert.IsType<ArgumentNullException>(Refused(() => ColumnPredicate.IsNotNull(null!), "value"));
    }

    [Fact(DisplayName = "ORML-280 AC3 In refuses a null term or the null literal as a term, a null or empty list, a null item and the null literal by its position")]
    public void In_refusals()
    {
        Assert.IsType<ArgumentNullException>(Refused(() => ColumnPredicate.In(null!, A), "value"));
        Assert.Contains("IsNull", Refused(() => ColumnPredicate.In(Nothing, A), "value").Message, StringComparison.Ordinal);
        Assert.IsType<ArgumentNullException>(Refused(() => ColumnPredicate.In(A, null!), "items"));
        Assert.IsType<ArgumentException>(Refused(() => ColumnPredicate.In(A), "items"));
        Assert.IsType<ArgumentNullException>(Refused(() => ColumnPredicate.In(A, A, null!), "items[1]"));
        var literal = Refused(() => ColumnPredicate.In(A, Nothing), "items[0]");
        Assert.Contains("IsNull", literal.Message, StringComparison.Ordinal);
        Refused(() => ColumnPredicate.In(A, A, A, Nothing), "items[2]");
    }

    [Fact(DisplayName = "ORML-280 AC3 And and Or refuse a null or empty list and a null operand by its position, and Not and the operators a null operand")]
    public void Combination_refusals()
    {
        Assert.IsType<ArgumentNullException>(Refused(() => ColumnPredicate.And(null!), "operands"));
        Assert.IsType<ArgumentNullException>(Refused(() => ColumnPredicate.Or(null!), "operands"));
        Assert.IsType<ArgumentException>(Refused(() => ColumnPredicate.And(), "operands"));
        Assert.IsType<ArgumentException>(Refused(() => ColumnPredicate.Or(), "operands"));
        Assert.IsType<ArgumentNullException>(Refused(() => ColumnPredicate.And(P, null!), "operands[1]"));
        Assert.IsType<ArgumentNullException>(Refused(() => ColumnPredicate.Or(null!, P, P), "operands[0]"));
        Assert.IsType<ArgumentNullException>(Refused(() => ColumnPredicate.Not(null!), "operand"));
        Assert.IsType<ArgumentNullException>(Refused(() => _ = null! & P, "operands[0]"));
        Assert.IsType<ArgumentNullException>(Refused(() => _ = P | null!, "operands[1]"));
        Assert.IsType<ArgumentNullException>(Refused(() => _ = !(ColumnPredicate)null!, "operand"));
    }

    [Fact(DisplayName = "ORML-280 AC3 the null literal stays a term of IsNull, IsNotNull and the functions: only a comparison and a list refuse it")]
    public void The_null_literal_is_allowed_where_it_means_something()
    {
        ColumnPredicate.IsNull(Nothing);
        ColumnPredicate.IsNotNull(Nothing);
        ColumnValue.Coalesce(Nothing, A);
        ColumnValue.Lower(Nothing);
        ColumnValue.Length(Nothing);
    }
}
