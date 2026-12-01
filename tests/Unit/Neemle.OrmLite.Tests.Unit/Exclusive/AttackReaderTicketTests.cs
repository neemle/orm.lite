// Provenance (ORML-141, FULL, round 1): reviewer-authored test source, placed unchanged except this header. It FAILS at
// the head of the chain (7604eea) for the stated reason; DEV fixes the implementation and the test must then pass unedited
// (section 803.8: never deleted, never weakened).
using System.Data;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Exclusive;

public sealed class AttackReaderTicketTests
{
    [Fact]
    public async Task Rejected_reexecution_preserves_the_original_readers_ticket()
    {
        using var lane = DbLane.Enter(DbLaneKind.Background);
        var rig = GateRig.Of();
        var rows = new DataTable();
        rows.Columns.Add("value", typeof(int));
        rows.Rows.Add(42);
        rig.Background.Rows = rows;

        var command = rig.DataSource.CreateCommand("select value");
        var reader = await command.ExecuteReaderAsync().Within();
        Task<ExclusiveScope>? acquiring = null;

        try
        {
            var owner = Assert.Single(rig.Background.Connections);
            var refusal = new InvalidOperationException("connection is already open");

            rig.Background.OnOpen = _ =>
                owner.State == ConnectionState.Open
                    ? Task.FromException(refusal)
                    : Task.CompletedTask;

            await Assert.ThrowsAnyAsync<InvalidOperationException>(
                () => command.ExecuteNonQueryAsync().Within()).Within();

            Assert.Equal(ConnectionState.Open, owner.State);
            Assert.False(reader.IsClosed);
            Assert.True(await reader.ReadAsync().Within());
            Assert.Equal(42, reader.GetInt32(0));

            acquiring = rig.Maintenance.AcquireExclusiveAsync(
                new ExclusiveRequest { Timeout = TimeSpan.FromSeconds(2) });

            // HEAD grants immediately despite the still-open original reader.
            await Wait.StaysPending(acquiring);
        }
        finally
        {
            await reader.DisposeAsync().AsTask().Within();
            await command.DisposeAsync().AsTask().Within();

            if (acquiring is not null)
            {
                _ = await Record.ExceptionAsync(async () =>
                {
                    var scope = await acquiring.Within();
                    await scope.DisposeAsync().AsTask().Within();
                }).Within();
            }
        }
    }
}
