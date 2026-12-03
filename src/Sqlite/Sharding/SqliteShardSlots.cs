using System.Data.Common;
using Microsoft.Data.Sqlite;
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Sqlite;

/// <summary>
/// The admitted slots of one sharded table over SQLite. Every file is reached by its own unpooled, existing-only
/// connection (the file is never created by an ordinary operation), only after its path was checked against the identity
/// admitted for it, and only after its stamp was verified on that same connection and transaction.
/// </summary>
internal sealed class SqliteShardSlots : IShardSlots
{
    private readonly ShardSnapshot _snapshot;

    private readonly SqliteShardAdmission _admission;

    private readonly SqliteProvider _provider = SqliteProvider.Instance;

    private readonly OrmContext[] _contexts;

    internal SqliteShardSlots(ShardSnapshot snapshot, SqliteShardAdmission admission)
    {
        _snapshot = snapshot;
        _admission = admission;
        _contexts = admission.Files.Select(f => ContextOf(Source(f.Path, SqliteOpenMode.ReadWrite))).ToArray();
    }

    public ISqlProvider SqlProvider => _provider;

    public async Task<UnitOfWork> BeginAsync(int slot, CancellationToken ct)
    {
        var file = _admission.Files[slot];
        _admission.Acquire(file);
        var unit = await UnitOfWork.BeginAsync(_contexts[slot], ct);
        try
        {
            var rows = await unit.RowsAsync(SqliteShardStamp.Read(), SqliteShardStamp.Map, ct);
            SqliteShardStamp.Require(rows, _snapshot, slot);
            return unit;
        }
        catch (DbException)
        {
            await unit.DisposeAsync();
            throw SqliteShardStamp.Mismatch(slot, "the file holds no readable stamp.");
        }
        catch
        {
            await unit.DisposeAsync();
            throw;
        }
    }

    public async ValueTask<ShardSlotState> InspectAsync(int slot, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var file = _admission.Files[slot];
        if (_admission.Present(file) is null) return ShardSlotState.Absent;
        await using var source = Source(file.Path, SqliteOpenMode.ReadOnly);
        await using var connection = await source.OpenConnectionAsync(ct);
        try
        {
            var stamp = await SqliteShardReads.RowsAsync(connection, SqliteShardStamp.Read(), SqliteShardStamp.Map, ct);
            SqliteShardStamp.Require(stamp, _snapshot, slot);
            return new ShardSlotState(true, await HistoryAsync(connection, ct));
        }
        catch (DbException)
        {
            throw SqliteShardStamp.Mismatch(slot, "the file holds no readable stamp or history.");
        }
    }

    public async ValueTask CreateAsync(int slot, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var file = _admission.Files[slot];
        if (_admission.Present(file) is not null)
            throw SqliteShardStamp.Mismatch(slot, "the file exists; an existing file is never adopted.");
        SqliteShardFiles.CreateExclusively(file);
        _admission.Adopt(file);
        await using var source = Source(file.Path, SqliteOpenMode.ReadWrite);
        await SqliteProviderFactory.Instance.InitializeAsync(new OrmLiteOptions(), source, ct);
        await MigrationRunner.ApplyAsync(source, _provider, SqliteShardStamp.Create(_snapshot, slot), ct);
    }

    public async Task MigrateAsync(int slot, IReadOnlyList<MigrationContribution> plan, CancellationToken ct)
    {
        await using (await BeginAsync(slot, ct))
        {
        }
        await using var source = Source(_admission.Files[slot].Path, SqliteOpenMode.ReadWrite);
        await MigrationRunner.RunAsync(source, _provider, plan, ct);
    }

    public async ValueTask DisposeAsync()
    {
        var cleanup = new List<Exception>();
        foreach (var context in _contexts)
        {
            try
            {
                await context.DisposeAsync();
            }
            catch (Exception failure)
            {
                cleanup.Add(failure);
            }
        }
        if (cleanup.Count > 0) throw new AggregateException(cleanup);
    }

    private static async Task<IReadOnlyList<string>> HistoryAsync(DbConnection connection, CancellationToken ct)
    {
        var catalog = SqliteProvider.Instance.CreateCatalog(connection);
        if (!await catalog.TableExistsAsync(MigrationRunner.HistoryTable, ct)) return [];
        var read = MigrationRunner.ReadApplied();
        return await SqliteShardReads.RowsAsync(connection, read, r => r.GetString(0), ct);
    }

    private static OrmContext ContextOf(SqliteDataSource source) => new(source, SqliteProvider.Instance, [source]);

    private static SqliteDataSource Source(string path, SqliteOpenMode mode) => new(
        new SqliteConnectionStringBuilder
        {
            DataSource = path, Mode = mode, Pooling = false, ForeignKeys = true, RecursiveTriggers = true,
            DefaultTimeout = (int)SqliteProvider.DefaultBusyTimeout.TotalSeconds,
        }.ConnectionString, SqliteProvider.MinimumVersion);
}
