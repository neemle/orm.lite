using Xunit;

namespace Neemle.OrmLite.Tests.Unit;

public sealed class MaterializedViewGeneratorTests
{
    private const string Body = @"
public class Snapshot
{
    public Guid Id { get; set; }
    public string Label { get; set; } = """";
}";

    [Fact(DisplayName = "the generator describes [View(Materialized = true)] as a materialized view")]
    public void A_materialized_view_is_described_as_one()
    {
        var text = GeneratorRun.Generated("[View(\"snapshot\", Materialized = true)]" + Body);

        Assert.Contains(".MaterializedView()", text, StringComparison.Ordinal);
        Assert.DoesNotContain(".View()", text, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "the generator describes a [View] without the flag, or with it false, as an ordinary view")]
    [InlineData("[View(\"snapshot\")]")]
    [InlineData("[View(\"snapshot\", Materialized = false)]")]
    public void An_ordinary_view_stays_ordinary(string attribute)
    {
        var text = GeneratorRun.Generated(attribute + Body);

        Assert.Contains(".View()", text, StringComparison.Ordinal);
        Assert.DoesNotContain(".MaterializedView()", text, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a [Table] is never materialized")]
    public void A_table_is_not_a_view()
    {
        var text = GeneratorRun.Generated("[Table(\"snapshot\")]" + Body);

        Assert.DoesNotContain(".MaterializedView()", text, StringComparison.Ordinal);
        Assert.DoesNotContain(".View()", text, StringComparison.Ordinal);
        Assert.Contains("EntityDescriptor", text, StringComparison.Ordinal);
    }
}
