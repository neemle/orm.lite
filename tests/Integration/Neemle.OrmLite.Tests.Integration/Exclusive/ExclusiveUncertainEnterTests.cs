using System.Data.Common;
using Neemle.OrmLite.Postgres;

namespace Neemle.OrmLite.Tests.Integration.Exclusive;

// F1 (ORML-141 QA, round 1): once the cross-process enter command has been sent the lock is uncertain, whatever the command
// later answers or throws (a cancelled wait can still be granted by the server), so every way the acquisition fails after
// that sends the exit command, then ends the connection, with the original exception kept and nothing hung.
public sealed class ExclusiveUncertainEnterTests
{

    private static string? Setting(string connectionString, string key) =>
        new DbConnectionStringBuilder { ConnectionString = connectionString }.TryGetValue(key, out var value)
            ? Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture) : null;

    [Fact(DisplayName = "the PostgreSQL factory's exclusive data source is the lane's connection string with Pooling off and the " +
        "pool options left out (the lane stays pooled); nothing connects")]
    public async Task Postgres_exclusive_source_is_unpooled()
    {
        var options = new OrmLiteOptions
        {
            Host = "db.invalid", Port = 5499, Database = "app", Username = "u",
            Password = Guid.NewGuid().ToString("N"), MaxPoolSize = 7,
        };

        await using var source = PostgresProviderFactory.Instance.CreateExclusiveDataSource(options)!;
        await using var lane = PostgresProviderFactory.Instance.CreateDataSource(options, DbLaneKind.Ops);

        Assert.Equal("False", Setting(source.ConnectionString, "Pooling"), ignoreCase: true);
        Assert.Equal("db.invalid", Setting(source.ConnectionString, "Host"));
        Assert.Equal("5499", Setting(source.ConnectionString, "Port"));
        Assert.Equal("app", Setting(source.ConnectionString, "Database"));
        Assert.False(string.Equals("False", Setting(lane.ConnectionString, "Pooling"), StringComparison.OrdinalIgnoreCase));
        Assert.Equal("7", Setting(lane.ConnectionString, "Maximum Pool Size"));
        Assert.NotSame(lane, source);
    }

    [Fact(DisplayName = "a connection string that sets Multiplexing does not make the exclusive source fail with the driver's own refusal: " +
        "the source is unpooled with Multiplexing off, and the lane's string keeps Multiplexing for the library's named refusal (ORML-438)")]
    public async Task Postgres_exclusive_source_drops_multiplexing()
    {
        var options = new OrmLiteOptions
        {
            ConnectionString = "Host=db.invalid;Port=5499;Database=app;Username=u;Password=a-test-password;Multiplexing=true",
        };

        await using var source = PostgresProviderFactory.Instance.CreateExclusiveDataSource(options)!;
        await using var lane = PostgresProviderFactory.Instance.CreateDataSource(options, DbLaneKind.Ops);

        Assert.Equal("False", Setting(source.ConnectionString, "Pooling"), ignoreCase: true);
        Assert.True(Setting(source.ConnectionString, "Multiplexing") is null
            || string.Equals("False", Setting(source.ConnectionString, "Multiplexing"), StringComparison.OrdinalIgnoreCase));
        Assert.Equal("True", Setting(lane.ConnectionString, "Multiplexing"), ignoreCase: true);
        var refusal = Assert.Throws<InvalidOperationException>(() => PostgresProvider.Instance.ValidateDataSource("Ops", lane));
        Assert.Contains("Multiplexing", refusal.Message, StringComparison.Ordinal);
        PostgresProvider.Instance.ValidateDataSource("ExclusiveSource", source);
    }
}
