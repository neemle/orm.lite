using Xunit;
using static Neemle.OrmLite.Tests.GlobalNamespaceSources;
using static Neemle.OrmLite.Tests.MigrationReversibility.MigrationGeneratorRun;

namespace Neemle.OrmLite.Tests.Unit.Generated;

[Collection(ProcessStateCollection.Name)]
[ForgetsFixtureMigrations]
public sealed class GlobalNamespaceEntityRenderingTests
{
    private const string NamespacedEntity = @"
namespace Inner
{
    [Table(""sheds"")]
    public class Shed
    {
        [Key] public Guid Id { get; set; }
        public string Label { get; set; } = """";
    }
}
";

    [Fact(DisplayName = "an entity in the global namespace generates without a diagnostic and the generated code compiles against it")]
    public void A_global_namespace_entity_generates_and_compiles()
    {
        var (diagnostics, generated, output) = RunWhole(Usings + GlobalEntities);

        Assert.Empty(diagnostics);
        var model = GeneratedModel.Of(output);
        Assert.Equal("gardens", model.Descriptor("Garden").Table);
        Assert.Equal("beds", model.Descriptor("Bed").Table);
        Assert.Contains("global::Garden", generated, StringComparison.Ordinal);
        Assert.DoesNotContain("global::.", generated, StringComparison.Ordinal);
        Assert.DoesNotContain("<global namespace>", generated, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "global and namespaced entities side by side each keep their own qualified name in the descriptor")]
    public void A_global_and_a_namespaced_entity_coexist()
    {
        var (diagnostics, generated, output) = RunWhole(Usings + GlobalEntities + NamespacedEntity);

        Assert.Empty(diagnostics);
        var model = GeneratedModel.Of(output);
        Assert.Equal("sheds", model.Descriptor("Shed").Table);
        Assert.Equal("gardens", model.Descriptor("Garden").Table);
        Assert.Contains("global::Inner.Shed", generated, StringComparison.Ordinal);
        Assert.Contains("global::Garden", generated, StringComparison.Ordinal);
    }
}
