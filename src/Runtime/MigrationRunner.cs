#nullable enable
using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Transactions;
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite;

public static class MigrationRunner
{
    public const string HistoryTable = "schema_migrations";

    public const string VersionColumn = "version";

    private const string VersionParameter = "v";

    private const int NoCommandTimeout = 0;

    public static Node CreateHistoryTable() =>
        new CreateTable(HistoryTable, [
            new ColumnDef(VersionColumn, new TypeRef(ColumnType.Text), false, true),
            new ColumnDef("applied_at", new TypeRef(ColumnType.Timestamp), false, false, Defaults.Now),
        ]);

    public static Node ReadApplied() => new Select([new ColumnRef(VersionColumn)], new TableRef(HistoryTable));

    public static Node RecordApplied(string version) =>
        new InsertData(HistoryTable, DdlLiterals.Columns([VersionColumn]), [new DataRow([new NamedParam(VersionParameter, version)])]);

    public static async Task RunAsync(
        DbDataSource dataSource,
        ISqlProvider provider,
        IEnumerable<MigrationContribution> contributions,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(contributions);
        PrimaryOnly(dataSource);

        var all = Ordered(contributions);
        var own = provider.Planner;
        var planner = own ?? new StatementPlanner(provider);
        var plan = planner.PlanRun(provider);
        await using var conn = await OpenRunConnectionAsync(dataSource, ct);
        using var actor = DbActor.EnterSystem();
        await ExecuteAllAsync(conn, Acquisition(planner, plan), ct);
        try
        {
            await ApplyPendingAsync(new Host(conn, dataSource, provider, planner, own is not null), plan, all, ct);
        }
        finally
        {
            await ExecuteAllAsync(conn, plan.Release, CancellationToken.None);
        }
    }

    internal static async Task<DbConnection> OpenRunConnectionAsync(DbDataSource dataSource, CancellationToken ct)
    {
        using var outside = new TransactionScope(TransactionScopeOption.Suppress, TransactionScopeAsyncFlowOption.Enabled);
        return await dataSource.OpenConnectionAsync(ct);
    }

    internal static IReadOnlyList<Statement> Acquisition(IMigrationPlanner planner, MigrationRunPlan plan) =>
        planner is IRunLockPlanner locking ? locking.RunLockWait : plan.Acquire;

    // A provider without a planner of its own is validated by the statement planner, which holds every node to the
    // owned names of that provider. A provider that hands out a planner is validated by a planner made for another
    // provider, so the names of the provider that was handed to the runner are checked here, first, and a refusal
    // carries the id that provider reports.
    private static void HoldToOwnedNames(IReadOnlyList<Node> operations, ISqlProvider provider, bool ownPlanner)
    {
        if (ownPlanner) DdlCompiler.RequireNotOwned(operations, provider);
    }

    private static void PrimaryOnly(DbDataSource dataSource)
    {
        if (dataSource is GatedDataSource { ReadsOnly: true }) throw OrmContext.ReplicaRefusal(nameof(MigrationRunner));
    }

    private static List<MigrationContribution> Ordered(IEnumerable<MigrationContribution> contributions)
    {
        var all = new List<MigrationContribution>(contributions);
        foreach (var contribution in all) contribution.Require();
        all.Sort((a, b) => string.CompareOrdinal(a.Version, b.Version));
        RefuseRepeatedVersions(all);
        return all;
    }

    private static void RefuseRepeatedVersions(List<MigrationContribution> sorted)
    {
        for (var i = 1; i < sorted.Count; i++)
            if (string.Equals(sorted[i].Version, sorted[i - 1].Version, StringComparison.Ordinal))
                throw new InvalidOperationException(
                    $"migration version '{sorted[i].Version}' is supplied more than once; "
                    + "a version names one migration, so rename or remove all but one.");
    }

    public static async Task ApplyAsync(
        DbDataSource dataSource, ISqlProvider provider, IReadOnlyList<Node> operations, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(operations);
        PrimaryOnly(dataSource);
        var own = provider.Planner;
        var planner = own ?? new StatementPlanner(provider);
        HoldToOwnedNames(operations, provider, own is not null);
        planner.Validate(operations);
        DdlCompiler.RequireCapabilities(operations, provider);
        RequireOnlineShape(operations, MigrationOptions.None, null);
        await using var conn = await dataSource.OpenConnectionAsync(ct);
        using var actor = DbActor.EnterSystem();
        await ApplyUnitAsync(conn, dataSource, provider, planner, operations, null, null, UnitGuard.None, MigrationOptions.None, ct);
    }

    public static async Task RevertAsync(
        DbDataSource dataSource, ISqlProvider provider, MigrationContribution contribution, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        ArgumentNullException.ThrowIfNull(provider);
        PrimaryOnly(dataSource);
        contribution.Require();
        if (contribution.Reversibility != Reversibility.Reversible)
            throw new InvalidOperationException(
                $"migration {contribution.Version} is declared Irreversible and cannot be reverted; "
                + "nothing was executed.");
        var (operations, options) = DownOf(provider, contribution);
        RequireSupport(provider, contribution.Version, options);
        var own = provider.Planner;
        var planner = own ?? new StatementPlanner(provider);
        HoldToOwnedNames(operations, provider, own is not null);
        planner.Validate(operations);
        DdlCompiler.RequireCapabilities(operations, provider);
        var plan = planner.PlanRun(provider);
        RequireOnlineShape(operations, options, plan);
        var forget = new DeleteData(HistoryTable, VersionColumn, [new NamedParam(VersionParameter, contribution.Version)]);
        await using var conn = await OpenRunConnectionAsync(dataSource, ct);
        using var actor = DbActor.EnterSystem();
        await ExecuteAllAsync(conn, Acquisition(planner, plan), ct);
        try
        {
            await ApplyUnitAsync(conn, dataSource, provider, planner, operations, forget, contribution.Version, UnitGuard.RequireApplied, options, ct);
        }
        finally
        {
            await ExecuteAllAsync(conn, plan.Release, CancellationToken.None);
        }
    }

    private static (IReadOnlyList<Node> Operations, MigrationOptions Options) DownOf(
        ISqlProvider provider, MigrationContribution contribution)
    {
        if (contribution.Down is { } down)
        {
            var builder = new MigrationBuilder(provider);
            Named(contribution.Version, () => down(builder));
            return (builder.Nodes, builder.Options.Validated(contribution.Version));
        }
        if (contribution.Plan is not null || contribution.Nodes is not null)
        {
            var (nodes, options) = PlanOf(contribution, provider);
            return (
                MigrationOps.DeriveDown(nodes) ?? throw new InvalidOperationException(
                    $"migration {contribution.Version} has no Down and its operations are not all reversible, so none can be derived."),
                options);
        }
        throw new InvalidOperationException($"migration {contribution.Version} has no Down.");
    }

    // What the migration does and what it asks of its unit, from one invocation of its declaration. A value the engines
    // cannot hold, checked here, is refused by name before any unit runs.
    private static (IReadOnlyList<Node> Nodes, MigrationOptions Options) PlanOf(
        MigrationContribution contribution, ISqlProvider provider)
    {
        var (nodes, options) = contribution.Plan is { } plan
            ? Named(contribution.Version, () => plan(provider))
            : (NodesOf(contribution, provider), MigrationOptions.None);
        return (nodes, options.Validated(contribution.Version));
    }

    // A refusal raised while a migration declares its timeouts on the builder names the option and the value; here the
    // migration is known as well, so it is named too.
    internal static T Named<T>(string version, Func<T> declare)
    {
        try
        {
            return declare();
        }
        catch (ArgumentOutOfRangeException refusal) when (MigrationOptions.Declares(refusal))
        {
            throw MigrationOptions.Refusal(refusal.ParamName!, (TimeSpan)refusal.ActualValue!, version);
        }
    }

    private static void Named(string version, Action declare) => Named(version, () => { declare(); return true; });

    // A provider that states no support refuses a migration that declares options before its unit begins, as it refuses
    // any capability it lacks.
    private static void RequireSupport(ISqlProvider provider, string version, MigrationOptions options)
    {
        if (!options.IsEmpty && provider.Capabilities.Of(Capability.MigrationTimeouts) == Support.None)
            throw new CapabilityNotSupportedException(
                provider.Id, $"migration {version}'s LockTimeout or StatementTimeout", Capability.MigrationTimeouts,
                hint: "Remove the options from the migration, or run it on a provider that supports them.");
    }

    private static void RequireOnlineShape(IReadOnlyList<Node> operations, MigrationOptions options, MigrationRunPlan? plan)
    {
        if (OnlineUnit.Refusal(operations, options, plan) is { } refusal) throw new InvalidOperationException(refusal);
    }

    private static IReadOnlyList<Node> NodesOf(MigrationContribution contribution, ISqlProvider provider) =>
        contribution.Nodes is { } nodes
            ? nodes(provider)
            : contribution.Render(provider).Where(sql => !string.IsNullOrWhiteSpace(sql)).Select(sql => (Node)new RawSql(null, sql)).ToList();

    private readonly record struct Host(
        DbConnection Conn, DbDataSource Source, ISqlProvider Provider, IMigrationPlanner Planner, bool OwnPlanner);

    private static async Task ApplyPendingAsync(
        Host host, MigrationRunPlan plan, List<MigrationContribution> all, CancellationToken ct)
    {
        var applied = await ReadHistoryAsync(host, plan, ct);
        var pending = all
            .Where(c => !applied.Contains(c.Version))
            .Select(c => (Contribution: c, Plan: PlanOf(c, host.Provider)))
            .ToList();
        foreach (var (contribution, (operations, options)) in pending)
        {
            HoldToOwnedNames(operations, host.Provider, host.OwnPlanner);
            host.Planner.Validate(operations);
            DdlCompiler.RequireCapabilities(operations, host.Provider);
            RequireSupport(host.Provider, contribution.Version, options);
            RequireOnlineShape(operations, options, plan);
        }
        var guard = plan.Exclusive ? UnitGuard.None : UnitGuard.SkipWhenApplied;
        foreach (var (contribution, (operations, options)) in pending)
            await ApplyUnitAsync(
                host.Conn, host.Source, host.Provider, host.Planner,
                operations, RecordApplied(contribution.Version), contribution.Version, guard, options, ct);
    }

    private static async Task<HashSet<string>> ReadHistoryAsync(Host host, MigrationRunPlan plan, CancellationToken ct)
    {
        if (plan.Exclusive) return await BootstrapAsync(host.Conn, null, plan, ct);
        return await InTransactionAsync(
            host.Conn, host.Source, host.Provider, tx => BootstrapAsync(host.Conn, tx, plan, ct), ct);
    }

    private static async Task<HashSet<string>> BootstrapAsync(
        DbConnection conn, DbTransaction? tx, MigrationRunPlan plan, CancellationToken ct)
    {
        foreach (var statement in plan.Bootstrap) await ExecuteAsync(conn, tx, statement, null, ct);
        return await AppliedAsync(conn, tx, plan.ReadApplied, null, ct);
    }

    private static async Task ApplyUnitAsync(
        DbConnection conn, DbDataSource source, ISqlProvider provider, IMigrationPlanner planner,
        IReadOnlyList<Node> operations, Node? record, string? version, UnitGuard guard, MigrationOptions options,
        CancellationToken ct)
    {
        if (planner is IOnlineMigrationPlanner online && operations is [var only] && online.IsOnline(only))
        {
            await ApplyOnlineAsync(conn, provider, online, new OnlineStep(only, record, version, guard), ct);
            return;
        }
        // Declared first, so it ends last: the planner's own commands, before the transaction and after it, carry the limit.
        using var running = MigrationStatementTimeout.Enter(conn, options.StatementSeconds);
        await using var unit = await BeginUnitAsync(planner, conn, operations, version, ct);
        var started = options.IsEmpty
            ? await provider.BeginTransactionAsync(conn, source, ct)
            : await provider.BeginMigrationUnitAsync(conn, source, options, ct);
        var timeout = options.StatementSeconds;
        try
        {
            await using var tx = started.Transaction;
            using var trace = TransactionTrace.Begin(conn);
            if (guard != UnitGuard.None
                && Skips(guard, version!, await AppliedAsync(conn, tx, ReadHistory(provider), timeout, ct))) return;
            var renames = VersionedGuard.Renames(operations);
            foreach (var operation in operations)
            {
                if (renames.Count > 0)
                    await VersionedGuard.RequireRenamedSafeAsync(provider, conn, tx, operation, renames, ct);
                foreach (var statement in await unit.PlanAsync(operation, tx, ct))
                {
                    await VersionedGuard.RequireCurrentSafeAsync(provider, conn, tx, statement, ct);
                    await ExecuteAsync(conn, tx, statement, timeout, ct);
                }
            }
            if (record is not null) await ExecuteAsync(conn, tx, Compile(record, provider), timeout, ct);
            await unit.VerifyAsync(tx, ct);
            await tx.CommitAsync(ct);
            trace?.Commit();
        }
        finally
        {
            if (started.Release is not null) await started.Release.DisposeAsync();
        }
    }

    private readonly record struct OnlineStep(Node Operation, Node? Record, string? Version, UnitGuard Guard);

    private static async Task ApplyOnlineAsync(
        DbConnection conn, ISqlProvider provider, IOnlineMigrationPlanner planner, OnlineStep step,
        CancellationToken ct)
    {
        if (step.Guard != UnitGuard.None)
        {
            var applied = await AppliedAsync(conn, null, ReadHistory(provider), null, ct);
            if (Skips(step.Guard, step.Version!, applied)) return;
        }
        var plan = await planner.PlanOnlineAsync(conn, step.Operation, step.Version, ct);
        foreach (var statement in plan.Statements)
            await ExecuteAsync(conn, null, statement, NoCommandTimeout, ct);
        await planner.VerifyOnlineAsync(conn, step.Operation, ct);
        if (step.Record is not null) await ExecuteAsync(conn, null, Compile(step.Record, provider), null, ct);
    }

    private static Statement ReadHistory(ISqlProvider provider) =>
        StatementCompiler.Compile(ReadApplied(), provider, StatementKind.Read);

    private static bool Skips(UnitGuard guard, string version, HashSet<string> applied)
    {
        var present = applied.Contains(version);
        if (guard == UnitGuard.RequireApplied && !present)
            throw new InvalidOperationException($"migration {version} is not applied, so there is nothing to revert.");
        return guard == UnitGuard.SkipWhenApplied && present;
    }

    // ORML-388: a planner that states it takes the version of the migration (the PostgreSQL one) is told it.
    private static ValueTask<IMigrationUnit> BeginUnitAsync(
        IMigrationPlanner planner, DbConnection conn, IReadOnlyList<Node> operations, string? version,
        CancellationToken ct) =>
        planner is IVersionedMigrationPlanner versioned
            ? versioned.BeginUnitAsync(conn, operations, version, ct)
            : planner.BeginUnitAsync(conn, operations, ct);

    private enum UnitGuard
    {
        None,
        SkipWhenApplied,
        RequireApplied,
    }

    private static async Task<T> InTransactionAsync<T>(
        DbConnection conn, DbDataSource source, ISqlProvider provider, Func<DbTransaction, Task<T>> work, CancellationToken ct)
    {
        var started = await provider.BeginTransactionAsync(conn, source, ct);
        try
        {
            await using var tx = started.Transaction;
            using var trace = TransactionTrace.Begin(conn);
            var result = await work(tx);
            await tx.CommitAsync(ct);
            trace?.Commit();
            return result;
        }
        finally
        {
            if (started.Release is not null) await started.Release.DisposeAsync();
        }
    }

    private static Statement Compile(Node op, ISqlProvider provider) => DdlCompiler.Compile(op, provider).Single();

    private static async Task<HashSet<string>> AppliedAsync(
        DbConnection conn, DbTransaction? tx, Statement statement, int? timeout, CancellationToken ct)
    {
        var applied = new HashSet<string>(StringComparer.Ordinal);
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = statement.Text;
        if (timeout is { } seconds) cmd.CommandTimeout = seconds;
        await using var reader = await cmd.RunReaderAsync(statement.Kind, ct);
        while (await reader.ReadAsync(ct)) applied.Add(reader.GetString(0));
        return applied;
    }

    private static async Task ExecuteAllAsync(DbConnection conn, IReadOnlyList<Statement> statements, CancellationToken ct)
    {
        foreach (var statement in statements) await ExecuteAsync(conn, null, statement, null, ct);
    }

    // The unit's statement timeout, when it declared one, is the command timeout of every command of the unit.
    private static async Task ExecuteAsync(
        DbConnection conn, DbTransaction? tx, Statement statement, int? timeout, CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = statement.Text;
        cmd.Transaction = tx;
        if (timeout is { } seconds) cmd.CommandTimeout = seconds;
        foreach (var parameter in statement.Parameters) cmd.AddParam(parameter.Name, parameter.Value);
        await cmd.RunNonQueryAsync(statement.Kind, ct);
    }
}
