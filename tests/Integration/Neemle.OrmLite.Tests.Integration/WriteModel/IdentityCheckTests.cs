using Microsoft.Data.Sqlite;
using Neemle.OrmLite.Nodes;
using Diff = global::Neemle.OrmLite.SchemaDiff;

namespace Neemle.OrmLite.Tests.Integration.WriteModel;

/// <summary>
/// ORML-120 (fresh pass round 1, R1-F3) on SQLite, which stores an int and a long identity alike: schema diff takes the
/// key column for an int identity only when it carries exactly the int-range CHECK the baseline builds, and for a long
/// identity only when it carries none. Each test builds its table on a database file of its own.
/// </summary>
public sealed class IdentityCheckTests : IAsyncLifetime
{
    static IdentityCheckTests() => global::Neemle.OrmLite.Sqlite.SqliteProviderFactory.Register();

    private readonly string _folder = Directory.CreateTempSubdirectory("ormlite-it-check-").FullName;

    private string File => Path.Combine(_folder, "c.db");

    public Task InitializeAsync() => Task.CompletedTask;

    public Task DisposeAsync()
    {
        SqliteConnection.ClearAllPools();
        Directory.Delete(_folder, recursive: true);
        return Task.CompletedTask;
    }

    private static EntityDescriptor Entity(ColumnType key) => EntityDescriptor.Of("CheckedItem", "it_checked", true)
        .Property("Id", "id", key, false, true)
        .Property("Note", "note", ColumnType.Text, true, false)
        .GeneratedKey();

    private async Task ReplaceAsync(string key)
    {
        await using var raw = new SqliteConnection("Data Source=" + File + ";Pooling=False");
        await raw.OpenAsync();
        await using var cmd = raw.CreateCommand();
        cmd.CommandText = "DROP TABLE it_checked; CREATE TABLE it_checked (" + key + ", note TEXT);";
        await cmd.ExecuteNonQueryAsync();
    }

    [Theory(DisplayName = "AC-120-01 a SQLite identity's key column must carry exactly the baseline's int-range CHECK for an int and none for a long (fresh pass R1-F3)")]
    [InlineData(ColumnType.Int32, null, SchemaDiffStatus.NoOp)]
    [InlineData(ColumnType.Int64, null, SchemaDiffStatus.NoOp)]
    [InlineData(ColumnType.Int32, "id INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT CHECK (id >= 0)", SchemaDiffStatus.ManualRequired)]
    [InlineData(ColumnType.Int32, "id INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT", SchemaDiffStatus.ManualRequired)]
    [InlineData(ColumnType.Int64, "id INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT CHECK (id >= 0)", SchemaDiffStatus.ManualRequired)]
    public async Task The_key_column_carries_exactly_the_baseline_check(ColumnType key, string? replaced, SchemaDiffStatus status)
    {
        await using (var db = await OrmLite.OpenAsync(new OrmLiteOptions { Provider = "sqlite", Path = File }))
            await db.MigrateAsync(OrmSchema.Of("it_checked", Entity(key)).Contributions());
        if (replaced is not null) await ReplaceAsync(replaced);
        await using var again = await OrmLite.OpenAsync(new OrmLiteOptions { Provider = "sqlite", Path = File });
        var target = new SchemaDiffTarget(OrmSchema.Of("it_checked", Entity(key)), "it-v1",
            new("it-checked", "main", ["it_checked"]), new(8, 40, 400, 20, 500));

        var report = Diff.Compare(target, await Diff.ObserveAsync(again, target));

        Assert.Equal(status, report.Status);
        Assert.Equal(status != SchemaDiffStatus.NoOp, report.Changes.Any(c => c.Category == "identity-range"));
    }
}
