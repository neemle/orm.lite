using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// ORML-412 S5 on the Unit tier (no engine runs): the PostgreSQL operator class switch names both classes and has
// no default arm, so a class the serializer does not know is refused by value instead of written as trigram.
public sealed class InvertedOperatorClassArmTests
{
    private static string Serialize(IndexMethod method)
    {
        var node = new CreateIndex("ix", "t", NodeList.Of([new ColumnRef("doc")])) { Method = method };
        return PostgresProvider.Instance.CreateSerializer().Serialize(node).Text;
    }

    // IndexMethod.Inverted refuses an undefined class, and the property is init-only and private: the one way to hold
    // an undefined value, as a hand-built node or a later enum member would, is reflection on a boxed copy.
    private static IndexMethod Undefined(int value)
    {
        object boxed = default(IndexMethod);
        typeof(IndexMethod).GetProperty(nameof(IndexMethod.OperatorClass))!
            .SetValue(boxed, (InvertedOperatorClass?)(InvertedOperatorClass)value);
        return (IndexMethod)boxed;
    }

    [Fact(DisplayName = "S5 AC2 TrigramText is written as gin_trgm_ops and JsonPathContainment as jsonb_path_ops")]
    public void Both_classes_are_written_by_name()
    {
        Assert.Equal(
            "CREATE INDEX IF NOT EXISTS \"ix\" ON \"t\" USING gin (\"doc\" gin_trgm_ops)",
            Serialize(IndexMethod.Inverted(InvertedOperatorClass.TrigramText)));
        Assert.Equal(
            "CREATE INDEX IF NOT EXISTS \"ix\" ON \"t\" USING gin (\"doc\" jsonb_path_ops)",
            Serialize(IndexMethod.Inverted(InvertedOperatorClass.JsonPathContainment)));
    }

    [Theory(DisplayName = "S5 AC1 an undefined operator class is a NotSupportedException that names the value")]
    [InlineData(999)]
    [InlineData(2)]
    [InlineData(-1)]
    public void An_unknown_class_is_refused_by_value(int value)
    {
        var error = Assert.Throws<NotSupportedException>(() => Serialize(Undefined(value)));

        var spelled = value.ToString(System.Globalization.CultureInfo.InvariantCulture);
        Assert.Contains(spelled, error.Message, StringComparison.Ordinal);
        Assert.Contains("operator class", error.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "S5 AC2 the roster of defined classes is the two the switch names, so a new one needs an arm")]
    public void The_roster_is_the_two_named_classes()
    {
        Assert.Equal(
            [InvertedOperatorClass.JsonPathContainment, InvertedOperatorClass.TrigramText],
            Enum.GetValues<InvertedOperatorClass>().Order());
    }
}
