using System.Data.Common;
using Neemle.OrmLite.Tests.Unit.Maintenance;

namespace Neemle.OrmLite.Tests.Unit.Exclusive;

// A context behind the library's gated data source over three lanes of gate doubles, composed through OrmLite.OpenAsync.
// Two rigs given the same key are two contexts on one database.
internal sealed class GateRig
{
    private GateRig(GateLog log, GateProvider provider, bool exclusive, Action<OrmLiteOptions>? configureOptions)
    {
        Log = log;
        Provider = provider;
        if (exclusive) Exclusive = new GateSource("exclusive", log);
        Request = new GateSource("request", log);
        Background = new GateSource("background", log);
        Ops = new GateSource("ops", log);
        var factory = new RigFactory("gate-rig-" + Guid.NewGuid().ToString("N"), this);
        ProviderRegistry.Register(factory);
        var options = new OrmLiteOptions { Provider = factory.Id };
        options.Diagnostics.Sink = Sink;
        options.Diagnostics.StatementLevel = OrmLogLevel.Information;
        configureOptions?.Invoke(options);
        Context = OrmLite.OpenAsync(options).GetAwaiter().GetResult();
    }

    internal GateLog Log { get; }

    internal GateProvider Provider { get; }

    internal GateSource Request { get; }

    internal GateSource Background { get; }

    internal GateSource Ops { get; }

    // The data source of the scope's own session, when the provider's factory supplies one (a PostgreSQL scope); null for
    // a factory that keeps the default and so leaves the scope on the Ops lane.
    internal GateSource? Exclusive { get; }

    internal RecordingSink Sink { get; } = new();

    internal OrmContext Context { get; }

    internal OrmMaintenance Maintenance => Context.Maintenance;

    internal DbDataSource DataSource => Context.DataSource;

    // The total connections any lane has been asked to open.
    internal int Opens => Request.Opens + Background.Opens + Ops.Opens;

    // A key no other test shares, for a database of this test's own.
    internal static string NewKey() => "gate-key-" + Guid.NewGuid().ToString("N");

    internal static GateRig Of(string? key = "", string? enter = null, string? exit = null,
        CapabilitySet? capabilities = null, Action<GateProvider>? configure = null, bool exclusive = false,
        Action<OrmLiteOptions>? options = null)
    {
        var log = new GateLog();
        var provider = new GateProvider(log)
        {
            Key = key == "" ? NewKey() : key,
            Enter = enter,
            Exit = exit,
            Capabilities = capabilities ?? CapabilitySet.Everything(),
        };
        configure?.Invoke(provider);
        return new GateRig(log, provider, exclusive, options);
    }

    // The same database, through a second context of its own.
    internal GateRig Second(string? enter = null, string? exit = null) => Of(Provider.Key, enter, exit);

    private sealed class RigFactory(string id, GateRig rig) : IProviderFactory
    {
        public string Id => id;

        public ISqlProvider CreateProvider(OrmLiteOptions options) => rig.Provider;

        public DbDataSource CreateDataSource(OrmLiteOptions options, DbLaneKind lane) => lane switch
        {
            DbLaneKind.Request => rig.Request,
            DbLaneKind.Background => rig.Background,
            _ => rig.Ops,
        };

        public DbDataSource? CreateExclusiveDataSource(OrmLiteOptions options) => rig.Exclusive;
    }
}
