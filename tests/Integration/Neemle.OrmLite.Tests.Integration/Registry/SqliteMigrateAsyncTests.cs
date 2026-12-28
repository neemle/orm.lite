using Microsoft.Data.Sqlite;
using Neemle.OrmLite.Sqlite;
using Xunit;
using static Neemle.OrmLite.Tests.MigrateShop;

namespace Neemle.OrmLite.Tests.Integration.Registry;

[Collection(ProcessStateCollection.Name)]
[ForgetsFixtureMigrations]
public sealed class SqliteMigrateAsyncTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("ormlite-migrate-").FullName;

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        Directory.Delete(_folder, true);
    }

    private async Task<OrmContext> OpenAsync()
    {
        SqliteProviderFactory.Register();
        return await LegacyAdmission.OpenAsync(new OrmLiteOptions { Provider = "sqlite", Path = Path.Combine(_folder, "m.db") });
    }

    private static async Task<List<string>> ColumnAsync(OrmContext db, string statement)
    {
        await using var command = db.DataSource.CreateCommand(statement);
        await using var reader = await command.ExecuteReaderAsync();
        var values = new List<string>();
        while (await reader.ReadAsync()) values.Add(reader.GetString(0));
        return values;
    }

    [Fact(DisplayName = "MigrateAsync applies the generated baseline, the index migrations and the hand-written migration")]
    public async Task Migrate_applies_every_registered_contribution()
    {
        var model = Unregistered("things", "0100_seed");
        await using var db = await OpenAsync();

        await db.MigrateAsync(model.Contributions);

        var applied = await ColumnAsync(db, "SELECT version FROM schema_migrations ORDER BY version");
        Assert.Equal(model.Contributions.Select(c => c.Version).Order(StringComparer.Ordinal), applied);
        Assert.Contains("0100_seed", applied);
        Assert.Equal(["seeded"], await ColumnAsync(db, "SELECT name FROM things"));
    }

    [Fact(DisplayName = "running MigrateAsync again applies nothing and keeps one history row per version")]
    public async Task Migrate_twice_is_a_no_op()
    {
        var model = Unregistered("things", "0100_seed");
        await using var db = await OpenAsync();

        await db.MigrateAsync(model.Contributions);
        var first = await ColumnAsync(db, "SELECT version FROM schema_migrations ORDER BY version");
        await db.MigrateAsync(model.Contributions);

        Assert.Equal(first, await ColumnAsync(db, "SELECT version FROM schema_migrations ORDER BY version"));
        Assert.Equal(["seeded"], await ColumnAsync(db, "SELECT name FROM things"));
    }

    [Fact(DisplayName = "two generated assemblies are migrated by one call, each under its own baseline version")]
    public async Task Migrate_covers_every_registered_assembly()
    {
        var first = Unregistered("things", "0100_seed");
        var second = Unregistered("gadgets", "0200_seed");
        await using var db = await OpenAsync();

        await db.MigrateAsync(first.Contributions.Concat(second.Contributions));

        var applied = await ColumnAsync(db, "SELECT version FROM schema_migrations");
        foreach (var version in first.Contributions.Concat(second.Contributions).Select(c => c.Version))
            Assert.Contains(version, applied);
        Assert.Equal(["seeded"], await ColumnAsync(db, "SELECT name FROM things"));
        Assert.Equal(["seeded"], await ColumnAsync(db, "SELECT name FROM gadgets"));
    }

    [Fact(DisplayName = "MigrateAsync with explicit contributions applies exactly those and does not read the registry")]
    public async Task Explicit_contributions_bypass_the_registry()
    {
        var model = Unregistered("things", "0100_seed");
        Built("gadgets", "0200_seed");
        await using var db = await OpenAsync();

        await db.MigrateAsync(model.Contributions);

        Assert.Equal(["seeded"], await ColumnAsync(db, "SELECT name FROM things"));
        Assert.Equal(model.Contributions.Select(c => c.Version).Order(StringComparer.Ordinal),
            await ColumnAsync(db, "SELECT version FROM schema_migrations ORDER BY version"));
        Assert.Empty(await ColumnAsync(db, "SELECT name FROM sqlite_master WHERE name = 'gadgets'"));
    }
}
