using System.Data.Common;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Npgsql;
using Neemle.OrmLite.Tests.Graph;
using Neemle.OrmLite.Tests.Graph.Security;

namespace Neemle.OrmLite.Tests.Integration.Graph.Security;

internal sealed class SecurityDatabase : IAsyncDisposable
{
    private readonly DbDataSource _raw;
    private readonly OrmContext _opened;
    private readonly NpgsqlDataSource? _admin;
    private readonly string _storage;
    internal SecuritySink Sink { get; }
    internal SecuritySource Source { get; }
    internal OrmContext Context { get; }
    internal string PrivateConfiguration { get; private init; } = "";

    private SecurityDatabase(DbDataSource raw, OrmContext opened, SecuritySink sink, string storage,
        NpgsqlDataSource? admin)
    {
        _raw = raw;
        _opened = opened;
        _admin = admin;
        _storage = storage;
        Sink = sink;
        Source = new SecuritySource(opened.DataSource);
        Context = new OrmContext(Source, opened.Provider);
        SecurityModel.Register();
        SecurityModel.MappedRoots = 0;
    }

    internal static async Task<SecurityDatabase> SqliteAsync(bool logParameters)
    {
        var directory = Path.Combine(Path.GetTempPath(), SecurityModel.Credential + "_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        SqliteProviderFactory.Register();
        var options = new OrmLiteOptions
            { Provider = "sqlite", Path = Path.Combine(directory, "fixture.db"), Pooling = false };
        var raw = SqliteProviderFactory.Instance.CreateDataSource(options, DbLaneKind.Request);
        var sink = new SecuritySink();
        var opened = await OpenAsync(options, sink, logParameters);
        var result = new SecurityDatabase(raw, opened, sink, directory, null) { PrivateConfiguration = options.Path! };
        await SecuritySeed.CreateAsync(result._raw);
        return result;
    }

    internal static async Task<SecurityDatabase> PostgresAsync(bool logParameters)
    {
        var server = Environment.GetEnvironmentVariable("ORMLITE_TEST_POSTGRES")!;
        var admin = NpgsqlDataSource.Create(server);
        var name = "sec108_" + Guid.NewGuid().ToString("N");
        await using (var command = admin.CreateCommand("CREATE DATABASE \"" + name + "\""))
            await command.ExecuteNonQueryAsync();
        var connection = new NpgsqlConnectionStringBuilder(server)
            { Database = name, Password = SecurityModel.Credential, Pooling = false };
        PostgresProviderFactory.Register();
        var options = new OrmLiteOptions
            { Provider = "postgres", ConnectionString = connection.ConnectionString, Pooling = false };
        var sink = new SecuritySink();
        var opened = await OpenAsync(options, sink, logParameters);
        var result = new SecurityDatabase(NpgsqlDataSource.Create(connection.ConnectionString), opened, sink, name,
            admin) { PrivateConfiguration = connection.ConnectionString };
        await SecuritySeed.CreateAsync(result._raw);
        return result;
    }

    private static async Task<OrmContext> OpenAsync(OrmLiteOptions options, SecuritySink sink, bool logParameters)
    {
        options.Diagnostics.Sink = sink;
        options.Diagnostics.StatementLevel = OrmLogLevel.Debug;
        options.Diagnostics.LogParameters = logParameters;
        options.Diagnostics.ParameterMaxLength = 256;
        var opened = await IntegrationAdmission.OpenAsync(options);
        sink.Statements.Clear();
        sink.Transactions.Clear();
        return opened;
    }

    internal async Task AssertWitnessAsync()
    {
        await using var command = _raw.CreateCommand("SELECT marker FROM sec108_witness");
        Xunit.Assert.Equal("alive", await command.ExecuteScalarAsync());
    }

    public async ValueTask DisposeAsync()
    {
        await Context.DisposeAsync();
        await Context.DataSource.DisposeAsync();
        await _opened.DisposeAsync();
        await _raw.DisposeAsync();
        if (_admin is null) { Directory.Delete(_storage, true); return; }
        try
        {
            await using var command = _admin.CreateCommand("DROP DATABASE \"" + _storage + "\" WITH (FORCE)");
            await command.ExecuteNonQueryAsync();
        }
        finally { await _admin.DisposeAsync(); }
    }
}
