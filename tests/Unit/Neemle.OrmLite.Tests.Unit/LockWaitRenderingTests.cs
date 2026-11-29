using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Neemle.OrmLite.Tests.Unit.Doubles;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit;

// ORML-130: ForUpdate(LockWait) adds NOWAIT or SKIP LOCKED to the row lock on PostgreSQL; the default wait and the
// existing ForUpdate() render as before; SQLite, which has no row locks of its own, refuses a wait policy by name.
public sealed class LockWaitRenderingTests
{
    private static Query<Branch> One(OrmContext db) => Model.Branches(db).Where(b => b.Id == 1);

    [Fact]
    public void NoWait_and_SkipLocked_follow_the_lock_on_postgres()
    {
        var db = Model.Pg();
        const string Select = "SELECT * FROM \"branches\" WHERE \"id\" = @p0 ";

        Assert.Equal(Select + "FOR UPDATE NOWAIT", One(db).ForUpdate(LockWait.NoWait).RenderSelect());
        Assert.Equal(Select + "FOR UPDATE SKIP LOCKED", One(db).ForUpdate(LockWait.SkipLocked).RenderSelect());
        Assert.Equal(Select + "FOR NO KEY UPDATE SKIP LOCKED",
            One(db).ForNoKeyUpdate(LockWait.SkipLocked).RenderSelect());
        Assert.Equal(Select + "FOR NO KEY UPDATE NOWAIT", One(db).ForNoKeyUpdate(LockWait.NoWait).RenderSelect());
    }

    [Fact]
    public void The_default_wait_renders_as_before()
    {
        var db = Model.Pg();
        const string Select = "SELECT * FROM \"branches\" WHERE \"id\" = @p0 ";

        Assert.Equal(Select + "FOR UPDATE", One(db).ForUpdate().RenderSelect());
        Assert.Equal(Select + "FOR UPDATE", One(db).ForUpdate(LockWait.Wait).RenderSelect());
        Assert.Equal(Select + "FOR NO KEY UPDATE", One(db).ForNoKeyUpdate(LockWait.Wait).RenderSelect());
        Assert.Equal(Select + "FOR NO KEY UPDATE", One(db).ForNoKeyUpdate().RenderSelect());
        Assert.Equal("SELECT * FROM \"branches\" FOR SHARE NOWAIT",
            StatementCompiler.Compile(new Select([new Star()], new TableRef("branches"),
                Lock: new RowLock(RowLockStrength.Share, LockWait.NoWait)), PostgresProvider.Instance,
                StatementKind.Read).Text);
    }

    [Fact]
    public void Sqlite_refuses_a_wait_policy_before_anything_runs()
    {
        var source = new ScriptedDataSource();
        var db = Model.Lite(source);

        var noWait = Assert.Throws<CapabilityNotSupportedException>(() => One(db).ForUpdate(LockWait.NoWait));
        var skip = Assert.Throws<CapabilityNotSupportedException>(() => One(db).ForUpdate(LockWait.SkipLocked));
        var keyed = Assert.Throws<CapabilityNotSupportedException>(() => One(db).ForNoKeyUpdate(LockWait.NoWait));

        Assert.Equal(Capability.RowLockWait, noWait.Capability);
        Assert.Contains("cannot fail at once on a locked row", noWait.Message);
        Assert.Contains("cannot skip a locked row", skip.Message);
        Assert.Equal("ForNoKeyUpdate", keyed.Node);
        Assert.Equal("SELECT * FROM \"branches\" WHERE \"id\" = @p0", One(db).ForUpdate(LockWait.Wait).RenderSelect());
        Assert.Empty(source.Executed);
    }

    [Fact]
    public void The_compiler_refuses_a_hand_built_wait_policy_on_sqlite()
    {
        var tree = new Select([new Star()], new TableRef("branches"), Lock: new RowLock(RowLockStrength.Update, LockWait.SkipLocked));

        var error = Assert.Throws<CapabilityNotSupportedException>(() =>
            StatementCompiler.Compile(tree, SqliteProvider.Instance, StatementKind.Read));

        Assert.Equal(Capability.RowLockWait, error.Capability);
    }

    [Fact]
    public void A_lock_names_the_capabilities_it_needs()
    {
        Assert.Equal([Capability.RowLock], new RowLock(RowLockStrength.Update).Requires());
        Assert.Equal([Capability.RowLock, Capability.RowLockWait],
            new RowLock(RowLockStrength.Update, LockWait.NoWait).Requires());
        Assert.Equal([Capability.RowLock, Capability.KeyPreservingRowLock, Capability.RowLockWait],
            new RowLock(RowLockStrength.KeyPreserving, LockWait.SkipLocked).Requires());
        Assert.Equal([Capability.RowLock, Capability.KeyPreservingRowLock],
            new RowLock(RowLockStrength.KeyPreserving).Requires());
    }

    [Fact]
    public void An_undefined_wait_is_refused()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => One(Model.Pg()).ForUpdate((LockWait)42));
    }

    [Fact]
    public void The_manifests_name_the_wait_and_the_cte_capabilities()
    {
        Assert.Equal(Support.Native, PostgresProvider.Instance.Capabilities.Of(Capability.RowLockWait));
        Assert.Equal(Support.Native, PostgresProvider.Instance.Capabilities.Of(Capability.CommonTableExpression));
        Assert.Equal(Support.None, SqliteProvider.Instance.Capabilities.Of(Capability.RowLockWait));
        Assert.Equal(Support.Native, SqliteProvider.Instance.Capabilities.Of(Capability.CommonTableExpression));
    }
}
