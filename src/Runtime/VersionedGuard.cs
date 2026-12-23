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

    internal const string Unscoped =
        "a statement of a provider whose serializer cannot add the current-version term";

    internal const string ReadingAWrite =
        "ScalarAsync or RowsAsync of a compiled write (run it with ExecuteAsync, which writes a new version)";

    internal static RowHistoryModeException Refusal(string table, string operation) =>
        new(table, RowHistoryMode.Orm, RowHistoryRefusal.NotAvailable, operation);

    internal static async Task RequireCurrentSafeAsync(
        ISqlProvider provider, DbConnection connection, DbTransaction transaction, Statement statement, CancellationToken ct)
    {
        if (statement.Uses.Count == 0) return;
        var catalog = provider.CreateCatalog(connection, transaction);
        foreach (var use in statement.Uses)
        {
            if (!await catalog.TableExistsAsync(use.Table, ct)) continue;
            var names = (await catalog.ColumnsAsync(use.Table, ct)).Select(c => c.Name).ToList();
            if (names.Contains(VersionedWrite.Ver, StringComparer.OrdinalIgnoreCase) && names.Contains(VersionedWrite.Cur, StringComparer.OrdinalIgnoreCase))
                throw Refusal(use.Table, use.Changes ? MigrationChanges : MigrationReads);
        }
    }

    internal static void RefuseUnscoped(Node tree)
    {
        var pending = new Stack<Node>();
        pending.Push(tree);
        while (pending.Count > 0)
        {
            var node = pending.Pop();
            var table = node switch
            {
                TableRef reference => reference.Table,
                InsertData data => data.Table,
                UpdateData data => data.Table,
                DeleteData data => data.Table,
                DeleteDataWhere data => data.Table,
                InsertSelect data => data.Table,
                SoftTrashBranch trash => trash.Table,
                _ => null,
            };
            if (table is not null && OrmMeta.VersionedOf(table, true) is { } held) throw Refusal(held.Table, Unscoped);
            foreach (var child in node.Children()) pending.Push(child);
        }
    }
}
