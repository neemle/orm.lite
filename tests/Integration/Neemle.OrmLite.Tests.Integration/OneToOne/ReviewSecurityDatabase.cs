using Neemle.OrmLite.Tests.ForeignKeys;
using Neemle.OrmLite.Tests.Graph.Security;
using Neemle.OrmLite.Postgres;
using Npgsql;

namespace Neemle.OrmLite.Tests.Integration.OneToOne;

internal sealed class ReviewSecurityDatabase : IAsyncDisposable
{
    private readonly ForeignKeyDatabase _database;
    private readonly OrmContext _gated;
    internal OrmContext Context { get; }
    internal SecuritySource Source { get; }
    internal SecuritySink Sink { get; }
    internal bool ParametersDefaultOff { get; }
    internal ForeignKeyDatabase Raw => _database;

    private ReviewSecurityDatabase(ForeignKeyDatabase database, OrmContext gated, SecuritySink sink,
        bool parametersDefaultOff)
    {
        _database = database;
        _gated = gated;
        Sink = sink;
        ParametersDefaultOff = parametersDefaultOff;
        Source = new SecuritySource(gated.DataSource);
        Context = new OrmContext(Source, gated.Provider);
    }

    internal static async Task<ReviewSecurityDatabase> OpenAsync(string provider)
    {
        var database = provider == "sqlite"
            ? await ForeignKeyDatabase.SqliteAsync() : await ForeignKeyDatabase.PostgresAsync();
        var sink = new SecuritySink();
        var options = new OrmLiteOptions
            { Provider = provider, ConnectionString = await ConnectionStringAsync(database, provider) };
        options.Diagnostics.Sink = sink;
        options.Diagnostics.StatementLevel = OrmLogLevel.Debug;
        var parametersDefaultOff = !options.Diagnostics.LogParameters;
        options.Diagnostics.LogParameters = true;
        if (provider == "postgres") PostgresProviderFactory.Register();
        return new(database, await LegacyAdmission.OpenAsync(options), sink, parametersDefaultOff);
    }

    private static async Task<string> ConnectionStringAsync(ForeignKeyDatabase database, string provider)
    {
        if (provider == "sqlite") return database.Context.DataSource.ConnectionString;
        var server = Environment.GetEnvironmentVariable("ORMLITE_TEST_POSTGRES");
        var name = (string)(await database.ScalarAsync("SELECT current_database()"))!;
        return new NpgsqlConnectionStringBuilder(server) { Database = name }.ConnectionString;
    }

    public async ValueTask DisposeAsync()
    {
        try { await Context.DisposeAsync(); }
        finally { await DisposeSourcesAsync(); }
    }

    private async ValueTask DisposeSourcesAsync()
    {
        try { await Source.DisposeAsync(); }
        finally
        {
            try { await _gated.DisposeAsync(); }
            finally { await _database.DisposeAsync(); }
        }
    }
}
