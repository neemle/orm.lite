using System.Data.Common;
using Neemle.OrmLite.Nodes;
using Xunit;
using Neemle.OrmLite.Tests.Graph;

namespace Neemle.OrmLite.Tests.Integration.Graph;

[Collection("Graph")]
public sealed class SqliteGraphBindingTests
{
    [Fact(DisplayName = "[AC-108-05] FK and target key CLR mismatch refuses the whole plan before root I/O")]
    public async Task Incompatible_navigation_bindings_never_open_a_root_reader()
    {
        await using var db = await GraphDatabase.OpenAsync();
        var descriptor = EntityDescriptor.Of("DecimalRow", "graph_incompatible", false)
            .Property("Id", "id", ColumnType.Decimal, false, true)
            .Property("OtherId", "other_id", ColumnType.Int64, false, false);
        Func<DbDataReader, GraphTypedKeyRow<decimal>> map = _ => new() { Id = 1m };
        OrmMeta.Register<GraphTypedKeyRow<decimal>>(descriptor);
        GraphModel.Register(new GraphEntityBinding<GraphTypedKeyRow<decimal>>(descriptor, map,
            new GraphKeyBinding<GraphTypedKeyRow<decimal>, decimal>("id", row => row.Id),
            new GraphReferenceBinding<GraphTypedKeyRow<decimal>, GraphAuthor, long>("Author", "other_id",
                _ => new(true, 1L), (_, _) => { })));
        var request = new GraphRequest<GraphTypedKeyRow<decimal>>(GraphDomain.Limits(),
            GraphPaths.Edge<GraphTypedKeyRow<decimal>, GraphAuthor>("Author"));
        var error = await Assert.ThrowsAsync<GraphRequestException>(() =>
            new Query<GraphTypedKeyRow<decimal>>(db.Context, map).ToGraphListAsync(request));
        Assert.Equal(GraphRequestError.InvalidBinding, error.Error);
        Assert.Empty(db.Statements);
    }
}
