// §803 reviewer test of ORML-126 (FULL, round 1), admitted as written; the only edits are this header and the Nodes import.
// Witness: F1: RefreshMaterializedViewAsync on a ForReads() context opened a connection on the replica and ran the refresh there (expected 0 opens).
using System;
using System.Threading.Tasks;
using Neemle.OrmLite;
using Neemle.OrmLite.Nodes;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit;

public sealed class MaterializedRefreshReplicaGuardTests
{
    private sealed class Snapshot
    {
        public int Id { get; set; }
    }

    [Fact]
    public async Task Refresh_on_a_reads_context_is_refused_before_io()
    {
        OrmMeta.Register<Snapshot>(
            EntityDescriptor.Of(
                    typeof(Snapshot).FullName!, "review_replica_snapshot", false)
                .Property(nameof(Snapshot.Id), "id",
                    ColumnType.Int32, false, false)
                .MaterializedView());

        ProviderRegistry.Register(ReplicaFactory.Instance);
        await using var replica = new DriverSource("recording-replica");
        await using var context = await OrmLite.OpenAsync(new OrmLiteOptions
        {
            Provider = ReplicaFactory.ProviderId,
            ReplicaDataSource = replica
        });

        var error = await Record.ExceptionAsync(
            () => context.ForReads().RefreshMaterializedViewAsync<Snapshot>());

        Assert.Equal(0, replica.Log.Opens);
        Assert.Empty(replica.Log.Commands);
        var refusal = Assert.IsType<InvalidOperationException>(error);
        Assert.Contains("ForReads()", refusal.Message, StringComparison.Ordinal);
    }
}
