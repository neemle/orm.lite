using Neemle.OrmLite.Generated;
using Neemle.OrmLite.Tests.Integration.Model;
using Neemle.OrmLite.Tests.Integration.WriteModel;

namespace Neemle.OrmLite.Tests.Integration.Navigation;

/// <summary>
/// ORML-178 AC-178-02 on a real engine: a collection navigation whose element is a table entity and whose inverse key is
/// named with [Reference] is mapped, and its generated loader reads each parent's own members.
/// </summary>
public abstract class KeyedCollectionEngineTests<TEngine>(TEngine engine) : EngineTests<TEngine>(engine)
    where TEngine : Engine
{
    [SkippableFact(DisplayName = "AC-178-02 a keyed collection of a table entity loads the members of its own parent only")]
    public async Task A_keyed_collection_loads_its_own_members()
    {
        var db = Db;
        var first = new KeyedOwner { Id = Guid.NewGuid() };
        var second = new KeyedOwner { Id = Guid.NewGuid() };
        await KeyedOwnerOrm.InsertAsync(db, first);
        await KeyedOwnerOrm.InsertAsync(db, second);
        foreach (var (owner, name) in new[] { (first, "a"), (first, "b"), (second, "c") })
            await KeyedMemberOrm.InsertAsync(db, new KeyedMember { Id = Guid.NewGuid(), OwnerKey = owner.Id, Name = name });

        await KeyedOwnerOrm.LoadMembersAsync(db, first);
        await KeyedOwnerOrm.LoadMembersAsync(db, second);

        Assert.Equal(["a", "b"], first.Members.Select(m => m.Name).Order());
        Assert.Equal(["c"], second.Members.Select(m => m.Name));
    }

    [SkippableFact(DisplayName = "AC-178-02 a keyed collection of a parent with no member loads empty")]
    public async Task A_parent_without_members_loads_empty()
    {
        var db = Db;
        var owner = new KeyedOwner { Id = Guid.NewGuid(), Members = [new KeyedMember { Name = "stale" }] };
        await KeyedOwnerOrm.InsertAsync(db, owner);

        await KeyedOwnerOrm.LoadMembersAsync(db, owner);

        Assert.Empty(owner.Members);
    }
}

public sealed class SqliteKeyedCollectionTests(SqliteEngine engine) : KeyedCollectionEngineTests<SqliteEngine>(engine);

public sealed class PostgresKeyedCollectionTests(PostgresEngine engine) : KeyedCollectionEngineTests<PostgresEngine>(engine);
