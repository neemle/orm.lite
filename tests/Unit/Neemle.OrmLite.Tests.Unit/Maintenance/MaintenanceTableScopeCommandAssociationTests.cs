using System.Data.Common;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Maintenance;

// Provenance (ORML-365, FULL, round 1, finding B-4): the operation's command is associated with the guard's
// transaction by the core itself, not by the connection's CreateCommand, so a provider's connection that does not
// attach it still runs the ANALYZE inside the transaction.
public sealed class MaintenanceTableScopeCommandAssociationTests
{
    [Fact(DisplayName = "the table-scope ANALYZE command is associated with the transaction the guard returned")]
    public async Task The_command_carries_the_guard_transaction()
    {
        var rig = Rig.Of(j => new ScriptedProvider(j) { Scopes = true });

        await rig.Maintenance.AnalyzeAsync(new AnalyzeRequest { Table = Fixtures.Table("a") });

        var command = (DbCommand)Assert.Single(rig.Ops.Commands);
        Assert.Same(Assert.Single(rig.Ops.Transactions), command.Transaction);
    }

    // Provenance (ORML-365, QA, round 1, finding F-QA-3): the REINDEX call site passes the transaction too.
    [Fact(DisplayName = "the table-scope REINDEX command is associated with the transaction the guard returned")]
    public async Task The_reindex_command_carries_the_guard_transaction()
    {
        var rig = Rig.Of(j => new ScriptedProvider(j) { Scopes = true });

        await rig.Maintenance.ReindexAsync(new ReindexRequest { Table = Fixtures.Table("a") });

        var command = (DbCommand)Assert.Single(rig.Ops.Commands);
        Assert.Same(Assert.Single(rig.Ops.Transactions), command.Transaction);
    }
}
