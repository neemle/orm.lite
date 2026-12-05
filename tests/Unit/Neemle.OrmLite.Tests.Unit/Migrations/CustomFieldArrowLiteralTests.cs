// Provenance (ORML-363, FULL, round 1): reviewer-authored, placed unchanged except this header.
using System.Reflection;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

/// ORML-441 AC2: the (D -> 'f') form of a custom-field name follows the one literal rule. The existing pins
/// assert only the ->> form; -> is what Number, Boolean, Present and every WriteWhenKind writes.
public sealed class CustomFieldArrowLiteralTests
{
    private static string Render(Node node) => PostgresProvider.Instance.CreateSerializer().Fragment(node);

    private static CustomFieldRead ReadNamed(CustomFieldKind kind, string field)
    {
        var read = new CustomFieldRead(new ColumnRef("d"), "n", kind);
        var backing = typeof(CustomFieldRead).GetField("_field", BindingFlags.Instance | BindingFlags.NonPublic);
        backing!.SetValue(read, field);
        return read;
    }

    [Theory(DisplayName =
        "ORML-441 AC2 the -> form of a custom-field name is an escape string when it holds a backslash")]
    [InlineData(CustomFieldKind.Number)]
    [InlineData(CustomFieldKind.Boolean)]
    [InlineData(CustomFieldKind.Present)]
    public void The_arrow_form_follows_the_rule(CustomFieldKind kind)
    {
        var text = Render(ReadNamed(kind, "a\\b'c"));

        Assert.Contains("(\"d\" -> E'a\\\\b''c')", text);
        Assert.DoesNotContain("-> 'a", text, StringComparison.Ordinal);
    }
}
