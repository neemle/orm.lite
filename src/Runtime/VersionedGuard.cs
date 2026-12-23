using System.Data.Common;
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite;

internal static class VersionedGuard
{
    internal const string ByHand =
        "a statement compiled by hand that updates or deletes rows (write through the entity or Query<T>, which write a new version)";

    internal const string Typed =
        "a typed statement that updates or deletes rows (write through the entity or Query<T>, which write a new version)";

    internal const string Upsert =
        "an upsert that updates the row on a conflict (write through the entity or Query<T>, which write a new version)";

    internal const string MigrationChanges =
        "a migration data operation that updates or deletes rows (it would rewrite or remove versions; write through the entity, which writes a new version)";

    internal const string MigrationReads =
        "a migration data operation that reads rows (it would copy every stored version, not the current one)";

    internal static async Task RefuseMigrationAsync(
        ISqlProvider provider, DbConnection connection, DbTransaction transaction, Node operation, CancellationToken ct)
    {
        var touched = Touched(operation).Where(t => OrmMeta.ScopeOf(t.Table)?.Versioned == true).ToList();
        if (touched.Count == 0) return;
        var catalog = provider.CreateCatalog(connection, transaction);
        foreach (var (table, operationText) in touched)
        {
            if (!await catalog.TableExistsAsync(table, ct)) continue;
            var names = (await catalog.ColumnsAsync(table, ct)).Select(c => c.Name).ToList();
            if (names.Contains(VersionedWrite.Ver, StringComparer.OrdinalIgnoreCase) && names.Contains(VersionedWrite.Cur, StringComparer.OrdinalIgnoreCase))
                throw new RowHistoryModeException(table, RowHistoryMode.Orm, RowHistoryRefusal.NotAvailable, operationText);
        }
    }

    private static List<(string Table, string Operation)> Touched(Node root)
    {
        var found = new List<(string, string)>();
        var pending = new Stack<Node>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            var node = pending.Pop();
            switch (node)
            {
                case UpdateData data: found.Add((data.Table, MigrationChanges)); break;
                case DeleteDataWhere data: found.Add((data.Table, MigrationChanges)); break;
                case DeleteData data: found.Add((data.Table, MigrationChanges)); break;
                case InsertSelect insert:
                    if (insert.Conflict?.Update is not null) found.Add((insert.Table, MigrationChanges));
                    found.AddRange(Sources(insert.Source).Select(t => (t, MigrationReads)));
                    break;
            }
            foreach (var child in node.Children()) pending.Push(child);
        }
        return found;
    }

    private static IEnumerable<string> Sources(Node select)
    {
        var pending = new Stack<Node>();
        pending.Push(select);
        while (pending.Count > 0)
        {
            var node = pending.Pop();
            if (node is TableRef table) yield return table.Table;
            foreach (var child in node.Children()) pending.Push(child);
        }
    }

    internal static void Refuse(Node tree, string operation)
    {
        foreach (var table in Changed(tree))
            if (table.Facts?.Versioned ?? OrmMeta.ScopeOf(table.Table)?.Versioned ?? false)
                throw new RowHistoryModeException(table.Table, RowHistoryMode.Orm, RowHistoryRefusal.NotAvailable, operation);
    }

    private static IEnumerable<TableRef> Changed(Node root)
    {
        var pending = new Stack<Node>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            var node = pending.Pop();
            switch (node)
            {
                case Update update: yield return update.Table; break;
                case Delete delete: yield return delete.From; break;
                case UpdateData data: yield return new TableRef(data.Table); break;
                case DeleteDataWhere data: yield return new TableRef(data.Table); break;
                case Insert { Conflict.Update: not null } insert: yield return insert.Into; break;
                case InsertSelect { Conflict.Update: not null } insert: yield return new TableRef(insert.Table); break;
            }
            foreach (var child in node.Children()) pending.Push(child);
        }
    }
}
