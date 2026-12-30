using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Tests.Orphans;
using Xunit;
using static Neemle.OrmLite.Tests.Integration.Orphans.SqliteOrphanRows;

namespace Neemle.OrmLite.Tests.Integration.Orphans;

[Collection("Graph")]
public sealed class SqliteOrphanRegistrationReadTests
{
    [Fact(DisplayName = "[UC-007][SEC-113-01] a read under a replaced graph descriptor returns the stored SQLite row")]
    public async Task A_read_under_an_equal_shape_descriptor_returns_the_stored_row()
    {
        OrphanReadModel<TimeSpan>.Register(false);
        var current = EntityDescriptor.Of("OrphanReadRow", "u1_rows", true)
            .Property("Id", "id", ColumnType.Uuid, false, true)
            .Property("ParentId", "parent_id", ColumnType.Uuid, true, false)
            .Property("Name", "name", ColumnType.Text, false, false)
            .Link("Peers", "u1_links", "from_id", "to_id", "u1_rows", "id", null, true);
        OrmMeta.Register<OrphanReadRow<TimeSpan>>(current);
        OrphanModel.RegisterEntity(new OrphanEntityBinding<OrphanReadRow<TimeSpan>, Guid>(current,
            OrphanReadModel<TimeSpan>.Values, static row => row.Id));
        await using var database = await OrphanReadDatabase.Open();
        Root(Assert.Single(await Query<TimeSpan>(database).ToListAsync()));
    }
}
