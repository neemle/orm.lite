using Xunit;

namespace Neemle.OrmLite.Tests.Integration.Registry;

[Collection(ProcessStateCollection.Name)]
public sealed class OrmLiteOptionsFileBindingTests : IDisposable
{
    private const string Section = "OrmLiteBindingTest";

    private readonly string _folder = Directory.CreateTempSubdirectory("ormlite-options-").FullName;

    private readonly Dictionary<string, string?> _variables = new(StringComparer.Ordinal);

    private readonly string _baseFile = Path.Combine(AppContext.BaseDirectory, OrmLiteOptions.DefaultSettingsFile);

    private readonly byte[]? _original;

    public OrmLiteOptionsFileBindingTests() => _original = File.Exists(_baseFile) ? File.ReadAllBytes(_baseFile) : null;

    public void Dispose()
    {
        foreach (var (name, previous) in _variables) Environment.SetEnvironmentVariable(name, previous);
        if (_original is null) File.Delete(_baseFile);
        else File.WriteAllBytes(_baseFile, _original);
        Directory.Delete(_folder, true);
    }

    private void Env(string name, string value)
    {
        _variables.TryAdd(name, Environment.GetEnvironmentVariable(name));
        Environment.SetEnvironmentVariable(name, value);
    }

    private string JsonFile(string text)
    {
        var path = Path.Combine(_folder, "settings.json");
        File.WriteAllText(path, text);
        return path;
    }

    [Fact(DisplayName = "FromJsonFile reads the section of a file with comments, numbers and booleans, and ignores the rest of the file")]
    public void A_json_file_binds()
    {
        var path = JsonFile("{ // a comment\n \"Logging\": { \"Level\": \"x\" },\n \"" + Section.ToLowerInvariant() + "\": { \"Provider\": \"postgres\", \"Port\": 5432, \"Pooling\": true, \"Host\": \"h\", \"Password\": null, },\n}");

        var options = OrmLiteOptions.FromJsonFile(path, Section);

        Assert.Equal("postgres", options.Provider);
        Assert.Equal(5432, options.Port);
        Assert.True(options.Pooling);
        Assert.Equal("h", options.Host);
        Assert.Null(options.Password);
    }

    private OrmLiteOptions From(string json) => OrmLiteOptions.FromJsonFile(JsonFile(json), "App:OrmLite");

    [Fact(DisplayName = "FromJsonFile reads a nested section path such as App:OrmLite, whatever the key case, "
        + "and still a flat property named like the whole path")]
    public void A_nested_section_path_binds()
    {
        var nested = OrmLiteOptions.FromJsonFile(
            JsonFile("{ \"app\": { \"ORMLITE\": { \"Provider\": \"sqlite\", \"Path\": \"x.db\" } } }"), "App:OrmLite");
        var flat = From("{ \"App:OrmLite\": { \"Provider\": \"postgres\" } }");
        var absent = From("{ \"App\": { \"Other\": { \"Provider\": \"x\" } } }");
        var scalar = From("{ \"App\": 3 }");

        Assert.Equal("sqlite", nested.Provider);
        Assert.Equal("x.db", nested.Path);
        Assert.Equal("postgres", flat.Provider);
        Assert.Null(absent.Provider);
        Assert.Null(scalar.Provider);
    }

    [Fact(DisplayName = "FromJsonFile refuses a missing file unless it is optional, and a nested key it does not know")]
    public void A_json_file_is_checked()
    {
        var missing = Path.Combine(_folder, "none.json");

        Assert.Throws<FileNotFoundException>(() => OrmLiteOptions.FromJsonFile(missing));
        Assert.Null(OrmLiteOptions.FromJsonFile(missing, optional: true).Provider);
        Assert.Null(OrmLiteOptions.FromJsonFile(JsonFile("{ \"Other\": {} }"), Section).Provider);
        var nested = Assert.Throws<ArgumentException>(() => OrmLiteOptions.FromJsonFile(JsonFile("{ \"" + Section + "\": { \"Extra\": { \"A\": 1 } } }"), Section));
        Assert.Contains("Extra:A", nested.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "Load takes appsettings.json and lets the environment override it setting by setting")]
    public void Load_overlays_the_environment_on_the_file()
    {
        File.WriteAllText(_baseFile, "{ \"" + Section + "\": { \"Provider\": \"sqlite\", \"Path\": \"file.db\", \"BusyTimeoutSeconds\": 3 } }");
        Env(Section + "__Path", "env.db");

        var options = OrmLiteOptions.Load(Section);

        Assert.Equal("sqlite", options.Provider);
        Assert.Equal("env.db", options.Path);
        Assert.Equal(3, options.BusyTimeoutSeconds);
    }
}
