namespace Neemle.OrmLite.Tests.Unit.JsonDocuments;

// ORML-429, FULL, round 1: the delegate JsonColumns.Writer<T> returns is public API. A null reaches the throw
// expression, whose message calls value.GetType() on that null.
public sealed class JsonColumnWriterNullTests
{
    private sealed record Prefs(string Theme);

    [Fact(DisplayName = "the writer refuses a null with an ArgumentException, not a NullReferenceException")]
    public void The_writer_refuses_null_as_an_argument_error()
    {
        var writer = JsonColumns.Writer<Prefs>(p => p.Theme);

        var refused = Assert.Throws<ArgumentException>(() => writer(null!));
        Assert.StartsWith(
            "a [JsonColumn] value must be a Prefs, not a null", refused.Message, StringComparison.Ordinal);
        Assert.Equal("value", refused.ParamName);
    }
}
