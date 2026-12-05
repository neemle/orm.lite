using System.Data.Common;

namespace Neemle.OrmLite.Tests.Unit.Exclusive;

// AC-141-08 at the unit tier: what each provider writes for the enter and exit of an exclusive scope and how it names a
// database. The PostgreSQL texts are written out here, not derived from the constant the provider holds: a test that read
// the key from the code under test would pass whatever the key was.
public sealed class ExclusiveRenderTests
{
    private sealed class ConnectionStringOnly(string connectionString) : DbDataSource
    {
        public override string ConnectionString => connectionString;

        protected override DbConnection CreateDbConnection() => throw new NotSupportedException();
    }

    private static string? Key(string connectionString) =>
        Postgres.PostgresProvider.Instance.DatabaseKeyOf(new ConnectionStringOnly(connectionString));

    [Fact(DisplayName = "PostgreSQL enters with pg_advisory_lock and leaves with pg_advisory_unlock on the reserved key" +
        " 5715715867062846284 (the text ORMLEXCL)")]
    public void Postgres_enter_and_exit()
    {
        var port = (IMaintenanceProvider)Postgres.PostgresProvider.Instance;

        Assert.Equal("SELECT pg_advisory_lock(5715715867062846284)", port.RenderExclusiveEnter()!.Trim());
        Assert.Equal("SELECT pg_advisory_unlock(5715715867062846284)", port.RenderExclusiveExit()!.Trim());
        Assert.Equal(0x4F524D4C4558434CL, 5715715867062846284L);
        Assert.Equal("ORMLEXCL", System.Text.Encoding.ASCII.GetString(
            [0x4F, 0x52, 0x4D, 0x4C, 0x45, 0x58, 0x43, 0x4C]));
    }

    [Fact(DisplayName = "the reserved key is not the key of the migration lock, whose text is read from the planner")]
    public void Reserved_key_differs_from_the_migration_lock()
    {
        var migration = Postgres.PostgresProvider.Instance.Planner!.PlanRun(Postgres.PostgresProvider.Instance)
            .Acquire.Single().Text.Trim();
        var enter = ((IMaintenanceProvider)Postgres.PostgresProvider.Instance).RenderExclusiveEnter()!.Trim();

        Assert.Equal("SELECT pg_advisory_lock(727274)", migration);
        Assert.NotEqual(migration, enter);
    }

    [Fact(DisplayName = "SQLite has no cross-process lock: it renders no enter and no exit")]
    public void Sqlite_renders_nothing()
    {
        var port = (IMaintenanceProvider)Sqlite.SqliteProvider.Instance;

        Assert.Null(port.RenderExclusiveEnter());
        Assert.Null(port.RenderExclusiveExit());
    }

    [Theory(DisplayName = "PostgreSQL names a database length:host:port/database (the host's length first, so no host can run " +
        "into the port or the database) with the host lower-cased and the port 5432 when none is given")]
    [InlineData("Host=DB.Example;Port=5433;Database=App;Username=u", "10:db.example:5433/App")]
    [InlineData("Host=db.example;Database=App", "10:db.example:5432/App")]
    [InlineData("Host=127.0.0.1;Port=55433;Username=Postgres", "9:127.0.0.1:55433/Postgres")]
    [InlineData("Host=h;Database=d;Password=hunter2;Username=u", "1:h:5432/d")]
    [InlineData("Host=h;Username=u", "1:h:5432/u")]
    [InlineData("Host=h", "1:h:5432/\0")]
    [InlineData("Host=H;Port=5432", "1:h:5432/\0")]
    [InlineData("Host=h;Username=", "1:h:5432/\0")]
    [InlineData("Host=h;Database=", "1:h:5432/\0")]
    public void Postgres_database_key(string connectionString, string expected)
    {
        var key = Key(connectionString);

        Assert.Equal(expected, key);
        Assert.DoesNotContain("hunter2", key, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "PostgreSQL names no database when the host is missing or the connection string does not " +
        "parse, which gives the data source a gate of its own")]
    [InlineData("Database=d")]
    [InlineData("Host=;Database=d")]
    [InlineData("Host=h;Port=not-a-port;Database=d")]
    [InlineData("this is not a connection string")]
    [InlineData("")]
    public void Postgres_database_key_is_null(string connectionString) => Assert.Null(Key(connectionString));

    [Fact(DisplayName = "PostgreSQL names a connection string that omits Username and Database by one fixed marker, " +
        "a single NUL after the slash, which no database or user name can be and so no named key equals")]
    public void Postgres_default_identity_marker_differs_from_every_named_key()
    {
        var marker = Key("Host=h");

        Assert.Equal("1:h:5432/\0", marker);
        Assert.NotEqual(marker, Key("Host=h;Database=x"));
        Assert.NotEqual(marker, Key("Host=h;Username=x"));
        Assert.NotEqual(marker, Key("Host=h;Database=*"));
        Assert.NotEqual(marker, Key("Host=h;Port=5433"));
    }

    [Theory(DisplayName = "SQLite names a shared in-memory database by its name and a private one by nothing, so a private" +
        " database gets a gate of its own")]
    [InlineData("Data Source=exclusive-a;Mode=Memory;Cache=Shared", "memory:exclusive-a")]
    [InlineData("Data Source=:memory:", null)]
    public void Sqlite_memory_database_key(string connectionString, string? expected) =>
        Assert.Equal(expected, Sqlite.SqliteProvider.Instance.DatabaseKeyOf(new ConnectionStringOnly(connectionString)));

    [Fact(DisplayName = "a provider that does not override DatabaseKeyOf names no database")]
    public void Default_names_nothing() =>
        Assert.Null(((ISqlProvider)new Maintenance.PortlessProvider()).DatabaseKeyOf(new ConnectionStringOnly("x")));
}
