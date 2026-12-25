using System.Data.Common;
using Neemle.OrmLite.Nodes;
using Xunit;
using Neemle.OrmLite.Tests.Graph;

namespace Neemle.OrmLite.Tests.Unit.Graph;

[Collection("Graph")]
public sealed class GraphBindingRenderingTests
{
    [Fact(DisplayName = "[AC-108-05] registration validates the physical key column and exact scalar key type")]
    public void Invalid_key_metadata_is_refused()
    {
        GraphDomain.Register();
        var wrongColumn = Assert.Throws<GraphRequestException>(() => new GraphEntityBinding<GraphAuthor>(
            GraphDomain.Authors, GraphDomain.MapAuthor, new GraphKeyBinding<GraphAuthor, int>("name", a => a.Id)));
        Assert.Equal(GraphRequestError.InvalidBinding, wrongColumn.Error);
        var wrongType = Assert.Throws<GraphRequestException>(() => new GraphEntityBinding<GraphAuthor>(
            GraphDomain.Authors, GraphDomain.MapAuthor,
            new GraphKeyBinding<GraphAuthor, string>("id", a => a.Id.ToString())));
        Assert.Equal(GraphRequestError.InvalidBinding, wrongType.Error);
    }

    [Fact(DisplayName = "[AC-108-05] equivalent static registration is idempotent and conflicting maps refuse")]
    public void Static_registration_preserves_its_original_binding()
    {
        GraphModel.Register(DoubleBinding());
        GraphModel.Register(DoubleBinding());
        var conflicting = new GraphEntityBinding<GraphTypedKeyRow<double>>(DoubleDescriptor(),
            _ => new() { Id = 42d }, new GraphKeyBinding<GraphTypedKeyRow<double>, double>("id", DoubleKey));
        var error = Assert.Throws<GraphRequestException>(() => GraphModel.Register(conflicting));
        Assert.Equal(GraphRequestError.ConflictingBinding, error.Error);
        Assert.True(GraphModel.Find(typeof(GraphTypedKeyRow<double>)).Maps((Func<DbDataReader,
            GraphTypedKeyRow<double>>)MapDouble));
    }

    private static EntityDescriptor DoubleDescriptor() => EntityDescriptor.Of("DoubleRow", "graph_double", false)
        .Property("Id", "id", ColumnType.Double, false, true);
    private static GraphTypedKeyRow<double> MapDouble(DbDataReader reader) => new() { Id = reader.GetDouble(0) };
    private static double DoubleKey(GraphTypedKeyRow<double> row) => row.Id;
    private static GraphEntityBinding<GraphTypedKeyRow<double>> DoubleBinding() => new(DoubleDescriptor(), MapDouble,
        new GraphKeyBinding<GraphTypedKeyRow<double>, double>("id", DoubleKey));
}
