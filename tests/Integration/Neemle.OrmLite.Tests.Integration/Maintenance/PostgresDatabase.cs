using System.Collections.Concurrent;
using System.Data.Common;
using System.Globalization;
using System.Security.Cryptography;
using Microsoft.Data.Sqlite;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Npgsql;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.Maintenance;

// A throwaway PostgreSQL database for one test, opened through OrmLite.OpenAsync with a recording sink.
internal sealed class PostgresDatabase : IAsyncDisposable
{
    private readonly string _database;

    private PostgresDatabase(string database, string connectionString, MaintenanceSink sink, OrmContext context)
    {
        _database = database;
        ConnectionString = connectionString;
        Sink = sink;
        Context = context;
    }

    private static string Server => Environment.GetEnvironmentVariable(PostgresFactAttribute.Variable)
        ?? throw new InvalidOperationException("set " + PostgresFactAttribute.Variable);

    internal string ConnectionString { get; }

    internal MaintenanceSink Sink { get; }

    internal OrmContext Context { get; }

    internal OrmMaintenance Maintenance => Context.Maintenance;

    internal static async Task<PostgresDatabase> CreateAsync()
    {
        var database = "ormlite_maint_" + Guid.NewGuid().ToString("N");
        await using (var admin = new NpgsqlConnection(Server))
        {
            await admin.OpenAsync();
            await Sql.ExecAsync(admin, "CREATE DATABASE \"" + database + "\"");
        }
        PostgresProviderFactory.Register();
        var connectionString = new NpgsqlConnectionStringBuilder(Server) { Database = database }.ConnectionString;
        var sink = new MaintenanceSink();
        var options = new OrmLiteOptions { Provider = "postgres", ConnectionString = connectionString };
        options.Diagnostics.Sink = sink;
        options.Diagnostics.StatementLevel = OrmLogLevel.Information;
        return new PostgresDatabase(database, connectionString, sink, await OrmLite.OpenAsync(options));
    }

    internal async Task<NpgsqlConnection> RawAsync()
    {
        var connection = new NpgsqlConnection(ConnectionString);
        await connection.OpenAsync();
        return connection;
    }

    internal async Task ExecAsync(string sql)
    {
        await using var connection = await RawAsync();
        await Sql.ExecAsync(connection, sql);
    }

    internal async Task<long> LongAsync(string sql)
    {
        await using var connection = await RawAsync();
        return await Sql.LongAsync(connection, sql);
    }

    internal async Task<List<string>> DumpAsync(string sql)
    {
        await using var connection = await RawAsync();
        return await Sql.DumpAsync(connection, sql);
    }

    internal Task<long> RelFileNodeAsync(string relation) =>
        LongAsync("SELECT relfilenode FROM pg_class WHERE relname = '" + relation + "'");

    internal (OrmMaintenance Maintenance, OpenCountingDataSource Source) Counting()
    {
        var source = new OpenCountingDataSource(Context.DataSource);
        return (new OrmContext(source, Context.Provider).Maintenance, source);
    }

    public async ValueTask DisposeAsync()
    {
        await Context.DisposeAsync();
        NpgsqlConnection.ClearAllPools();
        await using var admin = new NpgsqlConnection(Server);
        await admin.OpenAsync();
        await Sql.ExecAsync(admin, "DROP DATABASE IF EXISTS \"" + _database + "\" WITH (FORCE)");
    }
}
