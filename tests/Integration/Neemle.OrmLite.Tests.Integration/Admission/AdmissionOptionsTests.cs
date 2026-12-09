using System.Data.Common;
using Neemle.OrmLite.Tests.Integration.Exclusive;

namespace Neemle.OrmLite.Tests.Integration.Admission;

// ORML-142 S01 (AC-142-01): the admission limits bind like the other settings, from pairs, the environment, a file and
// code, and a limit below 1 is refused by its key at OrmLite.OpenAsync before the provider or any pool exists.
[Collection(ProcessStateCollection.Name)]
public sealed class AdmissionOptionsTests : IDisposable
{
    private const string Section = "OrmLiteAdmissionUnit";

    private readonly string _folder = Directory.CreateTempSubdirectory("ormlite-admission-unit-").FullName;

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

    [Fact(DisplayName = "FromEnvironment reads both lane limits from Section__Admission__Lane__MaxActive variables")]
    public void The_environment_binds()
    {
        Env(Section + "__Admission__Request__MaxActive", "2");
        Env(Section + "__Admission__Background__MaxActive", "6");

        var options = OrmLiteOptions.FromEnvironment(Section);

        Assert.Equal(2, options.Admission.Request.MaxActive);
        Assert.Equal(6, options.Admission.Background.MaxActive);
    }

    [Fact(DisplayName = "FromJsonFile reads the limits from the nested Admission object, as numbers")]
    public void A_json_file_binds()
    {
        var path = Path.Combine(_folder, "settings.json");
        File.WriteAllText(path, "{ \"" + Section + "\": { \"Admission\": { \"Request\": { \"MaxActive\": 9 }, \"Background\": { \"MaxActive\": 3 } } } }");

        var options = OrmLiteOptions.FromJsonFile(path, Section);

        Assert.Equal(9, options.Admission.Request.MaxActive);
        Assert.Equal(3, options.Admission.Background.MaxActive);
    }

    [Fact(DisplayName = "Load lets an environment variable override a limit of the settings file, lane by lane")]
    public void The_environment_overrides_the_file()
    {
        File.WriteAllText(_baseFile, "{ \"" + Section + "\": { \"Admission\": { \"Request\": { \"MaxActive\": 9 }, \"Background\": { \"MaxActive\": 3 } } } }");
        Env(Section + "__Admission__Request__MaxActive", "2");

        var options = OrmLiteOptions.Load(Section);

        Assert.Equal(2, options.Admission.Request.MaxActive);
        Assert.Equal(3, options.Admission.Background.MaxActive);
    }
}
