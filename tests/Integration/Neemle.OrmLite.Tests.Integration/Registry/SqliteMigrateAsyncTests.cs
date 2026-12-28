using Microsoft.Data.Sqlite;
using Neemle.OrmLite.Sqlite;
using Xunit;
using static Neemle.OrmLite.Tests.MigrateShop;

namespace Neemle.OrmLite.Tests.Integration.Registry;

[Collection(ProcessStateCollection.Name)]
public sealed class SqliteMigrateAsyncTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("ormlite-migrate-").FullName;

    private readonly IDisposable _registrations = MigrationRegistryAccess.StartEmpty();

    public void Dispose()
    {
        _registrations.Dispose();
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

    [Fact(DisplayName = "MigrateAsync with no argument applies the generated baseline, the index migrations and the hand-written migration")]
    public async Task Migrate_applies_every_registered_contribution()
    {
        var model = Built("things", "0100_seed");
        await using var db = await OpenAsync();

        await db.MigrateAsync();

        var applied = await ColumnAsync(db, "SELECT version FROM schema_migrations ORDER BY version");
        Assert.Equal(model.Contributions.Select(c => c.Version).Order(StringComparer.Ordinal), applied);
        Assert.Contains("0100_seed", applied);
        Assert.Equal(["seeded"], await ColumnAsync(db, "SELECT name FROM things"));
    }

    [Fact(DisplayName = "running MigrateAsync again applies nothing and keeps one history row per version")]
    public async Task Migrate_twice_is_a_no_op()
    {
        Built("things", "0100_seed");
        await using var db = await OpenAsync();

        await db.MigrateAsync();
        var first = await ColumnAsync(db, "SELECT version FROM schema_migrations ORDER BY version");
        await db.MigrateAsync();

        Assert.Equal(first, await ColumnAsync(db, "SELECT version FROM schema_migrations ORDER BY version"));
        Assert.Equal(["seeded"], await ColumnAsync(db, "SELECT name FROM things"));
    }

    [Fact(DisplayName = "two generated assemblies are migrated by one call, each under its own baseline version")]
    public async Task Migrate_covers_every_registered_assembly()
    {
        var first = Built("things", "0100_seed");
        var second = Built("gadgets", "0200_seed");
        await using var db = await OpenAsync();

        await db.MigrateAsync();

        var applied = await ColumnAsync(db, "SELECT version FROM schema_migrations");
        foreach (var version in first.Contributions.Concat(second.Contributions).Select(c => c.Version))
            Assert.Contains(version, applied);
        Assert.Equal(["seeded"], await ColumnAsync(db, "SELECT name FROM things"));
        Assert.Equal(["seeded"], await ColumnAsync(db, "SELECT name FROM gadgets"));
    }

    [Fact(DisplayName = "the same migration version in two registered assemblies is refused by name before anything runs")]
    public async Task A_repeated_version_is_refused()
    {
        Built("things", "0100_seed");
        Built("gadgets", "0100_seed");
        await using var db = await OpenAsync();

        var refused = await Assert.ThrowsAsync<InvalidOperationException>(() => db.MigrateAsync());

        Assert.Contains("'0100_seed'", refused.Message, StringComparison.Ordinal);
        Assert.Empty(await ColumnAsync(db, "SELECT name FROM sqlite_master WHERE name = 'things'"));
    }

    [Fact(DisplayName = "MigrateAsync with nothing registered says what to reference and how to pass the contributions")]
    public async Task Nothing_registered_is_refused()
    {
        await using var db = await OpenAsync();

        var refused = await Assert.ThrowsAsync<InvalidOperationException>(() => db.MigrateAsync());

        Assert.Contains("no generated migrations are registered", refused.Message, StringComparison.Ordinal);
        Assert.Contains("Neemle.OrmLite package", refused.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "MigrateAsync with explicit contributions applies exactly those and does not read the registry")]
    public async Task Explicit_contributions_bypass_the_registry()
    {
        var model = Built("things", "0100_seed");
        OrmMigrationRegistry.ResetForTests();
        await using var db = await OpenAsync();

        await db.MigrateAsync(model.Contributions);

        Assert.Equal(["seeded"], await ColumnAsync(db, "SELECT name FROM things"));
        Assert.Empty(OrmMigrationRegistry.Tokens);
    }
}
