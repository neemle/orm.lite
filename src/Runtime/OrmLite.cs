using System.Data.Common;

namespace Neemle.OrmLite;

public static partial class OrmLite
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
                AdmissionPlan = new AdmissionPlan(options.Admission.Request.MaxActive,
                    options.Admission.Background.MaxActive, DefaultLimit(factory, request),
                    DefaultLimit(factory, background), factory.AdmissionPerDatabase),
            };
            // The replica's three lanes are one pool, so one limit: the pool's own default, never the lane settings of the
            // primary.
            var reads = replica is null
                ? null
                : new GatedDataSource(provider, replica, replica, replica, diagnostics)
                {
                    ReadsOnly = true,
                    AdmissionPlan = new AdmissionPlan(null, null, DefaultLimit(factory, replica),
                        DefaultLimit(factory, replica), factory.AdmissionPerDatabase),
                };
            return new OrmContext(gated, provider, created.Cast<IAsyncDisposable>().ToList(), reads);
        }
        catch
        {
            foreach (var source in created) await source.DisposeAsync();
            throw;
        }
    }

    // The provider's default limit for a pool, asked once per lane; a limit below 1 would stop every caller for good.
    private static int? DefaultLimit(IProviderFactory factory, DbDataSource source)
    {
        var limit = factory.DefaultMaxActive(source);
        if (limit is < 1)
            throw new InvalidOperationException(
                $"provider '{factory.Id}' states a default admission limit of {limit}; return null for no limit or at least 1.");
        return limit;
    }

    private static DbDataSource Lane(IProviderFactory factory, OrmLiteOptions options, DbLaneKind lane, List<DbDataSource> created)
    {
        var source = factory.CreateDataSource(options, lane);
        if (!created.Contains(source)) created.Add(source);
        return source;
    }
}
