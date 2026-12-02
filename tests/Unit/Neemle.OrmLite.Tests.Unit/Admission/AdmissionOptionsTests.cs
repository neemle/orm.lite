using System.Data.Common;
using Neemle.OrmLite.Tests.Unit.Exclusive;

namespace Neemle.OrmLite.Tests.Unit.Admission;

// ORML-142 S01 (AC-142-01): the admission limits bind like the other settings, from pairs, the environment, a file and
// code, and a limit below 1 is refused by its key at OrmLite.OpenAsync before the provider or any pool exists.
public sealed class AdmissionOptionsTests : IDisposable
{
    private const string Section = "OrmLiteAdmissionUnit";

    private const string RequestKey = "OrmLite:Admission:Request:MaxActive";

    private const string BackgroundKey = "OrmLite:Admission:Background:MaxActive";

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

    [Fact(DisplayName = "FromSettings binds both lane limits whatever the key case and whether the separator is a colon or a double underscore")]
    public void The_limits_bind_from_pairs()
    {
        var options = OrmLiteOptions.FromSettings(
        [
            new("OrmLite:Admission:Request:MaxActive", "2"),
            new("ormlite:ADMISSION:background:maxactive", "7"),
        ]);
        var underscored = OrmLiteOptions.FromSettings(
        [
            new("OrmLite__Admission__Request__MaxActive", "3"),
            new("OrmLite__Admission__Background__MaxActive", "4"),
        ]);

        Assert.Equal(2, options.Admission.Request.MaxActive);
        Assert.Equal(7, options.Admission.Background.MaxActive);
        Assert.Equal(3, underscored.Admission.Request.MaxActive);
        Assert.Equal(4, underscored.Admission.Background.MaxActive);
    }

    [Fact(DisplayName = "a limit nobody gave stays null on each lane, and an explicit null value leaves it unset")]
    public void Unset_limits_stay_null()
    {
        var options = OrmLiteOptions.FromSettings([new("OrmLite:Provider", "sqlite"), new(RequestKey, null)]);
        var one = OrmLiteOptions.FromSettings([new(BackgroundKey, "5")]);

        Assert.Null(options.Admission.Request.MaxActive);
        Assert.Null(options.Admission.Background.MaxActive);
        Assert.Null(one.Admission.Request.MaxActive);
        Assert.Equal(5, one.Admission.Background.MaxActive);
        Assert.NotNull(new OrmLiteOptions().Admission);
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

    [Fact(DisplayName = "code sets the limits on the options object and a limit that is not set does not erase the other lane")]
    public void Code_sets_the_limits()
    {
        var options = new OrmLiteOptions();
        options.Admission.Request.MaxActive = 2;

        Assert.Equal(2, options.Admission.Request.MaxActive);
        Assert.Null(options.Admission.Background.MaxActive);
    }

    [Theory(DisplayName = "FromSettings refuses a limit that is not a whole number, naming the key and the value")]
    [InlineData(RequestKey)]
    [InlineData(BackgroundKey)]
    public void A_malformed_number_is_refused(string key)
    {
        var refused = Assert.Throws<FormatException>(() => OrmLiteOptions.FromSettings([new(key, "many")]));

        Assert.Contains($"'{key}' is 'many'", refused.Message, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "an Admission key that is no lane limit is refused by name: there is no queue length, queue timeout, switch or Ops limit")]
    [InlineData("OrmLite:Admission:QueueLength")]
    [InlineData("OrmLite:Admission:QueueTimeout")]
    [InlineData("OrmLite:Admission:Enabled")]
    [InlineData("OrmLite:Admission:Ops:MaxActive")]
    [InlineData("OrmLite:Admission:Request:QueueLength")]
    [InlineData("OrmLite:Admission:Request:Enabled")]
    [InlineData("OrmLite:Admission:Background:Timeout")]
    [InlineData("OrmLite:Admission")]
    public void An_unknown_admission_key_is_refused(string key)
    {
        var refused = Assert.Throws<ArgumentException>(() => OrmLiteOptions.FromSettings([new(key, "5")]));

        Assert.Contains($"'{key}'", refused.Message, StringComparison.Ordinal);
        Assert.Contains("Request:MaxActive", refused.Message, StringComparison.Ordinal);
        Assert.Contains("Background:MaxActive", refused.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the refusal of an unknown top-level key lists the Admission limits among the valid ones")]
    public void The_unknown_key_refusal_lists_the_admission_limits()
    {
        var refused = Assert.Throws<ArgumentException>(() => OrmLiteOptions.FromSettings([new("OrmLite:Queue", "5")]));

        Assert.Contains("Admission:{Request:MaxActive, Background:MaxActive}", refused.Message, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "OpenAsync refuses a limit below 1 on either lane with an ArgumentOutOfRangeException named by the full key, before the provider or any pool is created")]
    [InlineData(0, null, RequestKey)]
    [InlineData(-3, null, RequestKey)]
    [InlineData(null, 0, BackgroundKey)]
    [InlineData(null, -1, BackgroundKey)]
    [InlineData(2, 0, BackgroundKey)]
    public async Task A_limit_below_one_is_refused_before_anything_exists(int? request, int? background, string key)
    {
        var factory = CountingFactory.Register();
        var options = new OrmLiteOptions { Provider = factory.Id };
        options.Admission.Request.MaxActive = request;
        options.Admission.Background.MaxActive = background;

        var refused = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => OrmLite.OpenAsync(options));

        Assert.Equal(key, refused.ParamName);
        Assert.Contains(key, refused.Message, StringComparison.Ordinal);
        Assert.Equal(0, factory.Providers);
        Assert.Equal(0, factory.Sources);
    }

    [Fact(DisplayName = "the replica-conflict check still comes before the limit check")]
    public async Task The_replica_conflict_comes_first()
    {
        var factory = CountingFactory.Register();
        var options = new OrmLiteOptions { Provider = factory.Id, ReplicaConnectionString = "Host=replica" };
        options.Admission.Request.MaxActive = 0;
        options.ReplicaDataSource = new GateSource("replica", new GateLog());

        var refused = await Assert.ThrowsAsync<InvalidOperationException>(() => OrmLite.OpenAsync(options));

        Assert.Contains("not both", refused.Message, StringComparison.Ordinal);
        Assert.Equal(0, factory.Providers);
    }

    [Theory(DisplayName = "a limit of 1 or more, or none, opens the context")]
    [InlineData(null, null)]
    [InlineData(1, null)]
    [InlineData(null, 1)]
    [InlineData(2, 5)]
    public async Task A_valid_limit_opens(int? request, int? background)
    {
        var factory = CountingFactory.Register();
        var options = new OrmLiteOptions { Provider = factory.Id };
        options.Admission.Request.MaxActive = request;
        options.Admission.Background.MaxActive = background;

        await using var context = await OrmLite.OpenAsync(options);

        Assert.Equal(1, factory.Providers);
        Assert.True(factory.Sources >= 3);
    }

    // A factory over the gate doubles that counts what OrmLite.OpenAsync asks of it.
    private sealed class CountingFactory(string id) : IProviderFactory
    {
        private readonly GateLog _log = new();

        private int _providers;

        private int _sources;

        internal int Providers => Volatile.Read(ref _providers);

        internal int Sources => Volatile.Read(ref _sources);

        public string Id => id;

        internal static CountingFactory Register()
        {
            var factory = new CountingFactory("admission-options-" + Guid.NewGuid().ToString("N"));
            ProviderRegistry.Register(factory);
            return factory;
        }

        public ISqlProvider CreateProvider(OrmLiteOptions options)
        {
            Interlocked.Increment(ref _providers);
            return new GateProvider(_log) { Key = GateRig.NewKey() };
        }

        public DbDataSource CreateDataSource(OrmLiteOptions options, DbLaneKind lane)
        {
            Interlocked.Increment(ref _sources);
            return new GateSource(lane.ToString(), _log);
        }
    }
}
