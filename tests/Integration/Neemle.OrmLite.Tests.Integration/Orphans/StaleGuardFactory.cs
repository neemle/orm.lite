using System.Collections.Concurrent;
using System.Data.Common;

namespace Neemle.OrmLite.Tests.Integration.Orphans;

internal sealed class StaleGuardFactory(IProviderFactory inner) : IProviderFactory
{
    private static readonly ConcurrentDictionary<string, StaleGuardFactory> Factories = new();
    private string _sql = "";
    private object?[] _values = [];

    internal static StaleGuardFactory For(IProviderFactory inner, string sql, object?[] values)
    {
        var factory = Factories.GetOrAdd(inner.Id, static (_, source) => new StaleGuardFactory(source), inner);
        factory._sql = sql;
        factory._values = values;
        return factory;
    }

    public string Id { get; } = "orphan-stale-" + inner.Id;
    public ISqlProvider CreateProvider(OrmLiteOptions options) =>
        new StaleGuardProvider(inner.CreateProvider(options), _sql, _values);
    public DbDataSource CreateDataSource(OrmLiteOptions options, DbLaneKind lane) =>
        inner.CreateDataSource(options, lane);
    public Task InitializeAsync(OrmLiteOptions options, DbDataSource source, CancellationToken ct) =>
        inner.InitializeAsync(options, source, ct);
}
