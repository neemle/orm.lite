using Microsoft.Data.Sqlite;

namespace Neemle.OrmLite.Sqlite;

internal static class SqliteWriterGate
{
    private const int Busy = 5;

    private const string Marker = "orm.sqlite.writer-gate";

    // One semaphore per database key, held weakly: it lives while a lease or a waiting call can reach it and is
    // reclaimed when none can, so the semaphores held follow the live databases. Never read AvailableWaitHandle of one:
    // it holds no unmanaged resource until then, which is why a reclaimed one needs no disposal.
    private static readonly GateRegistry<SemaphoreSlim> Gates = new();

    // The entries of the registry (the shells of reclaimed semaphores included) and a sweep of them: for the tests.
    internal static int GateCount => Gates.Count;

    internal static int SweepGates() => Gates.Sweep();

    internal static async ValueTask<IAsyncDisposable?> EnterAsync(string? key, TimeSpan timeout, CancellationToken ct)
    {
        if (key is null) return null;
        var gate = Gates.GetOrCreate(key, static () => new SemaphoreSlim(1, 1));
        if (!await gate.WaitAsync(timeout, ct))
            throw new SqliteException(
                $"the single-writer gate of database '{key}' was not free within {timeout.TotalSeconds:0.###} seconds; "
                + "another unit of work or write holds the write lock, and a statement that ignores it would wait on the file lock instead.",
                Busy) { Data = { [Marker] = true } };
        return new Lease(gate);
    }

    // Whether the failure is the gate's wait running out (its message names the database), so a caller that must not
    // show the name can tell it from any other busy error without reading the message.
    internal static bool IsGateWait(SqliteException failure) => failure.Data.Contains(Marker);

    private sealed class Lease(SemaphoreSlim gate) : IAsyncDisposable
    {
        private int _released;

        public ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _released, 1) == 0) gate.Release();
            return ValueTask.CompletedTask;
        }
    }
}
