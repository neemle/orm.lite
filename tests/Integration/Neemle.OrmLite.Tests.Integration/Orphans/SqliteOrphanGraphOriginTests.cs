using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Tests.Orphans;
using Xunit;
using static Neemle.OrmLite.Tests.Integration.Orphans.SqliteOrphanRows;

namespace Neemle.OrmLite.Tests.Integration.Orphans;

[Collection("Graph")]
public sealed class SqliteOrphanGraphOriginTests
{
    [Theory(DisplayName = "[UC-007][SEC-113-01] retained graph aliases read full or masked rows from a SQLite file")]
    [InlineData(false)] [InlineData(true)]
    public async Task Graph_root_and_related_aliases_read_the_stored_rows(bool masked)
    {
        OrphanReadModel<Guid>.Register();
        await using var database = await OrphanReadDatabase.Open();
        var query = Query<Guid>(database);
        if (masked) query.Redact(row => row.Name);
        var children = GraphPaths.Edge<OrphanReadRow<Guid>, OrphanReadRow<Guid>>("Children");
        var parent = GraphPaths.Edge<OrphanReadRow<Guid>, OrphanReadRow<Guid>>("Parent");
        var roots = await query.ToGraphListAsync(new GraphRequest<OrphanReadRow<Guid>>(
            new(new(4, 4, 10), new(2, 10, 10)), children.Then(parent)));
        var root = Assert.Single(roots);
        var child = Assert.Single(root.Children);
        Assert.Same(root, child.Parent);
        Root(root, masked ? "" : "root");
        Child(child, masked ? "" : "child");
    }

    [Fact(DisplayName = "[UC-007][SEC-113-01] graph reads before a late orphan registration return the stored rows")]
    public async Task Graph_reads_before_late_orphan_registration_keep_the_stored_values()
    {
        OrphanReadModel<long>.Register(false);
        await using var database = await OrphanReadDatabase.Open();
        var children = GraphPaths.Edge<OrphanReadRow<long>, OrphanReadRow<long>>("Children");
        var roots = await Query<long>(database).ToGraphListAsync(
            new GraphRequest<OrphanReadRow<long>>(new(new(2, 2, 4), new(2, 4, 4)), children));
        var root = Assert.Single(roots);
        var child = Assert.Single(root.Children);
        OrphanModel.RegisterEntity(OrphanReadModel<long>.Binding);
        Root(root);
        Child(child);
    }
}
