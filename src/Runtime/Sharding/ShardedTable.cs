namespace Neemle.OrmLite;

/// <summary>
/// One logical table whose rows live in at least two database files. It offers exactly four keyed operations and a
/// migration, and nothing else: no query, no keyless read or write, no caller-supplied transaction or connection, and
/// no operation over several files at once. A row's slot is <see cref="ShardRouting.SlotOf"/> of its routing key,
/// always one file per call; a call that cannot reach exactly that file refuses instead of reading or writing another.
/// </summary>
public sealed class ShardedTable<T> : IAsyncDisposable where T : class
{
    private readonly IShardSlots _slots;

    private readonly ShardBinding<T> _binding;

    private readonly ShardSnapshot _snapshot;

    private int _disposed;

    internal ShardedTable(IShardSlots slots, ShardBinding<T> binding, ShardSnapshot snapshot)
    {
        _slots = slots;
        _binding = binding;
        _snapshot = snapshot;
    }

    /// <summary>The number of slots (files) of the frozen layout.</summary>
    public int SlotCount => _snapshot.Count;

    /// <summary>Writes the row into the file its routing key selects.</summary>
    public Task InsertAsync(T row, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(row);
        var (shard, id) = (_binding.ShardOf(row), _binding.IdOf(row));
        var values = Checked(row, shard, id);
        return RunAsync(shard, id, async unit =>
        {
            await unit.ExecuteAsync(ShardStatements.Insert(_binding, values), ct);
            return 0;
        }, ct);
    }

    /// <summary>Reads the row with this routing key and this primary key from the one file the key selects, or
    /// null.</summary>
    public Task<T?> GetAsync(long shardKey, Guid id, CancellationToken ct = default) =>
        RunAsync(shardKey, id, async unit =>
        {
            var rows = await unit.RowsAsync(ShardStatements.Get(_binding, shardKey, id), _binding.Map, ct);
            return rows.Count == 0 ? null : rows.Single();
        }, ct);

    /// <summary>Replaces every non-key column of the row addressed by both keys and returns the rows changed (0 or 1).
    /// The replacement must carry the same two keys; neither key is ever assigned.</summary>
    public Task<int> UpdateAsync(long shardKey, Guid id, T replacement, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(replacement);
        var values = Checked(replacement, shardKey, id);
        if (_binding.ShardOf(replacement) != shardKey || _binding.IdOf(replacement) != id)
            throw new ShardingRefusedException(ShardingRefusalKind.InvalidKey, "key",
                "the replacement does not carry the keys that address the row.");
        return RunAsync(shardKey, id, unit =>
            unit.ExecuteAsync(ShardStatements.Update(_binding, shardKey, id, values), ct), ct);
    }

    /// <summary>Deletes the row addressed by both keys from the one file the key selects and returns the rows
    /// removed.</summary>
    public Task<int> DeleteAsync(long shardKey, Guid id, CancellationToken ct = default) =>
        RunAsync(shardKey, id, unit => unit.ExecuteAsync(ShardStatements.Delete(_binding, shardKey, id), ct), ct);

    /// <summary>
    /// Creates the absent files and applies the plan to every file in slot order, each file in its own transactions.
    /// The plan and every existing file are checked first, so a known-invalid set changes nothing. A stop after the
    /// first change throws <see cref="ShardMigrationException"/> with what each slot is known to hold; nothing is
    /// rolled back.
    /// </summary>
    public Task<ShardMigrationReport> MigrateAsync(ShardMigrationPlan plan, CancellationToken ct = default)
    {
        ThrowIfDisposed();
        ShardMigrationBinding.Require(plan, _slots.SqlProvider, _binding.Descriptor,
            (_binding.ShardColumn, _binding.IdColumn));
        return ShardMigrator.RunAsync(_slots, _snapshot, plan, ct);
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0) await _slots.DisposeAsync();
    }

    private object?[] Checked(T row, long shard, Guid id)
    {
        if (id == Guid.Empty)
            throw new ShardingRefusedException(ShardingRefusalKind.InvalidKey, "key", "the primary key is empty.");
        var values = _binding.Values(row);
        var columns = _binding.Descriptor.Columns;
        var agrees = values.Length == columns.Count
            && Equals(values[Ordinal(_binding.ShardColumn)], shard) && Equals(values[Ordinal(_binding.IdColumn)], id);
        if (!agrees)
            throw new ShardingRefusedException(ShardingRefusalKind.InvalidKey, "key",
                "the values of the row do not match its key reads.");
        return values;
    }

    private int Ordinal(ColumnDescriptor column) => _binding.Descriptor.Columns.ToList().IndexOf(column);

    private async Task<TResult> RunAsync<TResult>(
        long shardKey, Guid id, Func<UnitOfWork, Task<TResult>> work, CancellationToken ct)
    {
        ThrowIfDisposed();
        if (id == Guid.Empty)
            throw new ShardingRefusedException(ShardingRefusalKind.InvalidKey, "key", "the primary key is empty.");
        var slot = ShardRouting.SlotOf(shardKey, _snapshot.Count);
        var unit = await _slots.BeginAsync(slot, ct);
        TResult result;
        try
        {
            await RequireSchemaAsync(unit, slot, ct);
            result = await work(unit);
            await unit.CommitAsync();
        }
        catch (Exception primary)
        {
            await ReleaseAfterFailureAsync(unit, primary);
            throw;
        }
        await ReleaseAfterCommitAsync(unit);
        return result;
    }

    // The primary failure stays the exception the caller sees, whatever the release does, and the release is not
    // skipped because the call's token is cancelled (it never looks at the token).
    private static async Task ReleaseAfterFailureAsync(UnitOfWork unit, Exception primary)
    {
        try
        {
            await unit.DisposeAsync();
        }
        catch (Exception cleanup)
        {
            primary.Data["orm.shard.cleanup"] = cleanup.GetType().Name;
        }
    }

    // After a commit the change is made: a release that fails is reported as such, never as a failed operation.
    private static async Task ReleaseAfterCommitAsync(UnitOfWork unit)
    {
        try
        {
            await unit.DisposeAsync();
        }
        catch (Exception cleanup)
        {
            throw new ShardCleanupException(cleanup);
        }
    }

    // The file's table must have exactly the mapped columns, read on the unit's own connection and transaction before
    // any statement of the call, so a file whose schema drifted is refused instead of failing in the middle of a
    // statement.
    private async Task RequireSchemaAsync(UnitOfWork unit, int slot, CancellationToken ct)
    {
        var catalog = _slots.SqlProvider.CreateCatalog(unit.Connection, unit.Transaction);
        var found = (await catalog.ColumnsAsync(_binding.Descriptor.Table, ct)).Select(c => c.Name)
            .Order(StringComparer.OrdinalIgnoreCase);
        var expected = _binding.Descriptor.Columns.Select(c => c.Column).Order(StringComparer.OrdinalIgnoreCase);
        if (!found.SequenceEqual(expected, StringComparer.OrdinalIgnoreCase))
            throw new ShardingRefusedException(ShardingRefusalKind.IdentityMismatch, "open",
                "the file's table does not have the mapped columns.", ShardSnapshot.IdOf(slot));
    }

    private void ThrowIfDisposed()
    {
        if (Volatile.Read(ref _disposed) != 0)
            throw new ShardingRefusedException(ShardingRefusalKind.Disposed, "dispose",
                "the sharded table is disposed.");
    }
}
