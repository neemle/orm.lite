using System.Reflection;
using Xunit;
using Neemle.OrmLite.Tests.Graph;
using static Neemle.OrmLite.Tests.MigrationReversibility.MigrationGeneratorRun;

namespace Neemle.OrmLite.Tests.Integration.Graph;

[Collection("Graph")]
public sealed class GraphGeneratorTests
{
    [Fact(DisplayName = "[AC-108-01/06] generated typed paths compile and load the requested real SQLite graph")]
    public async Task Generated_consumer_uses_only_static_tokens_and_accessors()
    {
        var (diagnostics, generated, output) = Run(GraphGeneratorSource.Text);
        Assert.Empty(diagnostics);
        Assert.Contains("class Paths", generated);
        Assert.Contains("GraphCollectionBinding", generated);
        Assert.Contains("GraphReferenceBinding", generated);
        Assert.Contains("GraphLinkBinding", generated);
        Assert.DoesNotContain("dynamic", generated);
        var model = GeneratedModel.Of(output);
        model.RunModuleInitializer();
        await using var db = await GraphDatabase.OpenAsync();
        var operations = model.Class("AuthorOrm").Assembly.GetType("Fixture.GraphOps", true)!;
        var task = Assert.IsAssignableFrom<Task<string>>(operations.GetMethod("Read")!.Invoke(null, [db.Context]));
        Assert.Equal("1:2:2;2:2:1:same-editor=True", await task);
        Assert.Equal(5, db.Statements.Count);
    }
}
