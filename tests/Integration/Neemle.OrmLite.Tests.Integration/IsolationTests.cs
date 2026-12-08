using System.Data;
using Microsoft.Data.Sqlite;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration;

// ORML-129 on a real PostgreSQL: the level chosen for a unit of work is the one the server runs, read back with
// current_setting('transaction_isolation') inside the unit; an unsupported level is refused before any connection.
public sealed class PostgresIsolationTests
{
    [SkippableTheory(DisplayName = "the unit of work runs at the chosen level on the server")]
    [InlineData(IsolationLevel.ReadCommitted, "read committed")]
    [InlineData(IsolationLevel.RepeatableRead, "repeatable read")]
    [InlineData(IsolationLevel.Serializable, "serializable")]
    public async Task The_server_runs_the_chosen_level(IsolationLevel level, string expected)
    {
        await using var server = PostgresServer.Require();
        await using var context = await OpenAsync(await server.CreateDatabaseAsync());

        await using var unit = await UnitOfWork.BeginAsync(context, level);

        Assert.Equal(expected, await IsolationOf(unit));
    }

    [SkippableFact(DisplayName = "the default begin keeps the server's default level, and a committed unit's write is kept while a disposed one is rolled back")]
    public async Task Default_and_outcomes()
    {
        await using var server = PostgresServer.Require();
        var database = await server.CreateDatabaseAsync();
        await PostgresServer.ExecAsync(database, "CREATE TABLE items (v text)");
        await using var context = await OpenAsync(database);

        await using (var unit = await UnitOfWork.BeginAsync(context))
            Assert.Equal("read committed", await IsolationOf(unit));
        await using (var unit = await UnitOfWork.BeginAsync(context, IsolationLevel.RepeatableRead))
        {
            await Exec(unit, "INSERT INTO items VALUES ('kept')");
            await unit.CommitAsync();
        }
        await using (var unit = await UnitOfWork.BeginAsync(context, IsolationLevel.Serializable))
            await Exec(unit, "INSERT INTO items VALUES ('dropped')");

        await using var read = await context.DataSource.OpenConnectionAsync();
        await using var command = read.CreateCommand();
        command.CommandText = "SELECT string_agg(v, ',') FROM items";
        Assert.Equal("kept", await command.ExecuteScalarAsync());
    }

    [SkippableTheory(DisplayName = "ReadUncommitted and Snapshot are refused on PostgreSQL, and invalid levels are refused, before any connection")]
    [InlineData(IsolationLevel.ReadUncommitted)]
    [InlineData(IsolationLevel.Snapshot)]
    [InlineData(IsolationLevel.Chaos)]
    public async Task Refused_levels(IsolationLevel level)
    {
        await using var server = PostgresServer.Require();
        await using var context = await OpenAsync(await server.CreateDatabaseAsync());

        var refusal = await Record.ExceptionAsync(() => UnitOfWork.BeginAsync(context, level));

        Assert.True(refusal is CapabilityNotSupportedException or ArgumentOutOfRangeException, refusal?.ToString());
        await using var unit = await UnitOfWork.BeginAsync(context, IsolationLevel.Serializable);
        Assert.Equal("serializable", await IsolationOf(unit));
    }

    [SkippableFact(DisplayName = "a provider that lists no levels of its own hands every level to the driver as it is")]
    public async Task A_third_provider_leaves_the_level_to_the_driver()
    {
        await using var server = PostgresServer.Require();
        await using var source = Npgsql.NpgsqlDataSource.Create(await server.CreateDatabaseAsync());
        var context = new OrmContext(source, new ThirdProvider());

        await using var unit = await UnitOfWork.BeginAsync(context, IsolationLevel.Snapshot);

        Assert.Equal("repeatable read", await IsolationOf(unit));
    }

    [SkippableFact(DisplayName = "a provider stating TransactionIsolation=None is refused a level; its default begin still works")]
    public async Task A_provider_without_the_capability_is_refused()
    {
        await using var server = PostgresServer.Require();
        await using var source = Npgsql.NpgsqlDataSource.Create(await server.CreateDatabaseAsync());
        var context = new OrmContext(source, new NoIsolationProvider());

        var refusal = await Assert.ThrowsAsync<CapabilityNotSupportedException>(() =>
            UnitOfWork.BeginAsync(context, IsolationLevel.Serializable));

        Assert.Equal(Capability.TransactionIsolation, refusal.Capability);
        await using var unit = await UnitOfWork.BeginAsync(context);
        Assert.Equal("read committed", await IsolationOf(unit));
    }

    internal static Task<OrmContext> OpenAsync(string database)
    {
        PostgresProviderFactory.Register();
        return OrmLite.OpenAsync(OrmLiteOptions.FromConnectionString("postgres", database));
    }

    private static async Task<string?> IsolationOf(UnitOfWork unit)
    {
        await using var command = unit.Connection.CreateCommand();
        command.Transaction = unit.Transaction;
        command.CommandText = "SELECT current_setting('transaction_isolation')";
        return (string?)await command.ExecuteScalarAsync();
    }

    internal static async Task Exec(UnitOfWork unit, string sql)
    {
        await using var command = unit.Connection.CreateCommand();
        command.Transaction = unit.Transaction;
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }
}

// ORML-129 on a real SQLite file: Serializable is the one level SQLite runs as itself; the unit begins with it, holds
// the writer, and commits; the other levels are refused before any connection.
[Collection(SqlitePoolCollection.Name)]
public sealed class SqliteIsolationTests : IDisposable
{
    private readonly SqliteFiles _files = new();

    [Fact(DisplayName = "a Serializable unit begins on SQLite, reads with read_uncommitted off, and its commit is kept")]
    public async Task Serializable_begins_and_commits()
    {
        var path = _files.Path("iso.db");
        await using var context = await OpenAsync(path);
        await using (var create = await context.DataSource.OpenConnectionAsync())
            await SqliteFiles.ExecAsync(create, "CREATE TABLE items (v TEXT)");

        await using (var unit = await UnitOfWork.BeginAsync(context, IsolationLevel.Serializable))
        {
            Assert.Equal(IsolationLevel.Serializable, unit.Transaction.IsolationLevel);
            await using var pragma = unit.Connection.CreateCommand();
            pragma.Transaction = unit.Transaction;
            pragma.CommandText = "PRAGMA read_uncommitted";
            Assert.Equal(0L, await pragma.ExecuteScalarAsync());
            await PostgresIsolationTests.Exec(unit, "INSERT INTO items VALUES ('kept')");
            await unit.CommitAsync();
        }
        await using (var unit = await UnitOfWork.BeginAsync(context))
            await PostgresIsolationTests.Exec(unit, "INSERT INTO items VALUES ('dropped')");

        await using var check = new SqliteConnection("Data Source=" + path + ";Pooling=False");
        await check.OpenAsync();
        Assert.Equal("kept", await SqliteFiles.ScalarAsync(check, "SELECT group_concat(v) FROM items"));
    }

    [Theory(DisplayName = "SQLite refuses the levels it would run as Serializable or not at all")]
    [InlineData(IsolationLevel.ReadUncommitted)]
    [InlineData(IsolationLevel.ReadCommitted)]
    [InlineData(IsolationLevel.RepeatableRead)]
    [InlineData(IsolationLevel.Snapshot)]
    public async Task Other_levels_are_refused(IsolationLevel level)
    {
        await using var context = await OpenAsync(_files.Path("refuse.db"));

        var refusal = await Assert.ThrowsAsync<CapabilityNotSupportedException>(() => UnitOfWork.BeginAsync(context, level));

        Assert.Equal("sqlite", refusal.Provider);
    }

    [Fact(DisplayName = "an undefined level is refused")]
    public async Task Undefined_level_is_refused()
    {
        await using var context = await OpenAsync(_files.Path("undefined.db"));

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => UnitOfWork.BeginAsync(context, IsolationLevel.Unspecified));
    }

    private static Task<OrmContext> OpenAsync(string path)
    {
        SqliteProviderFactory.Register();
        return OrmLite.OpenAsync(new OrmLiteOptions { Provider = "sqlite", Path = path });
    }

    public void Dispose() => _files.Dispose();
}

// A provider that overrides nothing of the transaction surface: the default port of ISqlProvider.
internal sealed class ThirdProvider : ISqlProvider
{
    public string Id => "third";

    public CapabilitySet Capabilities { get; } = TestCapabilities.All(Support.Native);

    public ISerializer CreateSerializer() => PostgresProvider.Instance.CreateSerializer();
}

// A provider that states TransactionIsolation=None and keeps the default level list of ISqlProvider.
internal sealed class NoIsolationProvider : ISqlProvider
{
    public string Id => "no-isolation";

    public CapabilitySet Capabilities { get; } =
        TestCapabilities.All(Support.Native).With(Capability.TransactionIsolation, Support.None);

    public ISerializer CreateSerializer() => PostgresProvider.Instance.CreateSerializer();
}
