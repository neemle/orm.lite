using System;
using System.Data.Common;
using System.Threading.Tasks;
using Neemle.OrmLite;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.Query;

public sealed class SqliteEqualsIgnoreCaseTests : IAsyncLifetime
{
    private static readonly Guid Lower = Guid.NewGuid();
    private static readonly Guid Mixed = Guid.NewGuid();
    private static readonly Guid Wildcard = Guid.NewGuid();

    private SqliteConnection _connection = null!;
    private OrmContext _ctx = null!;

    public async Task InitializeAsync()
    {
        _connection = new SqliteConnection("Data Source=:memory:");
        await _connection.OpenAsync();
        await using (var create = _connection.CreateCommand())
        {
            create.CommandText = "CREATE TABLE fixture_widgets (id TEXT PRIMARY KEY, name TEXT NOT NULL, rank INTEGER NOT NULL)";
            await create.ExecuteNonQueryAsync();
        }

        await SeedAsync(Lower, "a@example.test", 1);
        await SeedAsync(Mixed, "Bob@Acme.test", 2);
        await SeedAsync(Wildcard, "ab@example.test", 3);

        OrmMeta.Register<FixtureWidget>("fixture_widgets", Col, new[] { "id", "name", "rank" });
        _ctx = TestContext.Of(new NeverUsedDataSource(), FixtureProvider.Instance);
    }

    public async Task DisposeAsync() => await _connection.DisposeAsync();

    [Fact(DisplayName = "Db.EqualsIgnoreCase matches the one row whatever the case on either side, and a wildcard character in the value is literal")]
    public async Task Matches_across_case_and_treats_wildcards_as_text()
    {
        Assert.Equal(Lower, Assert.Single(await Query().Where(w => Db.EqualsIgnoreCase(w.Name, "A@EXAMPLE.TEST")).ToListAsync()).Id);
        Assert.Equal(Mixed, Assert.Single(await Query().Where(w => Db.EqualsIgnoreCase(w.Name, "bob@acme.test")).ToListAsync()).Id);
        Assert.Equal(Mixed, Assert.Single(await Query().Where(w => Db.EqualsIgnoreCase(w.Name, "BOB@ACME.TEST")).ToListAsync()).Id);

        Assert.Empty(await Query().Where(w => Db.EqualsIgnoreCase(w.Name, "a_@example.test")).ToListAsync());
        Assert.Empty(await Query().Where(w => Db.EqualsIgnoreCase(w.Name, "%@example.test")).ToListAsync());
        Assert.Empty(await Query().Where(w => Db.EqualsIgnoreCase(w.Name, "absent@example.test")).ToListAsync());
    }

    [Fact(DisplayName = "Db.EqualsIgnoreCase with a null value matches no row")]
    public async Task A_null_value_matches_nothing()
    {
        string? none = null;

        Assert.Empty(await Query().Where(w => Db.EqualsIgnoreCase(w.Name, none)).ToListAsync());
    }

    private Query<FixtureWidget> Query() => new Query<FixtureWidget>(_ctx, Map).On(_connection);

    private async Task SeedAsync(Guid id, string name, int rank)
    {
        await using var insert = _connection.CreateCommand();
        insert.CommandText = "INSERT INTO fixture_widgets (id, name, rank) VALUES ($id, $name, $rank)";
        insert.Parameters.AddWithValue("$id", id);
        insert.Parameters.AddWithValue("$name", name);
        insert.Parameters.AddWithValue("$rank", rank);
        await insert.ExecuteNonQueryAsync();
    }

    private static string Col(string member) => member switch
    {
        nameof(FixtureWidget.Id) => "id",
        nameof(FixtureWidget.Name) => "name",
        nameof(FixtureWidget.Rank) => "rank",
        _ => throw new ArgumentOutOfRangeException(nameof(member), member, "Unknown FixtureWidget member."),
    };

    private static FixtureWidget Map(DbDataReader r) => new(r.GetGuid(0), r.GetString(1), r.GetInt32(2));
}
