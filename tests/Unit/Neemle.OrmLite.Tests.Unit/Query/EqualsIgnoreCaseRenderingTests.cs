using System;
using Neemle.OrmLite;
using Xunit;
using Neemle.OrmLite.Postgres;

namespace Neemle.OrmLite.Tests.Unit.Query;

public sealed class EqualsIgnoreCaseRenderingTests
{
    static EqualsIgnoreCaseRenderingTests() =>
        OrmMeta.Register<FixtureWidget>("fixture_widgets", Col, new[] { "id", "name", "rank" });

    [Fact(DisplayName = "Db.EqualsIgnoreCase renders lower(column) = lower(parameter) with no dialect member, for the Postgres and the SQLite dialect alike")]
    public void Renders_lower_on_both_sides()
    {
        var value = "A@Example.test";
        const string expected = "DELETE FROM \"fixture_widgets\" WHERE lower(\"name\") = lower(@p0)";

        Assert.Equal(expected, Detached(PostgresProvider.Instance).Where(w => Db.EqualsIgnoreCase(w.Name, value)).RenderDelete());
        Assert.Equal(expected, Detached(FixtureProvider.Instance).Where(w => Db.EqualsIgnoreCase(w.Name, value)).RenderDelete());
    }

    [Fact(DisplayName = "SANITIZATION PROBE — Db.EqualsIgnoreCase binds its value: a SQL fragment appears nowhere in the statement")]
    public void Never_renders_its_value()
    {
        var hostile = "x\") OR 1=1 --";

        var sql = Detached(PostgresProvider.Instance).Where(w => Db.EqualsIgnoreCase(w.Name, hostile)).RenderDelete();

        Assert.Equal("DELETE FROM \"fixture_widgets\" WHERE lower(\"name\") = lower(@p0)", sql);
        Assert.DoesNotContain("OR 1=1", sql, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "Db.EqualsIgnoreCase refuses a first argument that is not a column of the queried entity")]
    public void Refuses_a_non_column_first_argument()
    {
        var literal = "a@example.test";

        var refusal = Assert.Throws<NotSupportedException>(() =>
            Detached(PostgresProvider.Instance).Where(w => Db.EqualsIgnoreCase(literal, w.Name)).RenderDelete());

        Assert.Contains("Db.EqualsIgnoreCase", refusal.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "Db.EqualsIgnoreCase is a query marker: calling it directly throws")]
    public void Throws_when_executed_directly()
    {
        Assert.Throws<InvalidOperationException>(() => Db.EqualsIgnoreCase("a", "b"));
    }

    private static Query<FixtureWidget> Detached(ISqlProvider provider) =>
        new(TestContext.Of(new NeverUsedDataSource(), provider), _ => throw new NotSupportedException());

    private static string Col(string member) => member switch
    {
        nameof(FixtureWidget.Id) => "id",
        nameof(FixtureWidget.Name) => "name",
        nameof(FixtureWidget.Rank) => "rank",
        _ => throw new ArgumentOutOfRangeException(nameof(member), member, "Unknown FixtureWidget member."),
    };
}
