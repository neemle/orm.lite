using System.Data.Common;

namespace Neemle.OrmLite;

public static class OrmLite
{
    public static async Task<OrmContext> OpenAsync(OrmLiteOptions options, CancellationToken ct = default)
    {
        var factory = ProviderRegistry.Resolve(options);
        if (!string.IsNullOrWhiteSpace(options.ReplicaConnectionString) && options.ReplicaDataSource is not null)
            throw new InvalidOperationException(
                "set OrmLite:ReplicaConnectionString or OrmLiteOptions.ReplicaDataSource, not both.");
        options.Admission.Validate();
        var provider = factory.CreateProvider(options);
        var diagnostics = OrmDiagnostics.Create(provider, options.Diagnostics);
        var created = new List<DbDataSource>();
        try
        {
            var request = Lane(factory, options, DbLaneKind.Request, created);
            var background = Lane(factory, options, DbLaneKind.Background, created);
            var ops = Lane(factory, options, DbLaneKind.Ops, created);
            var exclusive = factory.CreateExclusiveDataSource(options);
            if (exclusive is not null && !created.Contains(exclusive)) created.Add(exclusive);
            var replica = factory.CreateReplicaDataSource(options);
            if (replica is not null && !ReferenceEquals(replica, options.ReplicaDataSource)) created.Add(replica);
            await factory.InitializeAsync(options, background, ct);
            var gated = new GatedDataSource(provider, request, background, ops, diagnostics)
            {
                ExclusiveSource = exclusive,
                AdmissionPlan = new AdmissionPlan(options.Admission.Request.MaxActive, options.Admission.Background.MaxActive),
            };
            var reads = replica is null ? null : new GatedDataSource(provider, replica, replica, replica, diagnostics) { ReadsOnly = true };
            return new OrmContext(gated, provider, created.Cast<IAsyncDisposable>().ToList(), reads);
        }
        catch
        {
            foreach (var source in created) await source.DisposeAsync();
            throw;
        }
    }

    private static DbDataSource Lane(IProviderFactory factory, OrmLiteOptions options, DbLaneKind lane, List<DbDataSource> created)
    {
        var source = factory.CreateDataSource(options, lane);
        if (!created.Contains(source)) created.Add(source);
        return source;
    }
}
