#nullable enable
using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Threading;
using System.Threading.Tasks;
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite;

// The one core behind the six members of OrmContext and UnitOfWork that run a typed statement (ORML-290). Every
// refusal of the argument is made here, in order and before a connection or a command exists; what is awaited is the
// round trip alone. A Node is checked and compiled for the site's provider; a Statement runs only when the compiler
// vouched for it (Statement.Dialect) for this provider.
internal static class TypedStatements
{
    internal static Task<int> ExecuteAsync(StatementSite site, Node statement, CancellationToken ct) =>
        site.Executor().NonQueryAsync(Compiled(site, statement, writes: true), ct);

    internal static Task<int> ExecuteAsync(StatementSite site, Statement statement, CancellationToken ct) =>
        site.Executor().NonQueryAsync(Vouched(site, statement, writes: true), ct);

    internal static Task<T> ScalarAsync<T>(StatementSite site, Node statement, CancellationToken ct) =>
        ScalarOfAsync<T>(site.Executor(), Compiled(site, statement, writes: false), ct);

    internal static Task<T> ScalarAsync<T>(StatementSite site, Statement statement, CancellationToken ct) =>
        ScalarOfAsync<T>(site.Executor(), Vouched(site, statement, writes: false), ct);

    internal static Task<List<TRow>> RowsAsync<TRow>(
        StatementSite site, Node statement, Func<DbDataReader, TRow> map, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(map);
        return site.Executor().RowsAsync(Compiled(site, statement, writes: false), map, ct);
    }

    internal static Task<List<TRow>> RowsAsync<TRow>(
        StatementSite site, Statement statement, Func<DbDataReader, TRow> map, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(map);
        return site.Executor().RowsAsync(Vouched(site, statement, writes: false), map, ct);
    }

    private static async Task<T> ScalarOfAsync<T>(StatementExecutor executor, Statement statement, CancellationToken ct) =>
        ScalarValue.To<T>(await executor.ScalarAsync(statement, ct), string.Empty, string.Empty);

    // The Node form: the tree once (root shape, what may run, the kind it has), then the replica, the identifier limit
    // (ORML-376: the longest name the one walk found, before the compile writes anything), then the compile whose
    // capability walk is the first thing to ask the provider.
    internal static Statement Compiled(StatementSite site, Node tree, bool writes)
    {
        ArgumentNullException.ThrowIfNull(tree, "statement");
        StatementLimits.Require(tree, "statement", readForeign: false);
        var shape = StatementShape.Inspect(tree);
        var kind = shape.Kind ?? throw StatementShape.NotData(tree);
        if (shape.Refusal is { } text) throw new ArgumentException(text, "statement");
        Admissible(kind, writes);
        Replica(site, kind, shape.NeedsPrimary);
        RefuseAsMigrationDoes(tree, site.Provider);
        NameRules.Refuse(site.Provider, kind, shape);
        RefuseVersionedWrite(tree);
        return Statement.Compiled(tree, site.Provider, kind, null, shape, QueryScope.IncludeDeleted);
    }

    // A typed statement is not a raw one: the compile pass reads a row-versioned table at its current version, as every
    // other read does (a deleted row stays visible, as it always was to a typed statement). It cannot write one: an
    // UPDATE, a DELETE or an upsert of such a table would change the current row in place and write no version, so it
    // is refused by name; a plain INSERT writes a first version and is allowed.
    private static void RefuseVersionedWrite(Node tree)
    {
        foreach (var table in ChangedTables(tree))
            if (OrmMeta.ScopeOf(table) is { Versioned: true })
                throw new RowHistoryModeException(table, RowHistoryMode.Orm, RowHistoryRefusal.NotAvailable,
                    "a typed statement that changes or deletes rows (write through the entity or Query<T>, which write a new version)");
    }

    private static IEnumerable<string> ChangedTables(Node node)
    {
        switch (node)
        {
            case Update update: yield return update.Table.Table; break;
            case Delete delete: yield return delete.From.Table; break;
            case UpdateData data: yield return data.Table; break;
            case DeleteDataWhere data: yield return data.Table; break;
            case Insert { Conflict.Update: not null } insert: yield return insert.Into.Table; break;
            case InsertSelect { Conflict.Update: not null } insert: yield return insert.Table; break;
        }
        foreach (var child in node.Children())
            foreach (var table in ChangedTables(child)) yield return table;
    }

    // The three set-based data nodes of a migration (ORML-284, ORML-285) are held to the rules a migration holds them to when
    // they run here too: the identifier limit of the provider and what its planner refuses (SQLite reads a and A as one column), but not the
    // owned-table rule, which guards migrations only.
    private static void RefuseAsMigrationDoes(Node tree, ISqlProvider provider)
    {
        if (tree is not (UpdateData or DeleteDataWhere or InsertSelect)) return;
        if (provider.Planner is { } planner) OwnedObjects.Suspended(() => planner.Validate([tree]));
    }

    // The Statement form: the compiler's stamp for this provider's dialect, the kind, then the replica. No capability check:
    // the compile that made the statement did it, and the dialect is what keeps it from running on another one. The stamp is
    // the library's own provider's alone (ISqlProvider.Dialect), so a statement a provider of the caller compiled carries none
    // and a context whose provider is not one of the library's own runs the Node form only.
    private static Statement Vouched(StatementSite site, Statement statement, bool writes)
    {
        ArgumentNullException.ThrowIfNull(statement);
        if (statement.Dialect is not { } compiledFor)
            throw new ArgumentException(
                "the statement was not compiled by the library for a data statement; build it from nodes or from a Query<T> compile call, compiled by a provider of the library",
                "statement");
        if (site.Provider.Dialect is not { } own)
            throw new ArgumentException(
                "a Statement runs only on a provider of the library; the provider of this context is not one, so pass the Node", "statement");
        if (!ReferenceEquals(compiledFor, own))
            throw new ArgumentException(
                "the statement was compiled for the " + compiledFor.Name + " provider and this runs on " + own.Name, "statement");
        Admissible(statement.Kind, writes);
        Replica(site, statement.Kind, statement.PrimaryOnly);
        return statement;
    }

    private static void Admissible(StatementKind kind, bool writes)
    {
        if (writes && kind != StatementKind.Write)
            throw new ArgumentException("ExecuteAsync takes a statement that writes; a read goes to ScalarAsync or RowsAsync", "statement");
    }

    // A context from ForReads() runs plain reads on the replica: a write and a lock (a row lock, a named lock) need the primary.
    private static void Replica(StatementSite site, StatementKind kind, bool needsPrimary)
    {
        if (!site.ReadsOnly) return;
        if (kind == StatementKind.Write) throw OrmContext.ReplicaRefusal("a write");
        if (needsPrimary) throw OrmContext.ReplicaRefusal("a lock");
    }
}
