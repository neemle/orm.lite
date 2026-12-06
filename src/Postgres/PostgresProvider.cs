using System.Data.Common;
using System.Globalization;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Sql;

namespace Neemle.OrmLite.Postgres;

public sealed partial class PostgresProvider : ISqlProvider, ISchemaDiffProvider
{
    public static readonly PostgresProvider Instance = new();

    public string Id => "postgres";

    // Only the library's own providers return a dialect, and that is what lets a statement they compile run through
    // OrmContext and UnitOfWork (ORML-378).
    private static readonly LibraryDialect Dialect = LibraryDialect.For("postgres");

    LibraryDialect? ISqlProvider.Dialect => Dialect;

    ITableReads? ISqlProvider.TableReads => PostgresTableReads.Instance;

    // NAMEDATALEN is 64 and the server keeps the first 63 bytes of an identifier.
    public const int MaxIdentifierBytes = 63;

    // Every capability is stated, one per line: a capability that is added later is a construction error here until it is
    // stated, never a level this provider inherits (CapabilitySet.Declare).
    public CapabilitySet Capabilities { get; } = CapabilitySet.Declare(
        (Capability.PartialIndex, Support.Native),
        (Capability.AlterConstraint, Support.Native),
        (Capability.ObjectMarker, Support.Native),
        (Capability.RowHistoryTriggers, Support.Native),
        (Capability.SessionLock, Support.Native),
        (Capability.ArrayParameter, Support.Native),
        (Capability.NullSafeEquality, Support.Native),
        (Capability.AggregateFilter, Support.Native),
        (Capability.RowLock, Support.Native),
        (Capability.KeyPreservingRowLock, Support.Native),
        (Capability.JsonDocument, Support.Native),
        (Capability.Upsert, Support.Native),
        (Capability.Returning, Support.Native),
        (Capability.IntervalArithmetic, Support.Native),
        (Capability.NamedLock, Support.Native),
        (Capability.CatalogGuard, Support.Native),
        (Capability.ExactDecimal, Support.Native),
        (Capability.IndexNullsOrdering, Support.Native),
        (Capability.IndexCollation, Support.Native),
        (Capability.IndexExpression, Support.Native),
        (Capability.CommonTableExpression, Support.Native),
        (Capability.RowLockWait, Support.Native),
        (Capability.Checkpoint, Support.None),
        (Capability.Vacuum, Support.Native),
        (Capability.Analyze, Support.Native),
        (Capability.Reindex, Support.Native),
        (Capability.IntegrityCheck, Support.None),
        (Capability.TransactionIsolation, Support.Native),
        (Capability.MigrationTimeouts, Support.Native),
        (Capability.MaterializedView, Support.Native),
        (Capability.Sequence, Support.Native),
        (Capability.ObjectComment, Support.Native),
        (Capability.StoredFunction, Support.Native),
        (Capability.TypedJsonKeyIndex, Support.None),
        (Capability.InvertedIndex, Support.Native),
        (Capability.AlterColumn, Support.Native),
        (Capability.ExclusiveMaintenance, Support.Native),
        (Capability.GeneratedUuid, Support.Native)
    ).WithMaxIdentifierBytes(MaxIdentifierBytes);

    // PostgreSQL runs READ UNCOMMITTED as READ COMMITTED, and Npgsql begins Snapshot as REPEATABLE READ: both would be
    // another level in place of the one asked for, so they are refused rather than emulated.
    public IReadOnlyCollection<System.Data.IsolationLevel> IsolationLevels { get; } =
        [System.Data.IsolationLevel.ReadCommitted, System.Data.IsolationLevel.RepeatableRead, System.Data.IsolationLevel.Serializable];

    public int MaxBindParameters => 65535;

    public ISerializer CreateSerializer() => new PostgresSerializer();

    public Statement RefreshMaterializedView(string view)
    {
        NameRules.Length(this, "view", view);
        return new(
            new SqlWriter().Ddl(DdlKw.Refresh).Ddl(DdlKw.Materialized).Ddl(DdlKw.View).Ident(view).ToString(),
            [], StatementKind.Ddl);
    }

    public Task StampActorAsync(DbConnection connection, DbActorValue actor, CancellationToken ct) =>
        PostgresActorStamp.StampAsync(connection, actor, ct);

    public void ValidateDataSource(string name, DbDataSource source)
    {
        if (SetsFlag(source.ConnectionString, "noresetonclose"))
            throw new InvalidOperationException(
                $"GatedDataSource refuses the {name} data source: its connection string sets No Reset On Close, "
                + "which would let a pooled connection keep the previous caller's "
                + OrmLiteSettings.ActorSetting + ". Remove No Reset On Close from the connection string.");
        if (SetsFlag(source.ConnectionString, "multiplexing"))
            throw new InvalidOperationException(
                $"GatedDataSource refuses the {name} data source: its connection string sets Multiplexing, "
                + "which lets the statements of one caller run on different physical connections, so the "
                + OrmLiteSettings.ActorSetting + " stamp of one session can miss its statements or reach another "
                + "caller's. Remove Multiplexing from the connection string.");
    }

    private static bool SetsFlag(string? connectionString, string normalisedKey)
    {
        if (string.IsNullOrWhiteSpace(connectionString)) return false;
        var builder = new DbConnectionStringBuilder();
        try
        {
            builder.ConnectionString = connectionString;
        }
        catch (ArgumentException)
        {
            return false;
        }

        foreach (string key in builder.Keys)
        {
            var normalised = string.Concat(key.Where(c => c is not (' ' or '_'))).ToLowerInvariant();
            if (normalised != normalisedKey) continue;
            var value = Convert.ToString(builder[key], CultureInfo.InvariantCulture)?.Trim().ToLowerInvariant();
            if (value is not ("false" or "no" or "off" or "0")) return true;
        }
        return false;
    }

    public Node Lower(Node tree) => PostgresLowering.Lower(tree);

    public ISchemaCatalog CreateCatalog(DbConnection connection, DbTransaction? transaction = null) =>
        new PostgresCatalog(this, connection, transaction);

    private IMigrationPlanner? _planner;

    public IMigrationPlanner Planner => _planner ??= new PostgresMigrationPlanner(this);
}
