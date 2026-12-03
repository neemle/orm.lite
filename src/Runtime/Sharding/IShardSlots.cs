namespace Neemle.OrmLite;

/// <summary>
/// The admitted slots of one sharded table, as the provider holds them: one file per slot, opened one at a time and
/// only after its identity is checked again. The members are the whole contract between the neutral core and the
/// provider.
/// </summary>
public interface IShardSlots : IAsyncDisposable
{
    /// <summary>The SQL dialect the slots speak; the core compiles its point statements for it.</summary>
    ISqlProvider SqlProvider { get; }

    /// <summary>
    /// Opens the slot's existing file, checks that it is still the admitted file and that its stamp names this set,
    /// slot, routing version and slot count, begins the provider's ordinary unit of work on that one connection and
    /// returns it. The unit is the caller's to commit and dispose. A missing, replaced or foreign file refuses; nothing
    /// is created and nothing is read from the file before the stamp has been verified.
    /// </summary>
    Task<UnitOfWork> BeginAsync(int slot, CancellationToken ct);

    /// <summary>Reads the slot's file without changing it: whether it exists and which migration versions it holds. A
    /// file that is not a stamped file of this set refuses.</summary>
    ValueTask<ShardSlotState> InspectAsync(int slot, CancellationToken ct);

    /// <summary>Creates the slot's absent file exclusively and stamps it; it never adopts an existing file.</summary>
    ValueTask CreateAsync(int slot, CancellationToken ct);

    /// <summary>Applies the versions of <paramref name="plan"/> the slot's file has not recorded, in version order,
    /// each in its own transaction of that one file.</summary>
    Task MigrateAsync(int slot, IReadOnlyList<MigrationContribution> plan, CancellationToken ct);
}
