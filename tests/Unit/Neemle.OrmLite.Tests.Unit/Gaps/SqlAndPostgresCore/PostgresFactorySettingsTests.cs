using System.Data.Common;
using Neemle.OrmLite.Postgres;

namespace Neemle.OrmLite.Tests.Unit.Gaps.SqlAndPostgresCore;

public sealed class PostgresFactorySettingsTests
{
    private static DbConnectionStringBuilder Built(OrmLiteOptions options) =>
        new() { ConnectionString = PostgresProviderFactory.ConnectionStringOf(options) };

    private static string Refused(OrmLiteOptions options) =>
        Assert.Throws<InvalidOperationException>(() => PostgresProviderFactory.ConnectionStringOf(options)).Message;

    [Fact(DisplayName = "the typed pool and session options each land on their own driver keyword")]
    public void Typed_options_are_mapped()
    {
        var built = Built(new OrmLiteOptions
        {
            Host = "typed.example", MaxPoolSize = 8, MinPoolSize = 2, ApplicationName = "billing",
            CommandTimeoutSeconds = 45,
        });

        Assert.Equal("typed.example", built["Host"]);
        Assert.Equal("8", built["Maximum Pool Size"]);
        Assert.Equal("2", built["Minimum Pool Size"]);
        Assert.Equal("billing", built["Application Name"]);
        Assert.Equal("45", built["Command Timeout"]);
        Assert.Equal(5, built.Count);
    }

    [Fact(DisplayName = "the lowest pool sizes and command timeout are accepted")]
    public void The_floors_are_accepted()
    {
        var built = Built(new OrmLiteOptions { Host = "h", MaxPoolSize = 1, MinPoolSize = 0, CommandTimeoutSeconds = 0 });

        Assert.Equal("1", built["Maximum Pool Size"]);
        Assert.Equal("0", built["Minimum Pool Size"]);
        Assert.Equal("0", built["Command Timeout"]);
    }

    [Fact(DisplayName = "a minimum pool size equal to the maximum is accepted")]
    public void Equal_pool_sizes_are_accepted()
    {
        var built = Built(new OrmLiteOptions { Host = "h", MaxPoolSize = 5, MinPoolSize = 5 });

        Assert.Equal("5", built["Maximum Pool Size"]);
        Assert.Equal("5", built["Minimum Pool Size"]);
    }

    [Theory(DisplayName = "a value below its floor is refused by the option's name")]
    [InlineData("MaxPoolSize", 0, 1)]
    [InlineData("MinPoolSize", -1, 0)]
    [InlineData("CommandTimeoutSeconds", -1, 0)]
    public void A_value_below_its_floor_is_refused(string option, int value, int floor)
    {
        var options = new OrmLiteOptions { Host = "h" };
        switch (option)
        {
            case "MaxPoolSize": options.MaxPoolSize = value; break;
            case "MinPoolSize": options.MinPoolSize = value; break;
            case "CommandTimeoutSeconds": options.CommandTimeoutSeconds = value; break;
            default: throw new ArgumentOutOfRangeException(nameof(option), option, null);
        }

        Assert.Equal($"OrmLite:{option} is {value}, and a value below {floor} is refused.", Refused(options));
    }

    [Fact(DisplayName = "a blank application name is refused")]
    public void A_blank_application_name_is_refused() =>
        Assert.Equal(
            "OrmLite:ApplicationName is blank; give it a name or remove it.",
            Refused(new OrmLiteOptions { Host = "h", ApplicationName = "  " }));

    [Theory(DisplayName = "a keyword that the connection string already carries is refused, not overridden")]
    [InlineData("MaxPoolSize", "Maximum Pool Size=4")]
    [InlineData("MinPoolSize", "Minimum Pool Size=4")]
    [InlineData("ApplicationName", "Application Name=old")]
    [InlineData("CommandTimeoutSeconds", "Command Timeout=4")]
    public void A_value_given_twice_is_refused(string option, string carried)
    {
        var options = new OrmLiteOptions { ConnectionString = "Host=h;" + carried };
        switch (option)
        {
            case "MaxPoolSize": options.MaxPoolSize = 9; break;
            case "MinPoolSize": options.MinPoolSize = 1; break;
            case "ApplicationName": options.ApplicationName = "new"; break;
            case "CommandTimeoutSeconds": options.CommandTimeoutSeconds = 9; break;
            default: throw new ArgumentOutOfRangeException(nameof(option), option, null);
        }
        var keyword = carried[..carried.IndexOf('=', StringComparison.Ordinal)];

        Assert.Equal(
            $"OrmLite:{option} is set and the ConnectionString carries '{keyword}' as well; set it in one place.",
            Refused(options));
    }

    [Theory(DisplayName = "a keyword that the Url already set is refused beside the same typed option")]
    [InlineData("MaxPoolSize", "max_pool_size=4", "Maximum Pool Size")]
    [InlineData("MinPoolSize", "min_pool_size=4", "Minimum Pool Size")]
    [InlineData("ApplicationName", "application_name=old", "Application Name")]
    [InlineData("CommandTimeoutSeconds", "command_timeout=4", "Command Timeout")]
    public void A_value_given_by_the_url_and_an_option_is_refused(string option, string carried, string keyword)
    {
        var options = new OrmLiteOptions { Url = "postgres://h?" + carried };
        switch (option)
        {
            case "MaxPoolSize": options.MaxPoolSize = 9; break;
            case "MinPoolSize": options.MinPoolSize = 1; break;
            case "ApplicationName": options.ApplicationName = "new"; break;
            case "CommandTimeoutSeconds": options.CommandTimeoutSeconds = 9; break;
            default: throw new ArgumentOutOfRangeException(nameof(option), option, null);
        }

        Assert.Equal(
            $"OrmLite:{option} is set and the ConnectionString carries '{keyword}' as well; set it in one place.",
            Refused(options));
    }

    [Theory(DisplayName = "a pool size has no pool to size while pooling is off, and the refusal names who set it")]
    [InlineData("OrmLite:MaxPoolSize", null, 3, null)]
    [InlineData("OrmLite:MinPoolSize", null, null, 1)]
    [InlineData("OrmLite:Url", "postgres://h?max_pool_size=3", null, null)]
    [InlineData("OrmLite:Url", "postgres://h?min_pool_size=1", null, null)]
    public void A_pool_size_without_a_pool_is_refused(string source, string? url, int? max, int? min)
    {
        var options = new OrmLiteOptions
        {
            Url = url, Host = url is null ? "h" : null, MaxPoolSize = max, MinPoolSize = min, Pooling = false,
        };

        Assert.Equal(
            $"{source} has no pool to size while pooling is off (Pooling=false); enable pooling or remove it.",
            Refused(options));
    }

    [Theory(DisplayName = "pooling off is accepted when no option and no Url sized the pool")]
    [InlineData(null, "Host=h;Maximum Pool Size=3")]
    [InlineData("postgres://h", null)]
    public void Pooling_off_without_a_sizing_option_is_accepted(string? url, string? connectionString)
    {
        var built = Built(new OrmLiteOptions { Url = url, ConnectionString = connectionString, Pooling = false });

        Assert.Equal("False", built["Pooling"]);
        Assert.Equal("h", built["Host"]);
    }

    [Theory(DisplayName = "a minimum above the maximum is refused with both sizes, from options or from a Url")]
    [InlineData(null, 3, 5, 3, 5)]
    [InlineData(null, null, 101, 100, 101)]
    [InlineData("postgres://h?max_pool_size=3&min_pool_size=9", null, null, 3, 9)]
    public void A_minimum_above_the_maximum_is_refused(string? url, int? max, int? min, int shownMax, int shownMin)
    {
        var options = new OrmLiteOptions { Url = url, Host = url is null ? "h" : null, MaxPoolSize = max, MinPoolSize = min };

        var message = Refused(options);

        Assert.Equal(
            $"OrmLite:MinPoolSize is {shownMin}, above the maximum pool size of {shownMax} "
            + "(OrmLite:MaxPoolSize, OrmLite:Url or the ConnectionString); the minimum cannot exceed the maximum.",
            message);
    }

    [Fact(DisplayName = "pool sizes of a plain connection string are left to the driver to judge")]
    public void A_connection_string_alone_is_not_judged()
    {
        var built = Built(new OrmLiteOptions { ConnectionString = "Host=h;Maximum Pool Size=3;Minimum Pool Size=9" });

        Assert.Equal("3", built["Maximum Pool Size"]);
        Assert.Equal("9", built["Minimum Pool Size"]);
    }

    [Fact(DisplayName = "the factory answers with the postgres provider, and refuses the options of a file database")]
    public void The_provider_is_created()
    {
        var factory = PostgresProviderFactory.Instance;

        Assert.Same(PostgresProvider.Instance, factory.CreateProvider(new OrmLiteOptions()));
        var path = Assert.Throws<InvalidOperationException>(
            () => factory.CreateProvider(new OrmLiteOptions { Path = "x.db" }));
        var timeout = Assert.Throws<InvalidOperationException>(
            () => factory.CreateProvider(new OrmLiteOptions { BusyTimeoutSeconds = 3 }));
        Assert.Equal("OrmLite:Path does not apply to provider 'postgres'; remove it.", path.Message);
        Assert.Equal("OrmLite:BusyTimeoutSeconds does not apply to provider 'postgres'; remove it.", timeout.Message);
    }

    [Theory(DisplayName = "the default admission limit is the pool size of the source, and none without a pool")]
    [InlineData("Host=h;Maximum Pool Size=7", 7)]
    [InlineData("Host=h", 100)]
    [InlineData("Host=h;Pooling=false;Maximum Pool Size=7", null)]
    [InlineData("not a connection string", null)]
    [InlineData("Host=h;Port=abc", null)]
    public void The_default_limit_follows_the_pool(string connectionString, int? limit)
    {
        using var source = new ConnectionStringSource(connectionString);

        Assert.Equal(limit, PostgresProviderFactory.Instance.DefaultMaxActive(source));
    }
}
