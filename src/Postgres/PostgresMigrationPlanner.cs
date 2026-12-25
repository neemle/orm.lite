using System.Data.Common;
using System.Globalization;
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Postgres;

// The migration port of the PostgreSQL provider. A run takes one exclusive advisory lock on its own connection before
// it touches the history table and gives it back after the last version, so two runners never apply at once: under the
// lock the history table is created and read outside a transaction, and each version runs in a transaction of its own
// without looking its version up again. Every pending operation is rendered before the first transaction begins, so a
// migration that cannot be written for this provider leaves the earlier pending ones unapplied. A foreign key added with
// IfNotExists is checked (capabilities and identifiers) as written and rendered as the plain add, because whether it is
// added is decided by the catalogue later, inside the unit; nothing is read from the catalogue here.
internal sealed class PostgresMigrationPlanner(ISqlProvider owner) : IVersionedMigrationPlanner, IOnlineMigrationPlanner, IRunLockPlanner
{
    internal const long LockKey = 727274;

    public void Validate(IReadOnlyList<Node> operations)
    {
        foreach (var operation in operations)
        {
            DdlCompiler.Validate(operation, owner);
            PostgresScriptRules.Refuse(operation);
            DdlCompiler.Compile(PostgresMigrationUnit.Unguarded(operation), owner);
        }
    }

    public MigrationRunPlan PlanRun(ISqlProvider provider) =>
        new(
            Acquire: [SessionStatement(provider, SessionLockOp.Wait)],
            Release: [SessionStatement(provider, SessionLockOp.Release)],
            Bootstrap: DdlCompiler.Compile(MigrationRunner.CreateHistoryTable(), provider),
            ReadApplied: StatementCompiler.Compile(MigrationRunner.ReadApplied(), provider, StatementKind.Read),
            Exclusive: true);

    public IReadOnlyList<Statement> RunLockWait { get; } =
    [
        new Statement(
            string.Format(CultureInfo.InvariantCulture, PostgresDdlDataLiterals.RunLockWait, LockKey),
            [], StatementKind.Read),
    ];

    public ValueTask<IMigrationUnit> BeginUnitAsync(
        DbConnection connection, IReadOnlyList<Node> operations, CancellationToken ct) =>
        BeginUnitAsync(connection, operations, null, ct);

    // ORML-388: the unit knows the version of the migration it applies, which it writes into what a guarded create
    // makes.
    public ValueTask<IMigrationUnit> BeginUnitAsync(
        DbConnection connection, IReadOnlyList<Node> operations, string? version, CancellationToken ct) =>
        ValueTask.FromResult<IMigrationUnit>(new PostgresMigrationUnit(owner, connection, version));

    public bool IsOnline(Node operation) => operation is CreateIndex { Concurrently: true };

    public Task<OnlinePlan> PlanOnlineAsync(
        DbConnection connection, Node operation, string? version, CancellationToken ct) =>
        PostgresOnlineIndex.PlanAsync(owner, connection, (CreateIndex)operation, ct);

    public Task VerifyOnlineAsync(DbConnection connection, Node operation, CancellationToken ct) =>
        PostgresOnlineIndex.VerifyAsync(connection, (CreateIndex)operation, ct);

    private static Statement SessionStatement(ISqlProvider provider, SessionLockOp op) =>
        StatementCompiler.Compile(new SessionLock(op, new IntLit(LockKey)), provider, StatementKind.Read);
}
