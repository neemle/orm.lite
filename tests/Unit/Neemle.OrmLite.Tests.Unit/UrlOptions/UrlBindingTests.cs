namespace Neemle.OrmLite.Tests.Unit.UrlOptions;

// ORML-293 AC1: Url binds like the existing keys.
public sealed class UrlBindingTests
{
    [Fact(DisplayName = "FromSettings binds Url whatever the key case and separator, and an explicit null leaves it unset")]
    public void Url_binds()
    {
        var bound = OrmLiteOptions.FromSettings([new("OrmLite:Url", "postgres://h/db")]);
        var cased = OrmLiteOptions.FromSettings([new("ormlite__URL", "sqlite:x.db")]);
        var unset = OrmLiteOptions.FromSettings([new("OrmLite:Url", null)]);

        Assert.Equal("postgres://h/db", bound.Url);
        Assert.Equal("sqlite:x.db", cased.Url);
        Assert.Null(unset.Url);
    }

    [Fact(DisplayName = "the refusal of an unknown key lists Url among the valid settings")]
    public void The_listing_names_url()
    {
        var refused = Assert.Throws<ArgumentException>(() => OrmLiteOptions.FromSettings([new("OrmLite:Uri", "x")]));

        Assert.Contains("Url", refused.Message, StringComparison.Ordinal);
    }
}
