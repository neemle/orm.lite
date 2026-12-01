using Microsoft.Data.Sqlite;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.Exclusive;

// Rule W3 at every site that writes on a connection of its own: a write that starts while the database's gate is raised
// waits at the gate first, holding neither a ticket nor the SQLite writer gate, and only then queues for the writer gate.
// The writer gate being free while the write waits is the proof that the check runs before EnterWriteAsync; without it the
// write would take the writer gate and wait at the gate holding it, which is the cycle the writer pass exists to survive.
public sealed class OwnedWriterSiteTests
{
    public enum Site
    {
        RowInsert, RowUpdate, RowDelete, EntityInsert, QueryUpdate, QueryDelete, QueryUpsert, InsertMany, Maintenance,
    }

    public static TheoryData<Site> Sites => new(Enum.GetValues<Site>());

    private static Task Run(Site site, OrmContext db)
    {
        UnitRow.Register();
        var id = Guid.NewGuid();
        var d = UnitRow.Descriptor();
        var row = new UnitRow(id, "n");
        Query<UnitRow> Q() => new(db, UnitRow.Map);
        var written = new Row<UnitRow>().With(r => r.Id, id).With(r => r.Name, "n");
        return site switch
        {
            Site.RowInsert => OrmExec.InsertAsync(db, d, OrmExec.Row(id, "n")),
            Site.RowUpdate => OrmExec.UpdateAsync(db, d, OrmExec.Row(id, "n")),
            Site.RowDelete => OrmExec.DeleteAsync(db, d, id),
            Site.EntityInsert => OrmExec.InsertEntityAsync(db, d, row, r => OrmExec.Row(r.Id, r.Name)),
            Site.QueryUpdate => Q().Where(r => r.Id == id).Set(r => r.Name, "y").UpdateAsync(),
            Site.QueryDelete => Q().Where(r => r.Id == id).DeleteAsync(),
            Site.QueryUpsert => Q().UpsertAsync(written, [r => r.Id], OnConflict.DoNothing),
            Site.InsertMany => Q().InsertManyAsync([written]),
            Site.Maintenance => db.Maintenance.AnalyzeAsync(),
            _ => throw new ArgumentOutOfRangeException(nameof(site), site, "unknown site"),
        };
    }

    [Theory(DisplayName = "each owned write site waits for the raised gate before it queues for the writer gate, and goes on when the " +
        "scope is disposed")]
    [MemberData(nameof(Sites))]
    public async Task Owned_write_waits_before_the_writer_gate(Site site)
    {
        await using var db = await MemoryDatabase.OpenAsync();
        await db.ExecAsync("CREATE TABLE unit_rows (id TEXT PRIMARY KEY, name TEXT NOT NULL)");
        var scope = await db.AcquireAsync().Within();

        var write = MemoryDatabase.Flow(() => Run(site, db.Context));
        await Wait.StaysPending(write);
        await (await db.Provider.EnterWriteAsync(db.DataSource).AsTask().Within())!.DisposeAsync();

        await scope.DisposeAsync();
        await write.Within();
    }

    [Fact(DisplayName = "a data source that is not the library's gated one has no gate to wait for: the write goes straight through")]
    public async Task A_plain_data_source_is_not_gated()
    {
        await using var db = await MemoryDatabase.OpenAsync();
        await db.ExecAsync("CREATE TABLE unit_rows (id TEXT PRIMARY KEY, name TEXT NOT NULL)");
        var connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = db.Name, Mode = SqliteOpenMode.Memory, Cache = SqliteCacheMode.Shared,
        }.ConnectionString;
        await using var plain = SqliteFactory.Instance.CreateDataSource(connectionString);
        var context = new OrmContext(plain, SqliteProvider.Instance);

        await Run(Site.RowInsert, context).Within();
    }
}
