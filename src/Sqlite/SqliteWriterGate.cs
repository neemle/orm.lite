using System.Collections.Concurrent;
using Microsoft.Data.Sqlite;

namespace Neemle.OrmLite.Sqlite;

internal static class SqliteWriterGate
{
    private const int Busy = 5;

    private const string Marker = "orm.sqlite.writer-gate";

    private static readonly ConcurrentDictionary<string, SemaphoreSlim> Gates = new(StringComparer.Ordinal);

    internal static async ValueTask<IAsyncDisposable?> EnterAsync(string? key, TimeSpan timeout, CancellationToken ct)
    {
        if (key is null) return null;
        var gate = Gates.GetOrAdd(key, static _ => new SemaphoreSlim(1, 1));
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
