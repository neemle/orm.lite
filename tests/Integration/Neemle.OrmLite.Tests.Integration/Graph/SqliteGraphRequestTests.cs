using Xunit;
using Neemle.OrmLite.Tests.Graph;

namespace Neemle.OrmLite.Tests.Integration.Graph;

[Collection("Graph")]
public sealed class SqliteGraphRequestTests
{
    [Fact(DisplayName = "[UC-002 G3] all canonical traversal budgets refuse before I/O")]
    public async Task Topology_and_projection_refusals_execute_no_statements()
    {
        await using var db = await GraphDatabase.OpenAsync();
        var nested = GraphDomain.AuthorBooks.Then(GraphDomain.BookEditor);
        var depth = new GraphRequest<GraphAuthor>(new(new(1, 10, 10), new(10, 100, 10)), nested);
        Assert.Equal(GraphBudget.Depth, (await Assert.ThrowsAsync<GraphLimitExceededException>(() =>
            db.Authors().ToGraphListAsync(depth))).Budget);
        var nodes = new GraphRequest<GraphAuthor>(new(new(10, 10, 1), new(10, 100, 10)), nested);
        Assert.Equal(GraphBudget.Nodes, (await Assert.ThrowsAsync<GraphLimitExceededException>(() =>
            db.Authors().ToGraphListAsync(nodes))).Budget);
        var paths = new GraphRequest<GraphAuthor>(new(new(10, 1, 10), new(10, 100, 10)),
            GraphDomain.AuthorBooks, GraphDomain.AuthorTags);
        Assert.Equal(GraphBudget.Paths, (await Assert.ThrowsAsync<GraphLimitExceededException>(() =>
            db.Authors().ToGraphListAsync(paths))).Budget);
        var request = new GraphRequest<GraphAuthor>(GraphDomain.Limits(), GraphDomain.AuthorBooks);
        Assert.Equal(GraphRequestError.UnsupportedShape, (await Assert.ThrowsAsync<GraphRequestException>(() =>
            db.Authors().ProjectColumn(a => a.Id).ToGraphListAsync(request))).Error);
        Assert.Empty(db.Statements);
    }

    [Fact(DisplayName = "[UC-002 G3] duplicate complete paths and shared prefixes have canonical budget accounting")]
    public async Task Duplicate_paths_execute_each_prefix_once()
    {
        await using var db = await GraphDatabase.OpenAsync();
        var request = new GraphRequest<GraphAuthor>(new(new(2, 1, 2), new(3, 10, 3)),
            GraphDomain.AuthorBooks.Then(GraphDomain.BookEditor), GraphDomain.AuthorBooks.Then(GraphDomain.BookEditor));
        Assert.Equal(3, (await db.Authors().ToGraphListAsync(request)).Count);
        Assert.Equal(3, db.Statements.Count);
    }

    [Fact(DisplayName = "[UC-002 G4] pre-cancellation executes no statements and large finite limits do not overflow")]
    public async Task Cancellation_and_largest_limits_have_defined_boundaries()
    {
        await using var db = await GraphDatabase.OpenAsync();
        var request = new GraphRequest<GraphAuthor>(new(new(int.MaxValue, int.MaxValue, int.MaxValue),
            new(int.MaxValue, int.MaxValue, int.MaxValue)), GraphDomain.AuthorBooks);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            db.Authors().ToGraphListAsync(request, new CancellationToken(true)));
        Assert.Empty(db.Statements);
        Assert.Equal(3, (await db.Authors().ToGraphListAsync(request)).Count);
        Assert.All(db.Statements, statement =>
            Assert.DoesNotContain("LIMIT", statement.Text, StringComparison.OrdinalIgnoreCase));
    }
}
