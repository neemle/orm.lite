using Microsoft.Data.Sqlite;
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Integration.WriteModel;

/// <summary>
/// ORML-120 (QA round 3, F20) on SQLite, the one engine that rebuilds a table to change it: a rebuilt AUTOINCREMENT
/// table keeps its high-water mark, so the key of a row deleted before the rebuild is not handed out again, while a plain
/// integer key keeps SQLite's own rule of the largest key plus one. Each test uses a database file of its own.
/// </summary>
public sealed class RebuildSequenceTests : IAsyncLifetime
{
    static RebuildSequenceTests() => global::Neemle.OrmLite.Sqlite.SqliteProviderFactory.Register();

    private readonly string _folder = Directory.CreateTempSubdirectory("ormlite-it-rebuild-").FullName;

    private OrmContext? _db;

    public async Task InitializeAsync() =>
        _db = await OrmLite.OpenAsync(new OrmLiteOptions { Provider = "sqlite", Path = Path.Combine(_folder, "r.db") });

    public async Task DisposeAsync()
    {
        await _db!.DisposeAsync();
        SqliteConnection.ClearAllPools();
        Directory.Delete(_folder, recursive: true);
    }

    private async Task<object?> RunAsync(string sql)
    {
        await using var conn = new SqliteConnection("Data Source=" + Path.Combine(_folder, "r.db") + ";Pooling=False");
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        return await cmd.ExecuteScalarAsync();
    }

    private async Task<long> NextKeyAsync(string table) =>
        (long)(await RunAsync("INSERT INTO " + table + " (title) VALUES ('next') RETURNING id"))!;

    [Theory(DisplayName = "AC-120-01 a SQLite rebuild keeps the AUTOINCREMENT high-water mark of a generated key, and a plain key's rule")]
    [InlineData(true, 3L)]
    [InlineData(false, 2L)]
    public async Task A_rebuild_keeps_the_high_water_mark(bool generated, long next)
    {
        var table = generated ? "it_rb_generated" : "it_rb_plain";
        var entity = EntityDescriptor.Of("Rebuilt", table, true)
            .Property("Id", "id", ColumnType.Int64, false, true)
            .Property("Title", "title", ColumnType.Text, false, false);
        if (generated) entity.GeneratedKey();
        await _db!.MigrateAsync(OrmSchema.Of(table, entity).Contributions());
        await NextKeyAsync(table);
        var deleted = await NextKeyAsync(table);
        await RunAsync("DELETE FROM " + table + " WHERE id = " + deleted);

        // An expression default takes the rebuild path.
        await _db.MigrateAsync([MigrationContribution.Of("0100_" + table, Reversibility.Reversible,
            [new AddColumn(table, new ColumnDef("created", new TypeRef(ColumnType.Timestamp), true, false, Defaults.Now))])]);

        Assert.Equal(next, await NextKeyAsync(table));
    }
}
