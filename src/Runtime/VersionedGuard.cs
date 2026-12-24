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

    internal const string Unpassed =
        "SQL text written without the current-version pass (compile the statement with StatementCompiler.Compile)";

    internal const string ViewReads =
        "a view that names the table where no current-version term can be added, such as PgExists or PgRelation (it would read every stored version; write it with Exists and a table reference)";

    internal const string HiddenColumns =
        "a projection that returns the hidden version columns, such as a star over the table (name the columns of the entity)";

    internal const string ReadsAfterTheFlip =
        "an assigned value that reads the written table or a view (the new version is written after the old one stops being current, so it would read other rows than the update shows; read first, then assign the result)";

    internal static RowHistoryModeException Refusal(string table, string operation) =>
        new(table, RowHistoryMode.Orm, RowHistoryRefusal.NotAvailable, operation);

    internal static bool ReturnsHidden(IReadOnlyList<Node> columns, TableRef table)
    {
        var pending = new Stack<Node>(columns);
        while (pending.Count > 0)
        {
            var node = pending.Pop();
            if (node is Select or Call { Function: Fn.Count }) continue;
            if (node is Star star && (star.Qualifier is null || Named(table, star.Qualifier))) return true;
            if (node is ColumnRef column && VersionedWrite.Hidden.Contains(column.Column, StringComparer.OrdinalIgnoreCase)
                && Owns(table, column.Owner)) return true;
            foreach (var child in node.Children()) pending.Push(child);
        }
        return false;
    }

    private static bool Owns(TableRef table, Node? owner) => owner switch
    {
        AliasRef alias => Named(table, alias.Alias),
        TableRef reference => AsciiNames.Same(reference.Table, table.Table),
        _ => true,
    };

    private static bool Named(TableRef table, string name) => AsciiNames.Same(table.Alias ?? table.Table, name);

    internal static IReadOnlyList<RenameTable> Renames(IEnumerable<Node> operations) =>
        operations.SelectMany(Data).OfType<RenameTable>().ToList();

    private static List<string> Linked(string table, IReadOnlyList<RenameTable> renames)
    {
        var names = new List<string> { table };
        for (var i = 0; i < names.Count; i++)
            foreach (var rename in renames)
            {
                if (AsciiNames.Same(rename.From, names[i]) && !names.Contains(rename.To)) names.Add(rename.To);
                if (AsciiNames.Same(rename.To, names[i]) && !names.Contains(rename.From)) names.Add(rename.From);
            }
        return names;
    }

    private static IEnumerable<Node> Data(Node root)
    {
        var pending = new Stack<Node>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            var node = pending.Pop();
            if (node is CreateView) continue;
            yield return node;
            foreach (var child in node.Children()) pending.Push(child);
        }
    }

    private static IEnumerable<VersionedUse> Uses(Node node) => node switch
    {
        UpdateData data => [new VersionedUse(data.Table, true)],
        DeleteData data => [new VersionedUse(data.Table, true)],
        DeleteDataWhere data => [new VersionedUse(data.Table, true)],
        Update update => [new VersionedUse(update.Table.Table, true)],
        Delete delete => [new VersionedUse(delete.From.Table, true)],
        InsertSelect { Conflict.Update: not null } insert => [new VersionedUse(insert.Table, true)],
        Insert { Conflict.Update: not null } insert => [new VersionedUse(insert.Into.Table, true)],
        Select select => Sources(select).Select(source => new VersionedUse(source.Table, false)),
        _ => [],
    };

    internal static IEnumerable<TableRef> Sources(Select select)
    {
        if (select.From is not null) yield return select.From;
        foreach (var join in select.Joins ?? NodeList.Empty)
        {
            if (join is InnerJoin inner) yield return inner.Table;
            if (join is LeftJoin left) yield return left.Table;
        }
    }

    internal static Task RequireCurrentSafeAsync(
        ISqlProvider provider, DbConnection connection, DbTransaction transaction, Statement statement, CancellationToken ct) =>
        RequireCurrentSafeAsync(provider, connection, transaction, statement.Uses, [], ct);

    internal static Task RequireRenamedSafeAsync(
        ISqlProvider provider, DbConnection connection, DbTransaction transaction, Node operation,
        IReadOnlyList<RenameTable> renames, CancellationToken ct) =>
        RequireCurrentSafeAsync(provider, connection, transaction, Data(operation).SelectMany(Uses).ToList(), renames, ct);

    private static async Task RequireCurrentSafeAsync(
        ISqlProvider provider, DbConnection connection, DbTransaction transaction, IReadOnlyList<VersionedUse> uses,
        IReadOnlyList<RenameTable> renames, CancellationToken ct)
    {
        if (uses.Count == 0) return;
        var catalog = provider.CreateCatalog(connection, transaction);
        foreach (var use in uses)
            foreach (var table in Linked(use.Table, renames))
            {
                if (!await catalog.TableExistsAsync(table, ct)) continue;
                var names = (await catalog.ColumnsAsync(table, ct)).Select(c => c.Name).ToList();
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
