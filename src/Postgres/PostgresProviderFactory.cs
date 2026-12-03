using System.Data.Common;
using Neemle.OrmLite.Sql;
using Npgsql;

namespace Neemle.OrmLite.Postgres;

public sealed class PostgresProviderFactory : IProviderFactory
{
    public static readonly PostgresProviderFactory Instance = new();

    public string Id => "postgres";

    public static void Register() => ProviderRegistry.Register(Instance);

    public ISqlProvider CreateProvider(OrmLiteOptions options)
    {
        Refuse(options.Path, nameof(options.Path));
        Refuse(options.BusyTimeoutSeconds, nameof(options.BusyTimeoutSeconds));
        return PostgresProvider.Instance;
    }

    public DbDataSource CreateDataSource(OrmLiteOptions options, DbLaneKind lane) =>
        NpgsqlDataSource.Create(ConnectionStringOf(options));

    // The exclusive scope's own session: the lane's connection string with the pool switched off, so closing the scope's
    // connection ends the physical session and with it every session advisory lock the scope took, however the enter
    // and the exit commands ended. The Pooling option and the pool sizes do not apply to it. Multiplexing needs a pool,
    // so it is switched off here too: the lanes keep the string as it is and the provider refuses Multiplexing there by
    // name, instead of the driver refusing this source first with its own message.
    public DbDataSource? CreateExclusiveDataSource(OrmLiteOptions options)
    {
        var builder = new NpgsqlConnectionStringBuilder(ConnectionStringOf(options)) { Pooling = false, Multiplexing = false };
        return NpgsqlDataSource.Create(builder.ConnectionString);
    }

    // The pool of the data source is the Npgsql pool of its connection string: with the pool on, the library holds at most
    // as many connections as its Maximum Pool Size (the driver's own default, 100, when the string names none), so the
    // driver's wait-then-fail at a full pool never happens for this source; with Pooling=false there is no pool to protect
    // and no default limit. A function of the source's connection string alone, and never a failure: a string that cannot
    // be read gives no limit.
    public int? DefaultMaxActive(DbDataSource source)
    {
        try
        {
            var builder = new NpgsqlConnectionStringBuilder(source.ConnectionString);
            return builder.Pooling && builder.MaxPoolSize >= 1 ? builder.MaxPoolSize : null;
        }
        catch (Exception unreadable) when (unreadable is ArgumentException or FormatException or NotSupportedException
            or InvalidOperationException)
        {
            return null;
        }
    }

    public async Task InitializeAsync(OrmLiteOptions options, DbDataSource source, CancellationToken ct)
    {
        await using var connection = await source.OpenConnectionAsync(ct);
        await PostgresServerVersion.RequireAsync(connection, ct);
    }

    // The replica of OrmContext.ForReads(): the caller's data source as it is, or one opened from the replica connection
    // string (with the Pooling option, as the primary). Nothing connects here; an unavailable replica fails the read.
    public DbDataSource? CreateReplicaDataSource(OrmLiteOptions options)
    {
        if (options.ReplicaDataSource is { } given) return given;
        if (string.IsNullOrWhiteSpace(options.ReplicaConnectionString)) return null;
        var builder = new NpgsqlConnectionStringBuilder(options.ReplicaConnectionString);
        if (options.Pooling is { } pooling) builder.Pooling = pooling;
        return NpgsqlDataSource.Create(builder.ConnectionString);
    }

    internal static string ConnectionStringOf(OrmLiteOptions options)
    {
        Refuse(options.Path, nameof(options.Path));
        Refuse(options.BusyTimeoutSeconds, nameof(options.BusyTimeoutSeconds));
        var builder = BaseBuilder(options);
        if (options.Host is not null) builder.Host = options.Host;
        if (options.Port is { } port) builder.Port = port;
        if (options.Database is not null) builder.Database = options.Database;
        if (options.Username is not null) builder.Username = options.Username;
        if (options.Password is not null) builder.Password = options.Password;
        if (options.Pooling is { } pooling) builder.Pooling = pooling;
        ApplyPool(builder, options);
        ApplySession(builder, options);
        if (string.IsNullOrWhiteSpace(builder.Host))
            throw new InvalidOperationException("provider 'postgres' needs OrmLite:Host (or OrmLite:ConnectionString).");
        return builder.ConnectionString;
    }

    // The connection the options start from: the URL, or the connection string, or nothing.
    private static NpgsqlConnectionStringBuilder BaseBuilder(OrmLiteOptions options)
    {
        if (string.IsNullOrWhiteSpace(options.Url))
            return string.IsNullOrWhiteSpace(options.ConnectionString)
                ? new NpgsqlConnectionStringBuilder()
                : new NpgsqlConnectionStringBuilder(options.ConnectionString);
        UrlSettings.RefuseBeside(options);
        return PostgresUrl.Parse(options.Url);
    }

    // The typed pool options (ApplyPool) and session options (ApplySession). A keyword the connection string already
    // carries is refused rather than overridden (two places for one value leave no honest answer to which wins), and a
    // value that cannot work is refused by its option name here, before the driver would fail at the first connection.
    private static void ApplyPool(NpgsqlConnectionStringBuilder builder, OrmLiteOptions options)
    {
        var given = new DbConnectionStringBuilder { ConnectionString = builder.ConnectionString };
        if (options.MaxPoolSize is { } max)
        {
            RequireUnset(given, PostgresPoolDataLiterals.MaximumPoolSize, nameof(options.MaxPoolSize));
            RequireAtLeast(max, 1, nameof(options.MaxPoolSize));
            builder.MaxPoolSize = max;
        }
        if (options.MinPoolSize is { } min)
        {
            RequireUnset(given, PostgresPoolDataLiterals.MinimumPoolSize, nameof(options.MinPoolSize));
            RequireAtLeast(min, 0, nameof(options.MinPoolSize));
            builder.MinPoolSize = min;
        }
        RequirePool(builder, options);
    }

    private static void ApplySession(NpgsqlConnectionStringBuilder builder, OrmLiteOptions options)
    {
        var given = new DbConnectionStringBuilder { ConnectionString = builder.ConnectionString };
        if (options.ApplicationName is { } name)
        {
            RequireUnset(given, PostgresPoolDataLiterals.ApplicationName, nameof(options.ApplicationName));
            if (string.IsNullOrWhiteSpace(name))
                throw new InvalidOperationException(
                    "OrmLite:ApplicationName is blank; give it a name or remove it.");
            builder.ApplicationName = name;
        }
        if (options.CommandTimeoutSeconds is { } timeout)
        {
            RequireUnset(given, PostgresPoolDataLiterals.CommandTimeout, nameof(options.CommandTimeoutSeconds));
            RequireAtLeast(timeout, 0, nameof(options.CommandTimeoutSeconds));
            builder.CommandTimeout = timeout;
        }
    }

    private static void RequirePool(NpgsqlConnectionStringBuilder builder, OrmLiteOptions options)
    {
        var source = PoolSizeSource(builder, options);
        if (source is null) return;
        if (!builder.Pooling)
            throw new InvalidOperationException(
                $"{source} has no pool to size while pooling is off (Pooling=false); enable pooling or remove it.");
        if (builder.MinPoolSize > builder.MaxPoolSize)
            throw new InvalidOperationException(
                $"OrmLite:MinPoolSize is {builder.MinPoolSize}, above the maximum pool size of "
                + $"{builder.MaxPoolSize} (OrmLite:MaxPoolSize, OrmLite:Url or the ConnectionString); "
                + "the minimum cannot exceed the maximum.");
    }

    // Which option set a pool size (null when none was set through an option or the URL): the sizes of a plain
    // ConnectionString stay the driver's to judge, as before.
    private static string? PoolSizeSource(NpgsqlConnectionStringBuilder builder, OrmLiteOptions options)
    {
        if (options.MaxPoolSize is not null) return "OrmLite:MaxPoolSize";
        if (options.MinPoolSize is not null) return "OrmLite:MinPoolSize";
        var keys = new DbConnectionStringBuilder { ConnectionString = builder.ConnectionString };
        var sized = keys.ContainsKey(PostgresPoolDataLiterals.MaximumPoolSize)
            || keys.ContainsKey(PostgresPoolDataLiterals.MinimumPoolSize);
        return sized && !string.IsNullOrWhiteSpace(options.Url) ? "OrmLite:Url" : null;
    }

    private static void RequireUnset(DbConnectionStringBuilder given, string keyword, string option)
    {
        if (given.ContainsKey(keyword))
            throw new InvalidOperationException(
                $"OrmLite:{option} is set and the ConnectionString carries '{keyword}' as well; "
                + "set it in one place.");
    }

    private static void RequireAtLeast(int value, int least, string option)
    {
        if (value < least)
            throw new InvalidOperationException(
                $"OrmLite:{option} is {value}, and a value below {least} is refused.");
    }

    private static void Refuse(object? value, string option)
    {
        if (value is not null)
            throw new InvalidOperationException($"OrmLite:{option} does not apply to provider 'postgres'; remove it.");
    }
}
