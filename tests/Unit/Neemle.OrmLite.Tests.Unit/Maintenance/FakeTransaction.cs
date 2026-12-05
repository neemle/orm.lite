using System.Data;
using System.Data.Common;

namespace Neemle.OrmLite.Tests.Unit.Maintenance;

// A transaction of the doubles, journalled: a commit, or a rollback when it is disposed without one.
internal sealed class FakeTransaction(FakeConnection connection, Journal journal) : DbTransaction
{
    internal bool Committed { get; private set; }

    internal bool RolledBack { get; private set; }

    internal bool IsDisposed { get; private set; }

    // The token the commit was asked with.
    internal CancellationToken CommitToken { get; private set; }

    protected override DbConnection DbConnection => connection;

    public override IsolationLevel IsolationLevel => IsolationLevel.Serializable;

    public override void Commit()
    {
        Committed = true;
        journal.Add("commit");
    }

    public override Task CommitAsync(CancellationToken cancellationToken)
    {
        CommitToken = cancellationToken;
        Commit();
        return Task.CompletedTask;
    }

    public override void Rollback()
    {
        RolledBack = true;
        journal.Add("rollback");
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !IsDisposed)
        {
            IsDisposed = true;
            if (!Committed && !RolledBack) Rollback();
        }
        base.Dispose(disposing);
    }
}
