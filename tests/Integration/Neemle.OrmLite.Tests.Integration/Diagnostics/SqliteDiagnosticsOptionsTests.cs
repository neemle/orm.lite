using Xunit;

namespace Neemle.OrmLite.Tests.Integration.Diagnostics;

[Collection(ProcessStateCollection.Name)]
public sealed class SqliteDiagnosticsOptionsTests
{
    [Fact(DisplayName = "the diagnostics settings load from a JSON block and an environment variable overrides one of them")]
    public void Json_block_and_environment_overlay()
    {
        var inherited = Environment.GetEnvironmentVariables().Keys.Cast<string>()
            .Where(name => name.StartsWith("OrmLiteDiag__", StringComparison.OrdinalIgnoreCase))
            .ToDictionary(name => name, Environment.GetEnvironmentVariable);
        var variable = "OrmLiteDiag__Diagnostics__StatementLevel";
        var directory = Directory.CreateTempSubdirectory("ormlite-diag-");
        try
        {
            var path = Path.Combine(directory.FullName, "settings.json");
            File.WriteAllText(path, """{ "OrmLiteDiag": { "Provider": "sqlite", "Diagnostics": { "SlowThresholdMilliseconds": 200, "StatementLevel": "Trace" } } }""");
            foreach (var name in inherited.Keys) Environment.SetEnvironmentVariable(name, null);
            Environment.SetEnvironmentVariable(variable, "Warning");

            var options = OrmLiteOptions.FromJsonFile(path, "OrmLiteDiag");
            Assert.Equal(OrmLogLevel.Trace, options.Diagnostics.StatementLevel);
            Assert.Equal(200, options.Diagnostics.SlowThresholdMilliseconds);

            var overlay = OrmLiteOptions.FromEnvironment("OrmLiteDiag");
            Assert.Equal(OrmLogLevel.Warning, overlay.Diagnostics.StatementLevel);
            Assert.Equal(0, overlay.Diagnostics.SlowThresholdMilliseconds);
        }
        finally
        {
            Environment.SetEnvironmentVariable(variable, null);
            foreach (var (name, value) in inherited) Environment.SetEnvironmentVariable(name, value);
            directory.Delete(recursive: true);
        }
    }

    [Fact(DisplayName = "a level or threshold with no sink, and a rate or length out of range, are refused when the context opens")]
    public async Task Misconfiguration_is_refused_at_open()
    {
        await Refused(o => o.StatementLevel = OrmLogLevel.Debug, "no Sink");
        await Refused(o => o.SlowThresholdMilliseconds = 5, "no Sink");
        await Refused(o => o.TransactionLevel = OrmLogLevel.Debug, "no Sink");
        await Refused(o => { o.Sink = new Quiet(); o.SampleRate = 0; }, "SampleRate");
        await Refused(o => { o.Sink = new Quiet(); o.SampleRate = 1.5; }, "SampleRate");
        await Refused(o => { o.Sink = new Quiet(); o.ParameterMaxLength = 0; }, "ParameterMaxLength");
        await Refused(o => { o.Sink = new Quiet(); o.SlowThresholdMilliseconds = -1; }, "SlowThresholdMilliseconds");
    }

    private static async Task Refused(Action<OrmLiteDiagnosticsOptions> configure, string mention)
    {
        Sqlite.SqliteProviderFactory.Register();
        var options = new OrmLiteOptions { Provider = "sqlite", Path = Path.Combine(Path.GetRandomFileName(), "never-opened.db") };
        configure(options.Diagnostics);
        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(() => OrmLite.OpenAsync(options));
        Assert.Contains(mention, thrown.Message, StringComparison.Ordinal);
    }

    private sealed class Quiet : IOrmDiagnosticsSink
    {
        public void OnStatement(StatementEvent statement)
        {
        }

        public void OnTransaction(TransactionEvent transaction)
        {
        }
    }
}
