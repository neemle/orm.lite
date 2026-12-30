using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Tests.Orphans;
using Xunit;
using static Neemle.OrmLite.Tests.Integration.Orphans.SqliteOrphanRows;

namespace Neemle.OrmLite.Tests.Integration.Orphans;

[Collection("Graph")]
public sealed class SqliteOrphanLateOriginTests
{
    [Fact(DisplayName = "[UC-007][SEC-113-01] a same-object reread after late orphan registration reads the SQLite row")]
    public async Task A_full_reread_refreshes_a_retained_reference()
    {
        OrphanReadModel<DateTime>.Register(false);
        await using var database = await OrphanReadDatabase.Open();
        var row = Assert.Single(await Query<DateTime>(database).ToListAsync());
        OrphanModel.RegisterEntity(OrphanReadModel<DateTime>.Binding);
        OrphanReadModel<DateTime>.Reuse = row;
        try
        {
            var reread = Assert.Single(await Query<DateTime>(database).ToListAsync());
            Assert.Same(row, reread);
            Root(reread);
        }
        finally { OrphanReadModel<DateTime>.Reuse = null; }
        var fresh = Assert.Single(await Query<DateTime>(database).ToListAsync());
        Assert.NotSame(row, fresh);
        Root(fresh);
    }

    [Fact(DisplayName = "[UC-007][SEC-113-01] a custom mapper reads the stored SQLite row")]
    public async Task A_different_mapper_reads_the_stored_row()
    {
        OrphanReadModel<bool>.Register();
        await using var database = await OrphanReadDatabase.Open();
        var rows = await new Query<OrphanReadRow<bool>>(database.Context, reader => OrphanReadModel<bool>.Map(reader))
            .Where(row => row.Id == OrphanReadDatabase.Root).ToListAsync();
        Root(Assert.Single(rows));
    }

    [Theory(DisplayName = "[UC-007][SEC-113-01] noncanonical direct and legacy linked reads return the stored SQLite row")]
    [InlineData(false)] [InlineData(true)]
    public async Task Noncanonical_direct_and_legacy_linked_reads_return_the_stored_row(bool linked)
    {
        OrphanReadModel<decimal>.Register();
        await using var database = await OrphanReadDatabase.Open();
        await using var connection = await database.Context.DataSource.OpenConnectionAsync();
        var row = linked
            ? Assert.Single(await OrmExec.LoadLinkedAsync(database.Context, connection,
                OrphanReadModel<decimal>.Descriptor, "Peers", OrphanReadDatabase.Root, OrphanReadModel<decimal>.Map))
            : (await OrmExec.GetAsync(database.Context, connection,
                EntityDescriptor.Of("OrphanReadRow", "u1_rows", true)
                    .Property("Id", "id", ColumnType.Uuid, false, true)
                    .Property("ParentId", "parent_id", ColumnType.Uuid, true, false)
                    .Property("Name", "name", ColumnType.Text, false, false), OrphanReadDatabase.Root,
                OrphanReadModel<decimal>.Map))!;
        if (linked) Child(row); else Root(row);
    }

    [Fact(DisplayName = "[UC-007][SEC-113-01] scoped policy materialization reads the stored SQLite row")]
    public async Task A_policy_scope_read_returns_the_stored_row()
    {
        OrphanReadModel<short>.Register(false);
        await using var database = await OrphanReadDatabase.Open();
        await using var scope = await LoadingScope.OpenAsync(database.Context,
            new LoadingScopeOptions(new(new(2, 2, 4), new(2, 4, 4)), 1, TimeSpan.FromMinutes(1)));
        var rows = await Query<short>(database).ToListAsync(new RelationReadOptions(Scope: scope));
        OrphanModel.RegisterEntity(OrphanReadModel<short>.Binding);
        Root(Assert.Single(rows));
    }
}
