namespace Neemle.OrmLite.Tests.Integration.UrlOptions;

// ORML-293 AC1: Url binds like the existing keys.
[Collection(ProcessStateCollection.Name)]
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
