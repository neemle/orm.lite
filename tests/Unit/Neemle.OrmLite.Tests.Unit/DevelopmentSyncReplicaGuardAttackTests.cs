// §803 reviewer test of ORML-118 (FULL, round 2), admitted as written; the only edits are this header, the Skip
//   constant and its use.
// HELD (§803.8): ORML-360 owes the refusal before the replica is observed. The test is allow-listed in tests/unit-
//   allowlist.txt and must pass when ORML-360 lands.
// Witness: R2-F7: ApplyAsync on ForReads() opened the replica (1 open) before the downstream refusal; docs promise
//   refusal before a connection opens.
using System;
using System.Threading.Tasks;
using Neemle.OrmLite;
using Neemle.OrmLite.Nodes;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit;

public sealed class DevelopmentSyncReplicaGuardAttackTests
{
    private const string Held = "HELD (§803.8): ORML-360 owes a ForReads() refusal before the replica is observed.";

    [Fact(Skip = Held)]
    public async Task Apply_refuses_a_reads_context_before_io()
    {
        ProviderRegistry.Register(ReplicaFactory.Instance);
        await using var replica = new DriverSource("recording-replica");
        await using var context = await OrmLite.OpenAsync(new OrmLiteOptions
        {
            Provider = ReplicaFactory.ProviderId,
            ReplicaDataSource = replica
        });

        var model = OrmSchema.Of("attack_replica_sync",
            EntityDescriptor.Of("Item", "replica_sync_items", true)
                .Property("Id", "id", ColumnType.Int32, false, true));

        var failure = await Record.ExceptionAsync(() =>
            DevelopmentSchemaSync.ApplyAsync(context.ForReads(), model));

        Assert.Equal(0, replica.Log.Opens);
        Assert.Empty(replica.Log.Commands);
        var refusal = Assert.IsType<InvalidOperationException>(failure);
        Assert.Contains("ForReads()", refusal.Message, StringComparison.Ordinal);
    }
}
