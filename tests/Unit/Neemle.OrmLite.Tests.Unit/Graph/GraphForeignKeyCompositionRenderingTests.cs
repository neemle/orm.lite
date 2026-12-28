using Neemle.OrmLite.Nodes;
using Xunit;
using Neemle.OrmLite.Tests.Graph;
using Neemle.OrmLite.Tests.Graph.CiIntegration;
using static Neemle.OrmLite.Tests.MigrationReversibility.MigrationGeneratorRun;

namespace Neemle.OrmLite.Tests.Unit.Graph;

[Collection("Graph")]
public sealed class GraphForeignKeyCompositionRenderingTests
{
    [Fact(DisplayName =
        "[SEC][UC-002/003] invalid FK intent still withholds the complete baseline beside graph emission")]
    public void Invalid_fk_does_not_publish_a_partial_generated_schema()
    {
        var source = ComposedGraphSource.Text.Replace("public Guid? ParentId", "public Guid ParentId");
        var (diagnostics, generated, output) = Run(source);
        Assert.Contains(diagnostics, issue => issue.Id == "ORMLITE035"
            && issue.GetMessage().Contains("NonNullableSetNull", StringComparison.Ordinal));
        Assert.DoesNotContain("class " + output.AssemblyName + "Schema", generated);
        Assert.Contains("GraphEntityBinding", generated);
    }

    [Fact(DisplayName = "[UC-002/003] graph-only declarations acquire no database FK intent")]
    public void Removing_opt_in_preserves_graph_paths_without_constraints()
    {
        var (diagnostics, _, output) = Run(ComposedGraphSource.Text.Replace(ComposedGraphSource.Intent, ""));
        Assert.Empty(diagnostics);
        var model = GeneratedModel.Of(output);
        Assert.Empty(model.Descriptor("Child").ForeignKeys);
        Assert.All(model.Schema.Baseline().OfType<CreateTable>(),
            table => Assert.Empty(table.Constraints ?? []));
        model.RunModuleInitializer();
        var paths = model.Class("ParentOrm").GetNestedType("Paths")!;
        Assert.NotNull(paths.GetProperty("Children")!.GetValue(null));
    }
}
