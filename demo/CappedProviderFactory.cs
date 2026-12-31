using System.Data.Common;
using Neemle.OrmLite;

namespace OrmLiteDemo;

internal sealed class CappedProviderFactory(IProviderFactory inner) : IProviderFactory
{
    public string Id => "capped-" + inner.Id;

    public ISqlProvider CreateProvider(OrmLiteOptions options) => new CappedProvider(inner.CreateProvider(options));

    public DbDataSource CreateDataSource(OrmLiteOptions options, DbLaneKind lane) =>
        inner.CreateDataSource(options, lane);

    public Task InitializeAsync(OrmLiteOptions options, DbDataSource source, CancellationToken ct) =>
        inner.InitializeAsync(options, source, ct);

    public int? DefaultMaxActive(DbDataSource source) => inner.DefaultMaxActive(source);

    public bool AdmissionPerDatabase => inner.AdmissionPerDatabase;
}
