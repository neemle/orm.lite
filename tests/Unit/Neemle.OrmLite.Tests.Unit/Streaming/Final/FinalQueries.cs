using Neemle.OrmLite.Tests.Streaming;

namespace Neemle.OrmLite.Tests.Unit.Streaming.Final;

internal static class FinalQueries
{
    internal static Query<StreamRow> Query(StreamProbe probe, ISqlProvider provider)
    {
        _ = probe.Query();
        return Query(new OrmContext(new StreamProbeSource(probe), provider));
    }

    internal static Query<StreamRow> Query(OrmContext context) => new(context,
        r => new StreamRow(r.GetInt32(r.GetOrdinal("id")), r.GetString(r.GetOrdinal("name"))));

    internal static OrmContext Context(StreamProbe probe, OrmLiteDiagnosticsOptions options)
    {
        _ = probe.Query();
        var provider = new StreamProbeProvider();
        var source = new StreamProbeSource(probe);
        var diagnostics = OrmDiagnostics.Create(provider, options);
        return new OrmContext(new GatedDataSource(provider, source, source, source, diagnostics), provider);
    }
}
