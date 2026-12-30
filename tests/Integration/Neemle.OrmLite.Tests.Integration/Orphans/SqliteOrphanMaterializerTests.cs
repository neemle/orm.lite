using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Tests.Orphans;
using Xunit;
using static Neemle.OrmLite.Tests.Integration.Orphans.SqliteOrphanRows;

namespace Neemle.OrmLite.Tests.Integration.Orphans;

[Collection("Graph")]
public sealed class SqliteOrphanMaterializerTests
{
    [Theory(DisplayName = "[UC-007][SEC-113-01] masked and projected rows read from a SQLite file carry no name")]
    [InlineData("mask")] [InlineData("project")] [InlineData("projection")]
    [InlineData("stream-mask")] [InlineData("stream-project")] [InlineData("stream-projection")]
    public async Task Partial_public_paths_read_the_stored_key(string mode)
    {
        OrphanReadModel<int>.Register();
        await using var database = await OrphanReadDatabase.Open();
        var query = Query<int>(database);
        OrphanReadRow<int> row = mode switch
        {
            "mask" => Assert.Single(await query.Redact(r => r.Name).ToListAsync()),
            "project" => Assert.Single(await query.ProjectAsync([r => r.Id, r => r.ParentId], Partial)),
            "projection" => Assert.Single(await query.ProjectColumn(r => r.Id).ProjectColumn(r => r.ParentId)
                .ProjectionAsync(Partial)),
            "stream-mask" => await SqliteOrphanRows.One(query.Redact(r => r.Name).StreamAsync()),
            "stream-project" => await SqliteOrphanRows.One(query.StreamProjectAsync(
                [r => r.Id, r => r.ParentId], Partial)),
            _ => await SqliteOrphanRows.One(query.ProjectColumn(r => r.Id).ProjectColumn(r => r.ParentId)
                .StreamProjectionAsync(Partial)),
        };
        Assert.Equal(OrphanReadDatabase.Root, row.Id);
        Assert.Null(row.ParentId);
        Assert.Equal("", row.Name);
    }

    [Theory(DisplayName = "[UC-007][AC-113-02] full typed reads return complete rows from a SQLite file")]
    [InlineData("query")] [InlineData("get")] [InlineData("stream")] [InlineData("linked")]
    public async Task Full_public_paths_read_every_column(string mode)
    {
        OrphanReadModel<string>.Register();
        await using var database = await OrphanReadDatabase.Open();
        var row = await FullRead(database, mode);
        if (mode == "linked") Child(row); else Root(row);
    }

    private static async Task<OrphanReadRow<string>> FullRead(OrphanReadDatabase database, string mode)
    {
        if (mode == "query") return Assert.Single(await Query<string>(database).ToListAsync());
        if (mode == "stream") return await SqliteOrphanRows.One(Query<string>(database).StreamAsync());
        var model = OrphanReadModel<string>.Descriptor;
        if (mode == "get") return (await OrmExec.GetAsync(database.Context, model,
            OrphanReadDatabase.Root, OrphanReadModel<string>.Map))!;
        await using var connection = await database.Context.DataSource.OpenConnectionAsync();
        return Assert.Single(await OrmExec.LoadLinkedAsync(database.Context, connection,
            new LinkedRead<OrphanReadRow<string>>(model, "Peers", OrphanReadDatabase.Root,
                model, OrphanReadModel<string>.Map)));
    }

    private static OrphanReadRow<int> Partial(System.Data.Common.DbDataReader reader) => new()
    { Id = reader.GetGuid(0), ParentId = reader.IsDBNull(1) ? null : reader.GetGuid(1) };
}
