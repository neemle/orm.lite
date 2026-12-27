using Xunit;
using Neemle.OrmLite.Tests.Graph;

namespace Neemle.OrmLite.Tests.Unit.Graph;

[Collection("Graph")]
public sealed class GraphRequestRenderingTests
{
    [Fact(DisplayName = "[UC-002 G3] limits reject zero/negative values and requests own their path array")]
    public void Limits_and_paths_are_immutable_snapshots()
    {
        GraphDomain.Register();
        for (var index = 0; index < 6; index++)
        {
            var values = Enumerable.Repeat(1, 6).ToArray();
            values[index] = 0;
            var error = Assert.Throws<GraphRequestException>(() => new GraphLimits(
                new(values[0], values[1], values[2]), new(values[3], values[4], values[5])));
            Assert.Equal(GraphRequestError.InvalidLimits, error.Error);
        }
        GraphPath<GraphAuthor>[] paths = [GraphDomain.AuthorBooks];
        var request = new GraphRequest<GraphAuthor>(GraphDomain.Limits(), paths);
        paths[0] = GraphDomain.AuthorTags;
        Assert.Same(GraphDomain.AuthorBooks.Edges[0], request.Paths[0].Edges[0]);
        Assert.Throws<NotSupportedException>(() =>
            Assert.IsAssignableFrom<IList<GraphPath<GraphAuthor>>>(request.Paths).Clear());
    }

    [Fact(DisplayName = "[SEC-108-01] hostile path names are refused without echoing request text")]
    public void Paths_are_bound_to_exact_registered_navigation_and_target()
    {
        GraphDomain.Register();
        const string hostile = "Books; SELECT secret FROM passwords";
        var error = Assert.Throws<GraphRequestException>(() => GraphPaths.Edge<GraphAuthor, GraphBook>(hostile));
        Assert.Equal(GraphRequestError.InvalidPath, error.Error);
        Assert.Null(error.Path);
        Assert.DoesNotContain(hostile, error.Message);
        Assert.Throws<GraphRequestException>(() => GraphPaths.Edge<GraphAuthor, GraphTag>("Books"));
        var composed = GraphDomain.BookEditor.Then(GraphDomain.AuthorBooks);
        Assert.Throws<GraphRequestException>(() => GraphDomain.AuthorBooks.Then(composed));
    }
}
