using System.Data.Common;
using Npgsql;

namespace Neemle.OrmLite.Postgres;

public sealed partial class PostgresProvider
{
    // in_failed_sql_transaction: what every statement but ROLLBACK reports after the server aborted the transaction.
    private const string AbortedTransactionState = "25P02";

    // PostgreSQL answers COMMIT of an aborted transaction with ROLLBACK and no error, so the driver's Commit returns
    // normally and the unit would report a commit that kept nothing (ORML-419). A statement that fails or is cancelled
    // can run through any path and a ROLLBACK TO SAVEPOINT makes the transaction usable again, so the server is asked
    // instead of a flag being kept: one statement in the unit's own transaction, which an aborted one refuses with 25P02.
    // Any other failure of the probe (a broken connection) is the caller's to see as it is. Only an Npgsql connection is
    // asked: 25P02 is its driver's contract, and a connection of another kind (a test double, a wrapper that hides the
    // driver) is committed as before.
    async ValueTask ISqlProvider.EnsureCommittableAsync(DbConnection connection, DbTransaction transaction,
        CancellationToken ct)
    {
        if (connection is not NpgsqlConnection) return;
        await using var probe = connection.CreateCommand();
        probe.Transaction = transaction;
        probe.CommandText = PostgresCommitDataLiterals.CommittableProbe;
        try { await probe.ExecuteScalarAsync(ct); }
        catch (PostgresException aborted) when (aborted.SqlState == AbortedTransactionState)
        {
            throw new TransactionAbortedException(Id, aborted);
        }
    }
}
