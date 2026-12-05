using System.Data.Common;
using Neemle.OrmLite.Postgres;

namespace Neemle.OrmLite.Tests.Unit.Exclusive;

// ORML-374: two data sources of one PostgreSQL connection string that omits Username and Database (Npgsql then takes
// both from the process) share ONE gate, and the marker joins nothing that names a database or a user. Each case builds
// its host from a fresh Guid, so the process-wide registry cannot carry a gate over from another case.
public sealed class PostgresDefaultIdentityGateTests
{
    private sealed class TextSource(string text) : DbDataSource
    {
        public override string ConnectionString => text;

        protected override DbConnection CreateDbConnection() => throw new NotSupportedException("Identity only.");
    }

    private static string HostOf(string tag) => "Host=" + tag + "-" + Guid.NewGuid().ToString("N") + ".invalid";

    private static DatabaseGate GateOf(string connectionString)
    {
        var source = new TextSource(connectionString);
        return new GatedDataSource(PostgresProvider.Instance, source, source, source).Gate;
    }

    [Fact(DisplayName = "two data sources of one connection string that omits Username and Database share one gate")]
    public void Default_identity_shares_one_gate()
    {
        var text = HostOf("shared");

        Assert.Same(GateOf(text), GateOf(text));
    }

    [Fact(DisplayName = "an omitted identity and a named database, or a named user, are two gates")]
    public void Named_identity_does_not_join_the_default()
    {
        var host = HostOf("named");
        var fallback = GateOf(host);

        Assert.NotSame(fallback, GateOf(host + ";Database=a"));
        Assert.NotSame(fallback, GateOf(host + ";Username=u"));
        Assert.NotSame(GateOf(host + ";Database=a"), GateOf(host + ";Database=b"));
    }

    [Fact(DisplayName = "the default identity of another host or another port is another gate")]
    public void Default_identity_is_per_host_and_port()
    {
        var host = HostOf("per-host");

        Assert.NotSame(GateOf(host), GateOf(host + "x"));
        Assert.NotSame(GateOf(host), GateOf(host + ";Port=5433"));
        Assert.Same(GateOf(host), GateOf(host.ToUpperInvariant() + ";Port=5432"));
    }

    [Fact(DisplayName = "a connection string with no host stays private: its data sources get a gate each")]
    public void Missing_host_stays_private()
    {
        Assert.NotSame(GateOf("Database=d"), GateOf("Database=d"));
    }
}
