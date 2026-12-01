// Provenance (ORML-141, FULL, round 1): reviewer-authored test source, placed unchanged except this header and the Skip
// constant with its use. Identical_postgres_defaults_share_a_gate is HELD (section 803.8) and allow-listed in
// tests/unit-allowlist.txt: passing it amends the recorded TL ruling that an empty part gives a null key; ORML-374 owes it.
// The other two tests of this class are not held: they FAIL at 7604eea and DEV fixes the implementation.
using System.Data.Common;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Exclusive;

public sealed class AttackDatabaseIdentityTests
{
    private const string Held = "HELD (section 803.8): ORML-374 owes a PostgreSQL database key for a connection string that "
        + "omits Username and Database (ORML-141 FULL round 1, finding L8).";

    private sealed class TextSource(string text) : DbDataSource
    {
        public override string ConnectionString => text;

        protected override DbConnection CreateDbConnection() =>
            throw new NotSupportedException("Identity parsing only.");
    }

    private sealed class IdentityPort(string id, Func<string?> key)
        : ISqlProvider, IMaintenanceProvider
    {
        public string Id => id;

        public CapabilitySet Capabilities => CapabilitySet.Everything();

        public ISerializer CreateSerializer() =>
            PostgresProvider.Instance.CreateSerializer();

        public string? DatabaseKeyOf(DbDataSource source) => key();

        public string? RenderExclusiveEnter() => null;

        public string? RenderExclusiveExit() => null;
    }

    private static OrmContext ContextFor(string id, Func<string?> key)
    {
        var rig = GateRig.Of();
        var provider = new IdentityPort(id, key);
        var source = new GatedDataSource(
            provider, rig.Request, rig.Background, rig.Ops);
        return new OrmContext(source, provider);
    }

    private static string? PgKey(string text)
    {
        using var source = new TextSource(text);
        return PostgresProvider.Instance.DatabaseKeyOf(source);
    }

    private static string? SqliteKey(string text)
    {
        using var source = new TextSource(text);
        return SqliteProvider.Instance.DatabaseKeyOf(source);
    }

    private static async Task AssertIndependentAsync(
        OrmContext holder, OrmContext other)
    {
        var scope = await holder.Maintenance.AcquireExclusiveAsync(
            new ExclusiveRequest { Timeout = TimeSpan.FromSeconds(2) }).Within();

        Task<DbConnection>? opening = null;
        try
        {
            opening = other.DataSource.OpenConnectionAsync().AsTask();

            // All connection doubles open synchronously. A pending task here is
            // an unintended database-gate wait, not connection establishment.
            Assert.True(opening.IsCompletedSuccessfully,
                "An exclusive scope on a different database blocked this open.");
        }
        finally
        {
            await scope.DisposeAsync().AsTask().Within();

            if (opening is not null)
            {
                var connection = await opening.Within();
                await connection.DisposeAsync().AsTask().Within();
            }
        }
    }

    [Fact]
    public async Task Postgres_and_sqlite_do_not_share_a_registry_namespace()
    {
        var name = "d_" + Guid.NewGuid().ToString("N");
        var postgres = ContextFor("postgres",
            () => PgKey("Host=memory;Port=5432;Database=" + name));
        var sqlite = ContextFor("sqlite",
            () => SqliteKey(
                "Data Source=5432/" + name + ";Mode=Memory;Cache=Shared"));

        await AssertIndependentAsync(postgres, sqlite).Within();
    }

    [Fact(Skip = Held)]
    public async Task Identical_postgres_defaults_share_a_gate()
    {
        const string text = "Host=default-user-review.invalid";
        var first = ContextFor("postgres", () => PgKey(text));
        var second = ContextFor("postgres", () => PgKey(text));

        var scope = await first.Maintenance.AcquireExclusiveAsync(
            new ExclusiveRequest { Timeout = TimeSpan.FromSeconds(2) }).Within();
        Task<DbConnection>? opening = null;

        try
        {
            opening = second.DataSource.OpenConnectionAsync().AsTask();
            await Wait.StaysPending(opening);
        }
        finally
        {
            await scope.DisposeAsync().AsTask().Within();

            if (opening is not null)
            {
                var connection = await opening.Within();
                await connection.DisposeAsync().AsTask().Within();
            }
        }
    }

    [Fact]
    public async Task Postgres_tuple_delimiters_cannot_merge_distinct_databases()
    {
        var suffix = Guid.NewGuid().ToString("N");
        var first = ContextFor("postgres", () => PgKey(
            "Host=/tmp/orm-review/a;Port=5432;Database=x:5432/d_" + suffix));
        var second = ContextFor("postgres", () => PgKey(
            "Host=/tmp/orm-review/a:5432/x;Port=5432;Database=d_" + suffix));

        await AssertIndependentAsync(first, second).Within();
    }
}
