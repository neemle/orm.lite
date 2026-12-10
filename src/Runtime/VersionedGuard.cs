using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite;

internal static class VersionedGuard
{
    internal const string ByHand =
        "a statement compiled by hand that updates or deletes rows (write through the entity or Query<T>, which write a new version)";

    internal const string Typed =
        "a typed statement that updates or deletes rows (write through the entity or Query<T>, which write a new version)";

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
