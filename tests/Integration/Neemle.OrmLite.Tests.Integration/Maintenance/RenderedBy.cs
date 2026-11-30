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

// SQLite's own reading of an answer, fed by a command the test renders instead of the provider: the real engine answers
// shapes SQLite's maintenance commands never do.
internal sealed class RenderedBy(string text) : ISqlProvider, IMaintenanceProvider
{
    private static IMaintenanceProvider Inner => SqliteProvider.Instance;

    public string Id => "sqlite-rendered";

    public CapabilitySet Capabilities => SqliteProvider.Instance.Capabilities;

    public ISerializer CreateSerializer() => SqliteProvider.Instance.CreateSerializer();

    public ValueTask<IAsyncDisposable?> EnterWriteAsync(DbDataSource source, CancellationToken ct = default) =>
        SqliteProvider.Instance.EnterWriteAsync(source, ct);

    public string RenderCheckpoint() => text;

    public ValueTask<MaintenanceStatus> ReadCheckpointAsync(DbDataReader reader, CancellationToken ct) =>
        Inner.ReadCheckpointAsync(reader, ct);
}
