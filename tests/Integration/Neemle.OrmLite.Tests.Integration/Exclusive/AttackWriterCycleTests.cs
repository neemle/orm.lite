// Provenance (ORML-141, FULL, round 1): reviewer-authored test source, placed unchanged except this header. It FAILS at
// the head of the chain (7604eea) for the stated reason; DEV fixes the implementation and the test must then pass unedited
// (section 803.8: never deleted, never weakened).
using System.Data.Common;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.Exclusive;

public sealed class AttackWriterCycleTests
{
    [Fact]
    public async Task Admitted_operations_finish_without_forcing_acquisition_to_time_out()
    {
        var db = await ExclusiveDatabase.OpenAsync("sqlite").Within();
        using var stop = new CancellationTokenSource();
        using var lane = DbLane.Enter(DbLaneKind.Background);

        IAsyncDisposable? writer = null;
        Task? unitWork = null;
        Task? writerWork = null;
        Task<ExclusiveScope>? acquiring = null;
        ExclusiveScope? scope = null;
        var unitReachedTransaction = 0;
        var writerReachedConnection = 0;

        try
        {
            writer = await db.Context.Provider
                .EnterWriteAsync(db.Context.DataSource, stop.Token)
                .AsTask().Within();
            Assert.NotNull(writer);

            async Task RunUnitAsync()
            {
                var unit = await UnitOfWork.BeginAsync(db.Context, stop.Token).Within();
                try
                {
                    Volatile.Write(ref unitReachedTransaction, 1);
                }
                finally
                {
                    await unit.DisposeAsync().AsTask().Within();
                }
            }

            async Task RunWriterAsync()
            {
                DbConnection? connection = null;
                try
                {
                    connection = await db.Context.DataSource
                        .OpenConnectionAsync(stop.Token).AsTask().Within();
                    Volatile.Write(ref writerReachedConnection, 1);
                }
                finally
                {
                    try
                    {
                        if (connection is not null)
                            await connection.DisposeAsync().AsTask().Within();
                    }
                    finally
                    {
                        await writer!.DisposeAsync().AsTask().Within();
                    }
                }
            }

            unitWork = RunUnitAsync();
            await Waits.StaysPending(unitWork);

            // At this HEAD, U has opened its connection and holds one ticket.
            // A fix may instead defer U's admission until it owns the writer gate.
            var unitWasAdmitted = lane.HeldLeases != 0;

            acquiring = db.Maintenance.AcquireExclusiveAsync(
                new ExclusiveRequest { Timeout = TimeSpan.FromSeconds(4) },
                stop.Token);

            writerWork = RunWriterAsync();

            // HEAD fails here with the acquisition's TimeoutException.
            scope = await acquiring.WaitAsync(TimeSpan.FromSeconds(6));

            if (unitWasAdmitted)
            {
                Assert.Equal(1, Volatile.Read(ref writerReachedConnection));
                Assert.Equal(1, Volatile.Read(ref unitReachedTransaction));
            }

            await scope.DisposeAsync().AsTask().Within();
            await Task.WhenAll(unitWork, writerWork).Within();
        }
        finally
        {
            await stop.CancelAsync().Within();

            if (scope is not null)
                await scope.DisposeAsync().AsTask().Within();

            if (writer is not null)
                await writer.DisposeAsync().AsTask().Within();

            if (writerWork is not null)
                _ = await Record.ExceptionAsync(() => writerWork.Within()).Within();

            if (unitWork is not null)
                _ = await Record.ExceptionAsync(() => unitWork.Within()).Within();

            if (acquiring is not null)
            {
                _ = await Record.ExceptionAsync(async () =>
                {
                    var granted = await acquiring.Within();
                    await granted.DisposeAsync().AsTask().Within();
                }).Within();
            }

            await db.DisposeAsync().AsTask().Within();
        }
    }
}
