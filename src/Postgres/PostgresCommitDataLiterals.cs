namespace Neemle.OrmLite.Postgres;

// The statement CommitAsync sends in the unit's transaction to learn whether the server aborted it (ORML-419).
internal static class PostgresCommitDataLiterals
{
    internal const string CommittableProbe = "SELECT 1";
}
