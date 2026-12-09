namespace Neemle.OrmLite;

/// <summary>
/// <see cref="UnitOfWork.CommitAsync"/> was asked to commit a unit whose transaction the server has already aborted: a
/// statement of the unit failed or was cancelled while it ran, and PostgreSQL rolled the whole transaction back, so a
/// commit would keep nothing. Nothing was committed; the unit stays disposable and its disposal rolls it back. A caller
/// that caught the failed statement and wants to go on must undo it to a savepoint before it commits. The driver's
/// own exception, when it reported one, is the <see cref="Exception.InnerException"/>.
/// </summary>
public sealed class TransactionAbortedException : InvalidOperationException
{
    public TransactionAbortedException(string provider, Exception? inner = null)
        : base($"the {provider} transaction of this unit of work was aborted by the server after a statement of the unit "
            + "failed or was cancelled, so a commit would keep nothing. Nothing was committed: roll the unit back (dispose "
            + "it), or undo the failed statement to a savepoint before committing.", inner)
    {
        Provider = provider;
    }

    /// <summary>The id of the provider whose server aborted the transaction.</summary>
    public string Provider { get; }
}
