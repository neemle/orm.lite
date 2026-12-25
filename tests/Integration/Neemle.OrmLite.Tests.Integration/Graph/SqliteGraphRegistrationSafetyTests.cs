using Xunit;
using Neemle.OrmLite.Tests.Graph;

namespace Neemle.OrmLite.Tests.Integration.Graph;

[Collection("Graph")]
public sealed class SqliteGraphRegistrationSafetyTests
{
    [Fact(DisplayName = "[SEC-108-01] an active graph rejects new registration and releases the lease afterwards")]
    public async Task In_call_registry_mutation_is_refused_without_poisoning_later_registration()
    {
        await using var db = await GraphDatabase.OpenAsync();
        GraphRequestException? refusal = null;
        GraphDomain.RootReadHook = () => refusal = Assert.Throws<GraphRequestException>(() =>
            GraphModel.Register(SdetRegistrationBindings.Late()));
        try
        {
            var request = new GraphRequest<GraphAuthor>(GraphDomain.Limits(), GraphDomain.AuthorBooks);
            var roots = await db.Authors().ToGraphListAsync(request);
            Assert.Equal(3, roots.Count);
            Assert.Equal(GraphRequestError.ConflictingBinding, refusal!.Error);
            Assert.Equal(4, roots.Sum(root => root.Books.Count));
        }
        finally { GraphDomain.RootReadHook = null; }
        GraphModel.Register(SdetRegistrationBindings.Late());
        var registered = Assert.Throws<GraphRequestException>(() =>
            GraphModel.Register(SdetRegistrationBindings.Late("sdet_late_other")));
        Assert.Equal(GraphRequestError.ConflictingBinding, registered.Error);
    }
}
