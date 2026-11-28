using Neemle.OrmLite.Tests.Integration.Mapping;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.Embedded;

// A model the generator refuses never produces a schema to run: the build stops on the error before any database.
public sealed class EmbeddedRefusalTests
{
    [Theory(DisplayName = "an embedded declaration the generated code cannot build stops the build with ORMLITE050")]
    [InlineData("public class V { public int A { get; set; } }", "[Embedded(\"\")] public V P { get; set; } = new();")]
    [InlineData("public class V { public int A { get; set; } }", "[Embedded(null!)] public V P { get; set; } = new();")]
    [InlineData("public struct V { public int A { get; set; } }", "[Embedded(\"p\")] public V P { get; set; }")]
    [InlineData("public class V { public int[] A { get; set; } = []; }", "[Embedded(\"p\")] public V P { get; set; } = new();")]
    [InlineData("public class V { public int A { get; set; } }", "[Embedded(\"p\")] public V P { get; private set; } = new();")]
    public void Unbuildable_declarations_stop_the_build(string valueType, string property)
    {
        var run = MappingGenerator.Run(valueType + " [Table(\"t\")] public class T { public Guid Id { get; set; } " + property + " }");

        Assert.Contains("'T.P' cannot be mapped", run.Single("ORMLITE050").GetMessage());
    }

    [Fact(DisplayName = "two embeddings whose leaves meet one column stop the build with ORMLITE051")]
    public void Collisions_stop_the_build()
    {
        var run = MappingGenerator.Run("""
            public class V { public int Zip { get; set; } }
            [Table("t")] public class T
            {
                public Guid Id { get; set; }
                [Embedded("a")] public V Home { get; set; } = new();
                [Embedded("A")] public V Work { get; set; } = new();
            }
            """);

        Assert.Contains("Home.Zip, Work.Zip", run.Single("ORMLITE051").GetMessage());
    }
}
