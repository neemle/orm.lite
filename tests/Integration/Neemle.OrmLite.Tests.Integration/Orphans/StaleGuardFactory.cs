using System.Data.Common;
using System.Security.Cryptography;
using System.Text;

namespace Neemle.OrmLite.Tests.Integration.Orphans;

internal sealed class StaleGuardFactory(IProviderFactory inner, string sql, object?[] values) : IProviderFactory
{
    public string Id { get; } = "orphan-stale-" + inner.Id + "-"
        + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', values.Prepend(sql)))));
    public ISqlProvider CreateProvider(OrmLiteOptions options) =>
        new StaleGuardProvider(inner.CreateProvider(options), sql, values);
    public DbDataSource CreateDataSource(OrmLiteOptions options, DbLaneKind lane) =>
        inner.CreateDataSource(options, lane);
    public Task InitializeAsync(OrmLiteOptions options, DbDataSource source, CancellationToken ct) =>
        inner.InitializeAsync(options, source, ct);
}
