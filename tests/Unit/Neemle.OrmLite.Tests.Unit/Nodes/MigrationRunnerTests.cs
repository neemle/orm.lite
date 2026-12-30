using System.Text;
using System.Text.RegularExpressions;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Tests.Corpus;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Nodes;

public sealed class MigrationRunnerTests
{
    private sealed record Block(string Kind, string Sql, string? Version);

    private static List<Block> Parse(string transcript)
    {
        var blocks = new List<Block>();
        foreach (var chunk in Regex.Split(transcript.TrimEnd('\n'), "\n(?=#\\d+ )"))
        {
            var lines = chunk.Split('\n');
            var kind = lines[0].Split(' ')[1];
            var sql = new StringBuilder();
            string? version = null;
            var inSql = false;
            foreach (var line in lines.Skip(1))
            {
                if (line == "    sql:") inSql = true;
                else if (inSql && line.StartsWith("        ", StringComparison.Ordinal)) sql.Append(sql.Length == 0 ? "" : "\n").Append(line[8..]);
                else if (line.StartsWith("    @v = String \"", StringComparison.Ordinal)) version = line["    @v = String \"".Length..^1];
                else inSql = false;
            }
            blocks.Add(new Block(kind, sql.ToString(), version));
        }
        return blocks;
    }

    private static async Task<string> RunAsync(IEnumerable<MigrationContribution> contributions, RecordingScript? script = null)
    {
        var log = new RecordingLog();
        var source = new RecordingDataSource(log, "primary", script);
        await MigrationRunner.RunAsync(source, PostgresProvider.Instance, contributions);
        return log.Render();
    }

    [Fact(DisplayName = "versions run in ordinal order whatever order they are supplied in, a blank operation is skipped, and each version is recorded with its own parameter")]
    public async Task Versions_run_in_ordinal_order()
    {
        MigrationContribution Of(string version, params string[] ops) => new(version, Reversibility.Reversible, _ => ops, null);

        var live = await RunAsync([Of("0200_b", "SELECT 2", "  "), Of("0100_a", "SELECT 1")]);

        var blocks = Parse(live);
        var sql = blocks.Select(b => b.Sql).Where(s => s.Length > 0).ToList();
        Assert.True(sql.IndexOf("SELECT 1") < sql.IndexOf("SELECT 2"));
        Assert.DoesNotContain("  ", sql);
        Assert.Equal(["0100_a", "0200_b"], blocks.Where(b => b.Version is not null && b.Sql.StartsWith("INSERT", StringComparison.Ordinal)).Select(b => b.Version));
        Assert.Contains("INSERT INTO \"schema_migrations\" (\"version\") VALUES (@v)", sql);
    }

    [Fact(DisplayName = "a version whose operations fail is not committed and the lock is released")]
    public async Task A_failing_version_releases_the_lock()
    {
        var log = new RecordingLog();
        var source = new RecordingDataSource(log, "primary");
        var failing = new MigrationContribution("0100_a", Reversibility.Reversible, _ => throw new InvalidOperationException("boom"), null);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => MigrationRunner.RunAsync(source, PostgresProvider.Instance, [failing]));

        Assert.Equal("boom", error.Message);
        var text = log.Render();
        Assert.DoesNotContain("COMMIT", text, StringComparison.Ordinal);
        Assert.Contains("pg_advisory_unlock(727274)", text.Split("pg_advisory_lock(727274)")[1], StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a provider without session locks is refused by name before the connection is opened")]
    public async Task A_provider_without_locks_is_refused_before_connecting()
    {
        var log = new RecordingLog();
        var source = new RecordingDataSource(log, "primary");

        var error = await Assert.ThrowsAsync<CapabilityNotSupportedException>(() => MigrationRunner.RunAsync(source, new NoLockProvider(), []));

        Assert.Equal(Capability.SessionLock, error.Capability);
        Assert.Empty(log.Lines);
    }

    private sealed class NoLockProvider : ISqlProvider
    {
        public string Id => "nolock";

        public CapabilitySet Capabilities { get; } = TestCapabilities.All(Support.Native).With(Capability.SessionLock, Support.None);

        public IMigrationPlanner Planner => new PostgresMigrationPlanner(this);

        public ISerializer CreateSerializer() => new PostgresSerializer();
    }
}
