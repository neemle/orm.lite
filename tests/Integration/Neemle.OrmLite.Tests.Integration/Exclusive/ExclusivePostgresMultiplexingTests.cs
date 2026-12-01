using Neemle.OrmLite.Postgres;
using Npgsql;

namespace Neemle.OrmLite.Tests.Integration.Exclusive;

// ORML-438: the exclusive scope's own data source is built with Pooling off, and the driver refuses Multiplexing without a
// pool with a message of its own. The factory switches Multiplexing off on that source, so the refusal a caller meets is the
// library's, by name, from the lanes' data source (a connection string that sets Multiplexing is refused, as it always was).
public sealed class ExclusivePostgresMultiplexingTests
{
    [SkippableFact(DisplayName = "OrmLite.OpenAsync on PostgreSQL with Multiplexing in the connection string throws the library's " +
        "InvalidOperationException that names Multiplexing, not the driver's pooling refusal")]
    public async Task Multiplexing_is_refused_by_name()
    {
        var server = Environment.GetEnvironmentVariable(ExclusiveDatabase.Variable);
        Skip.If(server is null, "set " + ExclusiveDatabase.Variable + " to a PostgreSQL server connection string to run the PostgreSQL exclusive tests");
        PostgresProviderFactory.Register();
        var text = new NpgsqlConnectionStringBuilder(server) { Pooling = true, Multiplexing = true }.ConnectionString;

        var refusal = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            OrmLite.OpenAsync(new OrmLiteOptions { Provider = "postgres", ConnectionString = text }).Within());

        Assert.Contains("Multiplexing", refusal.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("Pooling must be on", refusal.Message, StringComparison.Ordinal);
    }
}
