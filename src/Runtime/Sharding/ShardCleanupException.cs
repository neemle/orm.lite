namespace Neemle.OrmLite;

/// <summary>
/// The operation committed, and releasing its connection, transaction or writer gate then failed. The change is made
/// and <see cref="Committed"/> says so; the cleanup failure is the inner exception, unchanged. It is never raised when
/// the operation itself failed: then the operation's own exception is what you see, with the cleanup failure's type
/// name in its <c>Data["orm.shard.cleanup"]</c>.
/// </summary>
public sealed class ShardCleanupException(Exception cleanup)
    : InvalidOperationException("the operation committed, but releasing its resources failed.", cleanup)
{
    public bool Committed => true;
}
