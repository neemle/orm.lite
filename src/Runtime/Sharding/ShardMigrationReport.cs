namespace Neemle.OrmLite;

/// <summary>The per-slot outcomes of a sharded migration, in slot order. Each SQLite file commits on its own: no outcome
/// here implies anything about another file, and there is no fleet-wide commit or rollback.</summary>
public sealed record ShardMigrationReport(IReadOnlyList<ShardSlotReport> Slots)
{
    /// <summary>True when every slot ended Applied or AlreadyCurrent.</summary>
    public bool Complete => Slots.All(s => s.Outcome is ShardSlotOutcome.Applied or ShardSlotOutcome.AlreadyCurrent);
}
