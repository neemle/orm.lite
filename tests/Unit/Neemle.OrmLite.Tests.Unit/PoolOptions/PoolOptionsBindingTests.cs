namespace Neemle.OrmLite.Tests.Unit.PoolOptions;

// ORML-275 AC1: the four pool settings bind like the existing keys, from pairs, the environment, a file and the layered Load.
public sealed class PoolOptionsBindingTests
{
    [Fact(DisplayName = "FromSettings binds the four pool settings whatever the key case and whether the separator is a colon or a double underscore")]
    public void The_pool_settings_bind()
    {
        var options = OrmLiteOptions.FromSettings(
        [
            new("OrmLite:MaxPoolSize", "12"),
            new("ormlite:minpoolsize", "3"),
            new("OrmLite__ApplicationName", "billing-api"),
            new("OrmLite:COMMANDTIMEOUTSECONDS", "45"),
        ]);

        Assert.Equal(12, options.MaxPoolSize);
        Assert.Equal(3, options.MinPoolSize);
        Assert.Equal("billing-api", options.ApplicationName);
        Assert.Equal(45, options.CommandTimeoutSeconds);
    }

    [Fact(DisplayName = "a pool setting nobody gave stays null, and an explicit null value leaves it unset")]
    public void Unset_pool_settings_stay_null()
    {
        var options = OrmLiteOptions.FromSettings([new("OrmLite:Provider", "sqlite"), new("OrmLite:MaxPoolSize", null)]);

        Assert.Equal("sqlite", options.Provider);
        Assert.Null(options.MaxPoolSize);
        Assert.Null(options.MinPoolSize);
        Assert.Null(options.ApplicationName);
        Assert.Null(options.CommandTimeoutSeconds);
    }

    [Theory(DisplayName = "FromSettings refuses a pool size or timeout that is not a whole number, naming the key and the value")]
    [InlineData("MaxPoolSize")]
    [InlineData("MinPoolSize")]
    [InlineData("CommandTimeoutSeconds")]
    public void A_malformed_number_is_refused(string key)
    {
        var refused = Assert.Throws<FormatException>(() => OrmLiteOptions.FromSettings([new("OrmLite:" + key, "many")]));

        Assert.Contains($"'OrmLite:{key}' is 'many'", refused.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "an unknown key of the section is still refused, and the refusal lists the four pool settings among the valid ones")]
    public void The_unknown_key_refusal_lists_the_pool_settings()
    {
        var refused = Assert.Throws<ArgumentException>(() => OrmLiteOptions.FromSettings([new("OrmLite:PoolSize", "5")]));

        Assert.Contains("'OrmLite:PoolSize'", refused.Message, StringComparison.Ordinal);
        foreach (var name in new[] { "MaxPoolSize", "MinPoolSize", "ApplicationName", "CommandTimeoutSeconds" })
            Assert.Contains(name, refused.Message, StringComparison.Ordinal);
    }
}
