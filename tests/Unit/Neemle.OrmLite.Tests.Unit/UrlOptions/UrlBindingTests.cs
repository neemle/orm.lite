namespace Neemle.OrmLite.Tests.Unit.UrlOptions;

// ORML-293 AC1: Url binds like the existing keys.
public sealed class UrlBindingTests : IDisposable
{
    private const string Section = "OrmLiteUrlUnit";

    private readonly string _folder = Directory.CreateTempSubdirectory("ormlite-url-unit-").FullName;

    private readonly List<string> _variables = [];

    private readonly string _baseFile = Path.Combine(AppContext.BaseDirectory, OrmLiteOptions.DefaultSettingsFile);

    public void Dispose()
    {
        foreach (var name in _variables) Environment.SetEnvironmentVariable(name, null);
        if (File.Exists(_baseFile)) File.Delete(_baseFile);
        Directory.Delete(_folder, true);
    }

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

    [Fact(DisplayName = "FromEnvironment and FromJsonFile read Url")]
    public void The_environment_and_a_file_bind()
    {
        _variables.Add(Section + "__Url");
        Environment.SetEnvironmentVariable(Section + "__Url", "postgres://env/db");
        var path = Path.Combine(_folder, "settings.json");
        File.WriteAllText(path, "{ \"" + Section + "\": { \"Url\": \"sqlite:file.db\" } }");

        Assert.Equal("postgres://env/db", OrmLiteOptions.FromEnvironment(Section).Url);
        Assert.Equal("sqlite:file.db", OrmLiteOptions.FromJsonFile(path, Section).Url);
    }

    [Fact(DisplayName = "Load lets the environment override the Url of the settings file")]
    public void The_environment_overrides_the_file()
    {
        File.WriteAllText(_baseFile, "{ \"" + Section + "\": { \"Url\": \"sqlite:file.db\" } }");
        _variables.Add(Section + "__Url");
        Environment.SetEnvironmentVariable(Section + "__Url", "sqlite:env.db");

        Assert.Equal("sqlite:env.db", OrmLiteOptions.Load(Section).Url);
    }

    [Fact(DisplayName = "Load keeps the Url of the settings file when the environment names none")]
    public void The_file_stands_alone()
    {
        File.WriteAllText(_baseFile, "{ \"" + Section + "\": { \"Url\": \"sqlite:file.db\" } }");

        Assert.Equal("sqlite:file.db", OrmLiteOptions.Load(Section).Url);
    }
}
