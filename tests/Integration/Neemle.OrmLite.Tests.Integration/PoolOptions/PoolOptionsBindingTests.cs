namespace Neemle.OrmLite.Tests.Integration.PoolOptions;

// ORML-275 AC1: the four pool settings bind like the existing keys, from pairs, the environment, a file and the layered Load.
[Collection(ProcessStateCollection.Name)]
public sealed class PoolOptionsBindingTests : IDisposable
{
    private const string Section = "OrmLitePoolUnit";

    private readonly string _folder = Directory.CreateTempSubdirectory("ormlite-pool-unit-").FullName;

    private readonly List<string> _variables = [];

    private readonly string _baseFile = Path.Combine(AppContext.BaseDirectory, OrmLiteOptions.DefaultSettingsFile);

    public void Dispose()
    {
        foreach (var name in _variables) Environment.SetEnvironmentVariable(name, null);
        if (File.Exists(_baseFile)) File.Delete(_baseFile);
        Directory.Delete(_folder, true);
    }

    private void Env(string name, string value)
    {
        _variables.Add(name);
        Environment.SetEnvironmentVariable(name, value);
    }

    [Fact(DisplayName = "FromEnvironment reads the pool settings from Section__Setting variables")]
    public void The_environment_binds()
    {
        Env(Section + "__MaxPoolSize", "8");
        Env(Section + "__MinPoolSize", "2");
        Env(Section + "__ApplicationName", "env-app");
        Env(Section + "__CommandTimeoutSeconds", "20");

        var options = OrmLiteOptions.FromEnvironment(Section);

        Assert.Equal(8, options.MaxPoolSize);
        Assert.Equal(2, options.MinPoolSize);
        Assert.Equal("env-app", options.ApplicationName);
        Assert.Equal(20, options.CommandTimeoutSeconds);
    }

    [Fact(DisplayName = "FromJsonFile reads the pool settings as numbers and text")]
    public void A_json_file_binds()
    {
        var path = Path.Combine(_folder, "settings.json");
        File.WriteAllText(path, "{ \"" + Section + "\": { \"MaxPoolSize\": 30, \"MinPoolSize\": 5, \"ApplicationName\": \"file-app\", \"CommandTimeoutSeconds\": 60 } }");

        var options = OrmLiteOptions.FromJsonFile(path, Section);

        Assert.Equal(30, options.MaxPoolSize);
        Assert.Equal(5, options.MinPoolSize);
        Assert.Equal("file-app", options.ApplicationName);
        Assert.Equal(60, options.CommandTimeoutSeconds);
    }

    [Fact(DisplayName = "Load lets an environment variable override a pool setting of the settings file, setting by setting")]
    public void The_environment_overrides_the_file()
    {
        File.WriteAllText(_baseFile, "{ \"" + Section + "\": { \"MaxPoolSize\": 30, \"MinPoolSize\": 5, \"ApplicationName\": \"file-app\", \"CommandTimeoutSeconds\": 60 } }");
        Env(Section + "__MaxPoolSize", "8");
        Env(Section + "__ApplicationName", "env-app");

        var options = OrmLiteOptions.Load(Section);

        Assert.Equal(8, options.MaxPoolSize);
        Assert.Equal(5, options.MinPoolSize);
        Assert.Equal("env-app", options.ApplicationName);
        Assert.Equal(60, options.CommandTimeoutSeconds);
    }

    [Fact(DisplayName = "Load lets the environment override each of the four pool settings of the settings file")]
    public void The_environment_overrides_every_pool_setting()
    {
        File.WriteAllText(_baseFile, "{ \"" + Section + "\": { \"MaxPoolSize\": 30, \"MinPoolSize\": 5, \"ApplicationName\": \"file-app\", \"CommandTimeoutSeconds\": 60 } }");
        Env(Section + "__MaxPoolSize", "8");
        Env(Section + "__MinPoolSize", "2");
        Env(Section + "__ApplicationName", "env-app");
        Env(Section + "__CommandTimeoutSeconds", "20");

        var options = OrmLiteOptions.Load(Section);

        Assert.Equal(8, options.MaxPoolSize);
        Assert.Equal(2, options.MinPoolSize);
        Assert.Equal("env-app", options.ApplicationName);
        Assert.Equal(20, options.CommandTimeoutSeconds);
    }
}
