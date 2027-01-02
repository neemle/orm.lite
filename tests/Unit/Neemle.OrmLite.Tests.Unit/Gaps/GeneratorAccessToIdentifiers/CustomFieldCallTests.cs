using Neemle.OrmLite.Generator;

namespace Neemle.OrmLite.Tests.Unit.Gaps.GeneratorAccessToIdentifiers;

// ORMLITE059 names the custom field calls only: other generic calls with the same unsupported type are left alone.
public sealed class CustomFieldCallTests
{
    [Fact(DisplayName = "only the bag's members and SetCustomField of a query take a custom field type")]
    public async Task Other_generic_calls_are_left_alone()
    {
        const string source = Slice.Usings + """
            public sealed class Doc { public System.Guid Id { get; set; } public CustomFields Fields { get; set; } = new(); }
            public sealed class Box
            {
                public T Get<T>() => default!;
                public void SetCustomField<T>() { }
            }
            public static class Use
            {
                public static void Run(Query<Doc> q, CustomFields bag, Box box)
                {
                    _ = bag.Get<float>("a");
                    q.SetCustomField<float>(d => d.Fields, "b", 1f);
                    _ = IndexTerm.LowerOf("name");
                    _ = q.AsView<Doc>(c => { });
                    _ = box.Get<float>();
                    box.SetCustomField<float>();
                }
            }
            """;

        var found = await Slice.Analyze(new CustomFieldsAnalyzer(), Slice.Compilation(source));

        Slice.Same(
            [
                Unsupported(source, "bag.Get<float>(\"a\")", "CustomFields.Get"),
                Unsupported(source, "q.SetCustomField<float>(d => d.Fields, \"b\", 1f)", "Query.SetCustomField"),
            ],
            found);
    }

    [Fact(DisplayName = "a generic member of a lookalike bag or query that is no field member is left alone")]
    public async Task Another_member_of_a_lookalike_is_left_alone()
    {
        const string source = """
            namespace Neemle.OrmLite
            {
                public class CustomFields { public void Merge<T>() { } }
                public class Query<T> { public void Where<TOther>() { } }
            }
            public static class Use
            {
                public static void Run(Neemle.OrmLite.CustomFields bag, Neemle.OrmLite.Query<int> q)
                {
                    bag.Merge<float>();
                    q.Where<float>();
                }
            }
            """;

        var found = await Slice.Analyze(
            new CustomFieldsAnalyzer(), Slice.Compilation(source, Slice.WithoutTheLibrary));

        Slice.Same([], found);
    }

    private static string Unsupported(string source, string call, string member) => Slice.Error(
        Slice.At(source, "", call), "ORMLITE059",
        "'" + member + "' is called with the type 'float', which is not a custom field value type. A custom field holds "
        + "a string, bool, int, long, decimal, double, Guid, DateOnly, DateTimeOffset, IReadOnlyList<string> or "
        + "JsonLiteValue (no nullable value type; type a list as IReadOnlyList<string>, for example "
        + "Set<IReadOnlyList<string>>).");
}
