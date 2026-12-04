namespace Neemle.OrmLite;

/// <summary>
/// A sharded migration that stopped after it had started. <see cref="Report"/> keeps what is known about every slot:
/// earlier files stay committed, the failing one is reported as observed or Unknown, the later ones NotStarted. The
/// original failure (a cancellation included) is the inner exception, unchanged.
/// </summary>
public sealed class ShardMigrationException(ShardMigrationReport report, Exception inner)
    : InvalidOperationException(
        "sharded migration stopped; the report lists, per slot, what is committed and what is not.", inner)
{
    public ShardMigrationReport Report { get; } = report;
}
