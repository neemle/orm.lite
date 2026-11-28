using Neemle.OrmLite.Generated;
using Neemle.OrmLite.Tests.Integration.Model;

namespace Neemle.OrmLite.Tests.Integration.WriteModel;

/// <summary>ORML-121 AC-121-01/02/03 on a real engine: a stale write changes nothing and throws.</summary>
public abstract class VersionTests<TEngine>(TEngine engine) : EngineTests<TEngine>(engine) where TEngine : Engine
{
    [SkippableFact(DisplayName = "AC-121-03 two readers of one version: the first update wins, the second throws and changes nothing")]
    public async Task Two_readers_one_winner()
    {
        var db = Db;
        var doc = new Doc { Id = Guid.NewGuid(), Version = 42, Title = "start" };
        await DocOrm.InsertAsync(db, doc);
        Assert.Equal(1, doc.Version);
        var first = (await DocOrm.GetAsync(db, doc.Id))!;
        var second = (await DocOrm.GetAsync(db, doc.Id))!;
        Assert.Equal(1, first.Version);

        first.Title = "first";
        await DocOrm.UpdateAsync(db, first);
        second.Title = "second";
        var conflict = await Assert.ThrowsAsync<OptimisticConcurrencyException>(() => DocOrm.UpdateAsync(db, second));
        Assert.EndsWith("Doc", conflict.Entity);

        var stored = (await DocOrm.GetAsync(db, doc.Id))!;
        Assert.Equal(("first", 2L), (stored.Title, stored.Version));
        Assert.Equal(2, first.Version);
        Assert.Equal(1, second.Version);
    }

    [SkippableFact(DisplayName = "AC-121-02 the delete matches the version: a stale one throws and keeps the row, the current one removes it")]
    public async Task The_delete_matches_the_version()
    {
        var db = Db;
        await using var conn = await db.DataSource.OpenConnectionAsync();
        var doc = new Doc { Id = Guid.NewGuid(), Title = "t" };
        await DocOrm.InsertAsync(db, conn, doc);
        await DocOrm.UpdateAsync(db, conn, doc);

        await Assert.ThrowsAsync<OptimisticConcurrencyException>(() => DocOrm.DeleteAsync(db, conn, doc.Id, 1));
        Assert.NotNull(await DocOrm.GetAsync(db, conn, doc.Id));
        Assert.Equal(1, await DocOrm.DeleteAsync(db, doc.Id, doc.Version));
        Assert.Null(await DocOrm.GetAsync(db, doc.Id));
    }

    [SkippableFact(DisplayName = "AC-121-02 updating a row that does not exist throws the same exception (stale or missing, one category)")]
    public async Task A_missing_row_is_the_same_conflict()
    {
        var db = Db;

        await Assert.ThrowsAsync<OptimisticConcurrencyException>(() => DocOrm.UpdateAsync(db, new Doc { Id = Guid.NewGuid(), Version = 1 }));
    }

    [SkippableFact(DisplayName = "AC-121-02 a soft delete of a versioned entity matches and advances the version")]
    public async Task A_soft_delete_advances_the_version()
    {
        var db = Db;
        var doc = new SoftDoc { Id = Guid.NewGuid(), Title = "t" };
        await SoftDocOrm.InsertAsync(db, doc);

        await Assert.ThrowsAsync<OptimisticConcurrencyException>(() => SoftDocOrm.DeleteAsync(db, doc.Id, 7));
        Assert.Equal(1, await SoftDocOrm.DeleteAsync(db, doc.Id, 1));

        Assert.Null(await SoftDocOrm.GetAsync(db, doc.Id));
        Assert.Equal(2, await Engine.ScalarAsync("SELECT version FROM it_soft_docs WHERE title = 't' AND deleted_at IS NOT NULL ORDER BY version DESC LIMIT 1"));
    }
}

public sealed class SqliteVersionTests(SqliteEngine engine) : VersionTests<SqliteEngine>(engine);

public sealed class PostgresVersionTests(PostgresEngine engine) : VersionTests<PostgresEngine>(engine);
