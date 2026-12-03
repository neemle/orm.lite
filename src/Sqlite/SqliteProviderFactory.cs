using System.Data.Common;
using Microsoft.Data.Sqlite;
using Neemle.OrmLite.Sql;

namespace Neemle.OrmLite.Sqlite;

public sealed partial class SqliteProviderFactory : IProviderFactory
{
    public static readonly SqliteProviderFactory Instance = new();

    public string Id => "sqlite";

    public static void Register() => ProviderRegistry.Register(Instance);

    public ISqlProvider CreateProvider(OrmLiteOptions options) => new SqliteProvider(BusyTimeoutOf(options));

    public DbDataSource CreateDataSource(OrmLiteOptions options, DbLaneKind lane) =>
        new SqliteDataSource(ConnectionStringOf(options), SqliteProvider.MinimumVersion);

    // One connection per database file, whatever the lane: SQLite pools without a size limit and a file has one writer, so
    // the admission queue is what keeps the connections to one file in order (user decision: one connection with a queue).
    public int? DefaultMaxActive(DbDataSource source) => 1;

    public bool AdmissionPerDatabase => true;

    public async Task InitializeAsync(OrmLiteOptions options, DbDataSource source, CancellationToken ct)
    {
        if (SqliteDatabaseKey.Of(source) is null) return;
        // The switch runs on a connection outside the pool: a pooled connection that switched a new file to WAL made the
        // first TRUNCATE checkpoint report busy while another connection held the log (ORML-154). Ordinary leases keep
        // the pool settings of the connection string.
        await using var connection = source.CreateConnection();
        connection.ConnectionString = Unpooled(connection.ConnectionString);
        await connection.OpenAsync(ct);
        await using var command = connection.CreateCommand();
        command.CommandText = new SqlWriter().Atom("PRAGMA").Atom("journal_mode").Atom("=").Atom("WAL").ToString();
        await command.ExecuteScalarAsync(ct);
    }

    private static string Unpooled(string connectionString) =>
        new SqliteConnectionStringBuilder(connectionString) { Pooling = false }.ConnectionString;

    internal static TimeSpan BusyTimeoutOf(OrmLiteOptions options)
    {
        // The driver defines the wait for a busy database as the command timeout too (Default Timeout), so
        // CommandTimeoutSeconds sets the same one value as BusyTimeoutSeconds, and both together are refused.
        if (options.CommandTimeoutSeconds is { } command)
        {
            if (options.BusyTimeoutSeconds is not null)
                throw new InvalidOperationException(
                    "OrmLite:CommandTimeoutSeconds and OrmLite:BusyTimeoutSeconds both set the one Default Timeout "
                    + "of a SQLite connection; set only one.");
            if (command < 1)
                throw new InvalidOperationException(
                    $"OrmLite:CommandTimeoutSeconds is {command}, and a timeout below one second is refused: "
                    + "0 makes SQLite wait forever on a busy database.");
            return TimeSpan.FromSeconds(command);
        }
        if (options.BusyTimeoutSeconds is not { } seconds) return SqliteProvider.DefaultBusyTimeout;
        if (seconds < 1)
            throw new InvalidOperationException(
                $"OrmLite:BusyTimeoutSeconds is {seconds}, and a timeout below one second is refused: 0 makes SQLite wait forever on a busy database.");
        return TimeSpan.FromSeconds(seconds);
    }

    internal static string ConnectionStringOf(OrmLiteOptions options)
    {
        if (!string.IsNullOrWhiteSpace(options.Url)) UrlSettings.RefuseBeside(options);
        Refuse(options.Host, nameof(options.Host));
        Refuse(options.Port, nameof(options.Port));
        Refuse(options.Database, nameof(options.Database));
        Refuse(options.Username, nameof(options.Username));
        Refuse(options.Password, nameof(options.Password));
        Refuse(options.MaxPoolSize, nameof(options.MaxPoolSize));
        Refuse(options.MinPoolSize, nameof(options.MinPoolSize));
        Refuse(options.ApplicationName, nameof(options.ApplicationName));
        var builder = BaseBuilder(options);
        var given = Keywords(builder.ConnectionString);
        if (!given.Contains("foreignkeys")) builder.ForeignKeys = true;
        if (!given.Contains("recursivetriggers")) builder.RecursiveTriggers = true;
        if (!given.Contains("defaulttimeout") && !given.Contains("commandtimeout"))
            builder.DefaultTimeout = (int)BusyTimeoutOf(options).TotalSeconds;
        else if (options.CommandTimeoutSeconds is not null)
            throw new InvalidOperationException(
                "OrmLite:CommandTimeoutSeconds is set and the ConnectionString carries a Default Timeout as well; "
                + "set it in one place.");
        if (options.Pooling is { } pooling) builder.Pooling = pooling;
        return builder.ConnectionString;
    }

    // The connection the options start from: the URL, or the connection string, or the path.
    private static SqliteConnectionStringBuilder BaseBuilder(OrmLiteOptions options)
    {
        if (!string.IsNullOrWhiteSpace(options.Url)) return SqliteUrl.Parse(options.Url);
        return string.IsNullOrWhiteSpace(options.ConnectionString)
            ? new SqliteConnectionStringBuilder
            {
                DataSource = RequirePath(options), Mode = SqliteOpenMode.ReadWriteCreate,
            }
            : new SqliteConnectionStringBuilder(options.ConnectionString);
    }

    private static HashSet<string> Keywords(string connectionString) =>
        new DbConnectionStringBuilder { ConnectionString = connectionString }.Keys.Cast<string>()
            .Select(key => string.Concat(key.Where(c => c != ' ')).ToLowerInvariant())
            .ToHashSet(StringComparer.Ordinal);

    private static string RequirePath(OrmLiteOptions options) =>
        string.IsNullOrWhiteSpace(options.Path)
            ? throw new InvalidOperationException("provider 'sqlite' needs OrmLite:Path (the database file) or OrmLite:ConnectionString.")
            : options.Path;

    private static void Refuse(object? value, string option)
    {
        if (value is not null)
            throw new InvalidOperationException($"OrmLite:{option} does not apply to provider 'sqlite'; remove it.");
    }
}
