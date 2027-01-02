using Neemle.OrmLite.Generator;

namespace Neemle.OrmLite.Tests.Unit.Gaps.GeneratorAccessToIdentifiers;

// ORMLITE016 over the library's own members, for the arguments the build cannot turn into a capability.
public sealed class CapabilityCallTests
{
    [Fact(DisplayName = "only a named column type needs a capability: not a cast number, not a method group")]
    public async Task Only_a_named_column_type_needs_a_capability()
    {
        var source = Body("""
            b.AddColumn("t", "a", ColumnType.Decimal);
            b.AddColumn("t", "b", ColumnType.Json);
            b.AddColumn("t", "c", (ColumnType)99);
            System.Func<string, string, ColumnType, bool, Node?, MigrationBuilder> named = b.AddColumn;
            """);

        var found = await Analyze(source, Capability.ExactDecimal, Capability.JsonDocument);

        Slice.Same(
            [
                Needs(source, "b.AddColumn(\"t\", \"a\", ColumnType.Decimal)", "MigrationBuilder.AddColumn", "ExactDecimal"),
                Needs(source, "b.AddColumn(\"t\", \"b\", ColumnType.Json)", "MigrationBuilder.AddColumn", "JsonDocument"),
            ],
            found);
    }

    [Fact(DisplayName = "only a Number or Boolean key order needs the typed key index: not a cast number, not a method group")]
    public async Task Only_a_named_typed_order_needs_the_typed_key_index()
    {
        var source = Body("""
            _ = IndexTerm.JsonKeyOf("d", "n", JsonValueOrder.Number);
            _ = IndexTerm.JsonKeyOf("d", "f", JsonValueOrder.Boolean);
            _ = IndexTerm.JsonKeyOf("d", "x", (JsonValueOrder)99);
            System.Func<string, string, JsonValueOrder, IndexTerm> named = IndexTerm.JsonKeyOf;
            """);

        var found = await Analyze(source, Capability.TypedJsonKeyIndex);

        Slice.Same(
            [
                Needs(source, "IndexTerm.JsonKeyOf(\"d\", \"n\", JsonValueOrder.Number)", "IndexTerm.JsonKeyOf", "TypedJsonKeyIndex"),
                Needs(source, "IndexTerm.JsonKeyOf(\"d\", \"f\", JsonValueOrder.Boolean)", "IndexTerm.JsonKeyOf", "TypedJsonKeyIndex"),
            ],
            found);
    }

    private static string Body(string statements) =>
        Slice.Usings + "public static class Use { public static void Run(MigrationBuilder b) {\n" + statements + "\n} }";

    private static Task<IReadOnlyList<string>> Analyze(string source, params Capability[] refused) => Slice.Analyze(
        new CapabilityAnalyzer(), Slice.Compilation(source), [Slice.Manifest("review", refused)],
        [("OrmLiteProviders", "review")]);

    private static string Needs(string source, string call, string member, string capability) => Slice.Error(
        Slice.At(source, "", call), "ORMLITE016",
        "'" + member + "' needs the " + capability + " capability; provider 'review' does not support it. Use another "
        + "member or take 'review' out of OrmLiteProviders.");
}
