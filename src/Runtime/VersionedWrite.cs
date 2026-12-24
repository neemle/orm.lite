using System.Data.Common;
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite;

internal sealed record VersionedStep(Statement Statement, int Expect = -1);

internal sealed record VersionedPlan(
    Statement Keys, int KeyWidth, string Table, bool FlipsFirst, Func<IReadOnlyList<object?[]>, IReadOnlyList<VersionedStep>> Then);

internal static class VersionedWrite
{
    internal const string Ver = "_ver";
    internal const string Cur = "_cur";
    internal const string At = "_at";
    internal const string Actor = "_actor";
    internal const string Tx = "_tx";

    internal static readonly IReadOnlyList<string> Hidden = [Ver, Cur, At, Actor, Tx];

    internal const int Chunk = 500;

    internal static bool Versioned(SoftDeleteMeta? soft) => soft is { Mode: RowHistoryMode.Orm };

    internal static bool Versioned(SoftDeletion? soft) => soft is { Mode: RowHistoryMode.Orm };

    internal static Statement Plan(
        ISqlProvider provider, string table, IReadOnlyList<string> keys, IReadOnlyList<string> columns,
        Update update, int nextOrdinal, QueryScope scope)
    {
        var assignments = update.Assignments;
        if (assignments.OfType<Assignment>().Any(a => ReadsAfterTheFlip(a.Value, table)))
            throw VersionedGuard.Refusal(table, VersionedGuard.ReadsAfterTheFlip);
        var where = update.Where;
        var owner = update.Table;
        var writes = new VersionAccess(VersionedGuard.ByHand, table);
        var keysTree = new Select(NodeList.Of(keys.Append(Ver).Select(k => (Node)new ColumnRef(k))), owner, where)
            { Rows = WriteRows.Matched };
        var read = StatementCompiler.Compile(keysTree, provider, StatementKind.Read, table, scope, false);
        var set = assignments.OfType<Assignment>().ToDictionary(a => a.Target.Column, a => a.Value, StringComparer.Ordinal);
        var plan = new VersionedPlan(read, keys.Count + 1, table, true, found => found.Chunk(Chunk).SelectMany(part =>
        {
            var exact = VersionMatch(keys, part, nextOrdinal);
            var flip = StatementCompiler.Compile(
                new Update(owner, [new Assignment(new ColumnRef(Cur), new NullLit())], new Where([exact])),
                provider, StatementKind.Write, table, QueryScope.IncludeDeleted, false, writes);
            var projection = columns.Select(c => set.TryGetValue(c, out var value) ? value : new ColumnRef(c, owner))
                .Append(new Plus(new ColumnRef(Ver, owner), new IntLit(1))).Append(new IntLit(1)).Append(new ClockNow());
            var source = new Select(NodeList.Of(projection), owner, new Where([exact, new IsNull(new ColumnRef(Cur, owner))]))
                { Rows = WriteRows.Stored };
            var insert = StatementCompiler.Compile(
                new InsertSelect(table, NodeList.Of(columns.Concat([Ver, Cur, At]).Select(c => (Node)new ColumnRef(c))), source),
                provider, StatementKind.Write, table, scope, false, writes);
            return new[] { new VersionedStep(flip, part.Length), new VersionedStep(insert) };
        }).ToList());
        return StatementCompiler.Compile(update, provider, StatementKind.Write, table, scope, false, writes).WithVersioned(plan);
    }

    internal static Statement Purge(
        ISqlProvider provider, string table, IReadOnlyList<string> keys, Delete delete, int nextOrdinal, QueryScope scope)
    {
        var writes = new VersionAccess(VersionedGuard.ByHand, table);
        var keysTree = new Select(NodeList.Of(keys.Select(k => (Node)new ColumnRef(k))), delete.From, delete.Where)
            { Rows = WriteRows.Matched };
        var read = StatementCompiler.Compile(keysTree, provider, StatementKind.Read, table, scope, false);
        var plan = new VersionedPlan(read, keys.Count, table, false, found => [new VersionedStep(StatementCompiler.Compile(
            new Delete(delete.From, new Where([KeyMatch(keys, found, nextOrdinal)])),
            provider, StatementKind.Write, table, QueryScope.IncludeDeleted | QueryScope.IncludeVersions, false, writes))]);
        return StatementCompiler.Compile(delete, provider, StatementKind.Write, table, scope | QueryScope.IncludeVersions, false, writes)
            .WithVersioned(plan);
    }

    private static bool ReadsAfterTheFlip(Node value, string table)
    {
        var pending = new Stack<Node>();
        pending.Push(value);
        while (pending.Count > 0)
        {
            var node = pending.Pop();
            if (node is Select select && VersionedGuard.Sources(select)
                    .Any(source => AsciiNames.Same(source.Table, table) || OrmMeta.IsViewTable(source.Table)))
                return true;
            foreach (var child in node.Children()) pending.Push(child);
        }
        return false;
    }

    internal static int NextOrdinal(Node tree)
    {
        var next = tree is Param p ? p.Ordinal + 1 : 0;
        foreach (var child in tree.Children()) next = Math.Max(next, NextOrdinal(child));
        return next;
    }

    private static Node VersionMatch(IReadOnlyList<string> keys, IReadOnlyList<object?[]> found, int nextOrdinal)
    {
        var ordinal = nextOrdinal;
        Node? any = null;
        foreach (var row in found)
        {
            Node? all = null;
            for (var i = 0; i < keys.Count; i++)
            {
                Node term = new Compare(CompareOp.Equal, new ColumnRef(keys[i]), new Param(ordinal++, row[i]));
                all = all is null ? term : new And(all, term);
            }
            var version = new Compare(CompareOp.Equal, new ColumnRef(Ver), new Param(ordinal++, row[keys.Count]));
            all = new And(all!, version);
            any = any is null ? all : new Or(any, all);
        }
        return any!;
    }

    private static Node KeyMatch(IReadOnlyList<string> keys, IReadOnlyList<object?[]> found, int nextOrdinal)
    {
        if (keys.Count == 1)
        {
            var values = found.Select(r => r[0]!).ToArray();
            object array = values[0] switch
            {
                Guid => values.Cast<Guid>().ToArray(),
                string => values.Cast<string>().ToArray(),
                int => values.Cast<int>().ToArray(),
                long => values.Cast<long>().ToArray(),
                _ => values,
            };
            return new AnyOf(new ColumnRef(keys[0]), new Param(nextOrdinal, array));
        }
        var ordinal = nextOrdinal;
        Node? any = null;
        foreach (var row in found)
        {
            Node? all = null;
            for (var i = 0; i < keys.Count; i++)
            {
                Node term = new Compare(CompareOp.Equal, new ColumnRef(keys[i]), new Param(ordinal++, row[i]));
                all = all is null ? term : new And(all, term);
            }
            any = any is null ? all : new Or(any!, all!);
        }
        return any!;
    }
}

internal static class VersionedRunner
{
    internal static async Task<int> RunAsync(
        ISqlProvider provider, DbDataSource ds, DbConnection? connection, DbTransaction? transaction, bool borrowedInUnit,
        VersionedPlan plan, CancellationToken ct = default)
    {
        if (transaction is not null || borrowedInUnit) return await InSavepointAsync(ds, connection, transaction, plan, ct);
        if (connection is null)
        {
            await GateCheck.WaitAsync(ds);
            await using var opened = await ds.OpenConnectionAsync(ct);
            return await InOwnTransactionAsync(provider, ds, opened, plan, ct);
        }
        return await InOwnTransactionAsync(provider, ds, connection, plan, ct);
    }

    private static async Task<int> InOwnTransactionAsync(
        ISqlProvider provider, DbDataSource ds, DbConnection connection, VersionedPlan plan, CancellationToken ct)
    {
        var started = await provider.BeginTransactionAsync(connection, ds, ct);
        await using var release = started.Release;
        await using var tx = started.Transaction;
        using var trace = TransactionTrace.Begin(connection);
        var affected = await StepsAsync(ds, connection, tx, plan, ct);
        await tx.CommitAsync(ct);
        trace?.Commit();
        return affected;
    }

    private static async Task<int> InSavepointAsync(
        DbDataSource ds, DbConnection? connection, DbTransaction? transaction, VersionedPlan plan, CancellationToken ct)
    {
        if (connection is null) return await StepsAsync(ds, connection, transaction, plan, ct);
        await ExecuteTextAsync(connection, transaction, "SAVEPOINT " + Savepoint, ct);
        try
        {
            var affected = await StepsAsync(ds, connection, transaction, plan, ct);
            await ExecuteTextAsync(connection, transaction, "RELEASE SAVEPOINT " + Savepoint, ct);
            return affected;
        }
        catch
        {
            await UndoAsync(connection, transaction);
            throw;
        }
    }

    private const string Savepoint = "orml_row_version";

    private static async Task UndoAsync(DbConnection connection, DbTransaction? transaction)
    {
        try
        {
            await ExecuteTextAsync(connection, transaction, "ROLLBACK TO SAVEPOINT " + Savepoint, CancellationToken.None);
            await ExecuteTextAsync(connection, transaction, "RELEASE SAVEPOINT " + Savepoint, CancellationToken.None);
        }
        catch (DbException)
        {
        }
    }

    private static async Task ExecuteTextAsync(DbConnection connection, DbTransaction? transaction, string text, CancellationToken ct)
    {
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = text;
        cmd.Transaction = transaction;
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private static async Task<int> StepsAsync(
        DbDataSource ds, DbConnection? connection, DbTransaction? transaction, VersionedPlan plan, CancellationToken ct)
    {
        var found = new List<object?[]>();
        await using (var read = StatementCommand.Create(ds, connection, transaction, plan.Keys))
        {
            Bind(read, plan.Keys);
            await using var reader = await read.RunReaderAsync(StatementKind.Read, ct);
            while (await reader.ReadAsync(ct))
            {
                var row = new object?[plan.KeyWidth];
                for (var i = 0; i < row.Length; i++) row[i] = reader.IsDBNull(i) ? null : reader.GetValue(i);
                found.Add(row);
            }
        }
        if (found.Count == 0) return 0;
        var steps = plan.Then(found);
        var written = 0;
        foreach (var step in steps)
        {
            var affected = await RunAsync(ds, connection, transaction, step.Statement, ct);
            if (step.Expect < 0) written += affected;
            else if (affected != step.Expect) throw new RowVersionConflictException(plan.Table);
        }
        return plan.FlipsFirst ? written : found.Count;
    }

    private static async Task<int> RunAsync(
        DbDataSource ds, DbConnection? connection, DbTransaction? transaction, Statement statement, CancellationToken ct)
    {
        await using var cmd = StatementCommand.Create(ds, connection, transaction, statement);
        Bind(cmd, statement);
        return await cmd.RunNonQueryAsync(statement.Kind, ct);
    }

    private static void Bind(DbCommand cmd, Statement statement)
    {
        foreach (var parameter in statement.Parameters) cmd.AddParam(parameter.Name, parameter.Value ?? DBNull.Value);
    }
}
