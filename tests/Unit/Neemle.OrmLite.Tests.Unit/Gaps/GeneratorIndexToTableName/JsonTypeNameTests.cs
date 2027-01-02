namespace Neemle.OrmLite.Tests.Unit.Gaps.GeneratorIndexToTableName;

// ORML-341 slice 4: how the codec calls of a [JsonColumn] property name its type.
public sealed class JsonTypeNameTests
{
    private const string Types = "public class Outer { public class StockLevel { public int Count { get; set; } } }\n";

    private static string Source(string type) => IndexRun.Usings + Types
        + "[Table(\"work_item\")] public class WorkItem { public Guid Id { get; set; } "
        + "[JsonColumn] public " + type + "? StockPayload { get; set; } }";

    private static string Writer(string type) => "JsonColumn (\"StockPayload\", "
        + "global::Neemle.OrmLite.JsonColumns.Writer<" + type + ">(global::Neemle.JsonLite.JsonCodec.Write<" + type
        + ">))";

    private static void Named(IndexOutcome run, string type)
    {
        run.Reports();
        IndexRun.InOrder([IndexRun.Flat(Writer(type))], run.Calls("JsonColumn").Select(IndexRun.Flat));
    }

    [Theory]
    [InlineData("int[]", "int[]")]
    [InlineData("int[,]", "int[,]")]
    [InlineData("List<string>", "global::System.Collections.Generic.List<string>")]
    [InlineData("List<object>", "global::System.Collections.Generic.List<object>")]
    [InlineData("List<int?>", "global::System.Collections.Generic.List<int?>")]
    [InlineData("List<DateTime>", "global::System.Collections.Generic.List<System.DateTime>")]
    [InlineData("List<Outer.StockLevel>",
        "global::System.Collections.Generic.List<global::Fixture.Outer.StockLevel>")]
    [InlineData("Dictionary<string, Outer.StockLevel[]>",
        "global::System.Collections.Generic.Dictionary<string, global::Fixture.Outer.StockLevel[]>")]
    [InlineData("List<dynamic>", "global::System.Collections.Generic.List<dynamic>")]
    public void A_column_type_is_spelled_in_full(string declared, string spelled) =>
        Named(IndexRun.Generate(Source(declared)), spelled);

    [Fact]
    public void A_type_of_the_global_namespace_is_spelled_from_the_root()
    {
        var compilation = IndexRun.Compilation(
            [("Loose.cs", "public class LooseStock { public int Count { get; set; } }"),
                (IndexRun.Shop, Source("LooseStock"))]);

        Named(IndexRun.Generate(compilation), "global::LooseStock");
    }
}
