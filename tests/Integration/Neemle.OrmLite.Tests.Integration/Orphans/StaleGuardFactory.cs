using System.Data.Common;

namespace Neemle.OrmLite.Tests.Integration.Orphans;

internal sealed class StaleGuardFactory(IProviderFactory inner, string sql, object?[] values) : IProviderFactory
{
    public string Id { get; } = "orphan-stale-" + Guid.NewGuid().ToString("N");
    public ISqlProvider CreateProvider(OrmLiteOptions options) =>
        new StaleGuardProvider(inner.CreateProvider(options), sql, values);
    public DbDataSource CreateDataSource(OrmLiteOptions options, DbLaneKind lane) =>
        inner.CreateDataSource(options, lane);
    public Task InitializeAsync(OrmLiteOptions options, DbDataSource source, CancellationToken ct) =>
        inner.InitializeAsync(options, source, ct);
}
