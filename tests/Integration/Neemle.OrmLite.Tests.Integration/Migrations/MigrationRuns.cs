using System.Data.Common;
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

// What the timeout tests of both engines share: one migration as a list of raw statements for one provider id, the
// history read back, and the elapsed-time window a limit of about a second is held to.
internal static class MigrationRuns
{
    public static MigrationContribution Plan(
        string version, string providerId, MigrationOptions? options, params string[] statements) =>
        Of(version, statements.Select(s => (Node)new RawSql(providerId, s)).ToList(), options);

    private static MigrationContribution Of(string version, IReadOnlyList<Node> nodes, MigrationOptions? options) =>
        options is null
            ? MigrationContribution.Of(version, Reversibility.Irreversible, nodes)
            : MigrationContribution.Of(version, Reversibility.Irreversible, nodes, options);

    // The contribution runs `before` after the run has read the history and before the unit begins, so a lock taken
    // there is taken between the two: the history bootstrap is not held up by it, the unit is.
    public static MigrationContribution Before(MigrationContribution contribution, Action before)
    {
        var nodes = contribution.Nodes!;
        var plan = contribution.Plan;
        return contribution with
        {
            Nodes = provider =>
            {
                before();
                return nodes(provider);
            },
            Plan = plan is null ? null : provider =>
            {
                before();
                return plan(provider);
            },
        };
    }

    public static async Task<long> ScalarAsync(DbConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToInt64(await command.ExecuteScalarAsync());
    }

    // The window of a wait that was cut at about `limit`: not before it, and far short of the engine's own default.
    public static void AssertCutAt(TimeSpan elapsed, TimeSpan limit)
    {
        Assert.True(elapsed >= limit - TimeSpan.FromMilliseconds(300), $"gave up after {elapsed}, before the limit of {limit}");
        Assert.True(elapsed < TimeSpan.FromSeconds(12), $"waited {elapsed} for a limit of {limit}");
    }
}
