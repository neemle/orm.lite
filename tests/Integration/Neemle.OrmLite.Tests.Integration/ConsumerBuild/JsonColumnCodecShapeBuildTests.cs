using Neemle.OrmLite.Tests.Integration.ConsumerBuild;

namespace Neemle.OrmLite.Tests.Integration.ConsumerBuild;

// Provenance: ORML-593, section 803 FULL round 1 (the two guards of that round that pass on Neemle.JsonLite 0.1.1).
// ORML-593 (Neemle.JsonLite 0.1.0 to 0.1.1): two behaviours of the bumped dependency that a [JsonColumn]
// consumer meets.
public sealed class JsonColumnCodecShapeBuildTests
{
    private static ConsumerBuild.Result Build(ConsumerBuild.Setup setup, string source)
    {
        Skip.IfNot(ConsumerBuild.Available, ConsumerBuild.PackagesVariable + " is not set");
        return ConsumerBuild.BuildWith(setup, source);
    }

    // A constructor parameter that matches two properties differing only in case: 0.1.0 built (and bound the same
    // member twice), 0.1.1 refuses the build.
    [SkippableFact(DisplayName = "ORML-593 a case-only constructor binding is JSONLITE003 naming both properties")]
    public void A_case_only_constructor_binding_is_refused()
    {
        var result = Build(new ConsumerBuild.Setup("", "JsonLiteNaming=AsDeclared"), """
            public class Cfg
            {
                public string Id { get; set; } = "";

                public string ID { get; set; } = "";

                public Cfg(string id, string ID)
                {
                    Id = id;
                    this.ID = ID;
                }
            }

            [Table("boards")]
            public class Board
            {
                [Key] public Guid Id { get; set; }

                [JsonColumn] public Cfg Value { get; set; } = new("a", "b");
            }
            """);

        result.AssertRefusedByJsonLite("JSONLITE003", "differ only in case");
    }

    // The behaviour pin for the bump: an expanding generic ends with one JSONLITE001 naming the generic definition.
    // Under 0.1.0 the generator never ended and ConsumerBuild's 10 minute timeout threw.
    [SkippableFact(DisplayName = "ORML-593 an expanding generic [JsonColumn] type is JSONLITE001, not a hung build")]
    public void An_expanding_generic_is_refused_by_the_planner()
    {
        var result = Build(new ConsumerBuild.Setup(""), """
            public class Node<T>
            {
                public Node<List<T>> Next { get; set; } = default!;

                public int N { get; set; }
            }

            [Table("boards")]
            public class Board
            {
                [Key] public Guid Id { get; set; }

                [JsonColumn] public Node<int> Root { get; set; } = new();
            }
            """);

        result.AssertRefusedByJsonLite("JSONLITE001", "Consumer.Node");
    }
}
