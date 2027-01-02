using System.Globalization;
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Sqlite;

internal sealed partial class SqliteMigrationUnit
{
    private static string MarkerKey(string kind, string name) => SqliteCatalog.MarkerKey(kind, name);

    private static Node EnsureMarkerTable() =>
        new CreateTable(SqliteDataLiterals.MarkerTable, [
            new ColumnDef(SqliteDataLiterals.MarkerKeyColumn, new TypeRef(ColumnType.Text), false, true),
            new ColumnDef(SqliteDataLiterals.MarkerValueColumn, new TypeRef(ColumnType.Text), false),
        ]);

    // ORML-386: removes every row whose key is the key under SQLite's identifier fold (see SqliteCatalog.MarkerAsync).
    private static Node ForgetMarker(string key) =>
        new DeleteDataWhere(SqliteDataLiterals.MarkerTable, SqliteCatalog.MarkerKeyIs(key));

    private static IEnumerable<Node> RememberMarker(string key, string value) =>
    [
        EnsureMarkerTable(),
        ForgetMarker(key),
        new InsertData(
            SqliteDataLiterals.MarkerTable,
            [new ColumnRef(SqliteDataLiterals.MarkerKeyColumn), new ColumnRef(SqliteDataLiterals.MarkerValueColumn)],
            [new DataRow([new StringLit(key), new StringLit(value)])]),
    ];

    private static Task<string?> ReadMarkerAsync(SqliteCatalog catalog, string key, CancellationToken ct) => catalog.MarkerAsync(key, ct);

    private static Task<string?> ReadMarkerAsync(
        SqliteCatalog catalog, string key, IEnumerable<SchemaObject> snapshot, CancellationToken ct) =>
        catalog.MarkerAsync(key, snapshot, ct);

    private static string SoftColumnKey(string table) =>
        MarkerKey(SqliteDataLiterals.ColumnKind, table + "." + SoftDeleteColumnDdl.Column);

    private static string ColumnKey(string table, string column) =>
        MarkerKey(SqliteDataLiterals.ColumnKind, table + "." + column);

    // ORML-386: the markers keyed by an object follow it when it is renamed. Per (old key, new key), inside the change
    // list of the rename: a marker under the old key (the newest of the rows that match it under the identifier fold)
    // is forgotten, every fold-equal row with it, and written under the new key as the rename states it; with no
    // marker under the old key, a marker under the new key is stale by construction (the rename succeeded, so no
    // object of that name existed) and is forgotten; with neither, nothing is planned. A key that another table could
    // own (a table name may hold a dot) is never moved or forgotten: the rename is refused with every marker as it was.
    private async Task<List<Statement>> MoveMarkersAsync(
        SqliteCatalog catalog, IReadOnlyList<SchemaObject> snapshot, string table, string renamedTable,
        IEnumerable<(string Old, string New)> keys, CancellationToken ct)
    {
        var statements = new List<Statement>();
        if (SqliteCatalog.TableOf(snapshot, SqliteDataLiterals.MarkerTable) is null) return statements;
        foreach (var (old, renamed) in keys)
        {
            if (await ReadMarkerAsync(catalog, old, snapshot, ct) is { } value)
            {
                await RefuseAmbiguousAsync(catalog, snapshot, table, old, ct);
                await RefuseAmbiguousAsync(catalog, snapshot, renamedTable, renamed, ct);
                statements.Add(Compile(ForgetMarker(old)));
                statements.AddRange(Compile(RememberMarker(renamed, value)));
            }
            else if (await ReadMarkerAsync(catalog, renamed, snapshot, ct) is not null)
            {
                await RefuseAmbiguousAsync(catalog, snapshot, renamedTable, renamed, ct);
                statements.Add(Compile(ForgetMarker(renamed)));
            }
        }
        return statements;
    }

    // A column key reads kind:table.column. When the part after the kind starts with the name of a table other than the
    // one the key is written for, and a dot, the key may belong to that table, so a row under it is refused.
    private async Task RefuseAmbiguousAsync(
        SqliteCatalog catalog, IReadOnlyList<SchemaObject> snapshot, string table, string key, CancellationToken ct)
    {
        var prefix = SqliteDataLiterals.ColumnKind + SqliteDataLiterals.MarkerSeparator;
        if (!key.StartsWith(prefix, StringComparison.Ordinal)) return;
        var rest = key[prefix.Length..];
        var other = snapshot
            .Where(o => o.Type == SqliteDataLiterals.TableType && !Same(o.Name, table))
            .FirstOrDefault(o => rest.Length > o.Name.Length + 1
                && Same(rest[..o.Name.Length], o.Name) && rest[o.Name.Length] == '.');
        if (other is null || await ReadMarkerAsync(catalog, key, snapshot, ct) is null) return;
        throw new NotSupportedException(string.Format(
            CultureInfo.InvariantCulture, SqliteDataLiterals.RefusedMarkerAttribution, key, table, other.Name, rest));
    }

    private async Task<List<Statement>> MarkerRemovalAsync(SqliteCatalog catalog, string key, CancellationToken ct) =>
        await ReadMarkerAsync(catalog, key, ct) is null ? [] : [Compile(ForgetMarker(key))];

    private async Task<IReadOnlyList<Statement>> SoftDeleteColumnAsync(SqliteCatalog catalog, SoftDeleteColumn node, CancellationToken ct)
    {
        var column = SoftDeleteColumnDdl.Column;
        var key = SoftColumnKey(node.Table);
        var present = (await catalog.TableColumnsAsync(node.Table, ct)).Any(c => Same(c.Name, column));
        if (!node.Remove)
        {
            if (present) return [];
            var add = new AddColumn(node.Table, new ColumnDef(column, new TypeRef(ColumnType.Timestamp)), false);
            return Compile([add, .. RememberMarker(key, node.Version)]);
        }
        if (await ReadMarkerAsync(catalog, key, ct) != node.Version) return [];
        var count = new Select(
            [new Call(Fn.Count, [new Star()])],
            new TableRef(node.Table),
            new Where([new IsNotNull(new ColumnRef(column))]))
        { Scope = QueryScope.IncludeDeleted | QueryScope.IncludeVersions };
        var soft = Convert.ToInt64((await catalog.RowsAsync(count, ct))[0][0], CultureInfo.InvariantCulture);
        if (soft > 0)
            throw new InvalidOperationException(string.Format(CultureInfo.InvariantCulture, SqliteDataLiterals.SoftRowsMessage, column, node.Table, soft));
        var statements = (await DropColumnAsync(catalog, new DropColumn(node.Table, column, false), ct)).ToList();
        statements.AddRange(await MarkerRemovalAsync(catalog, key, ct));
        return statements;
    }

    private static string ColumnOf(Node term) => term switch
    {
        ColumnRef c => c.Column,
        Call { Function: Fn.Lower, Arguments: [ColumnRef c] } => c.Column,
        _ => throw new ArgumentException($"a key term is a column or a lowered column, not {term.Name}.", nameof(term)),
    };

    private async Task<IReadOnlyList<Statement>> LiveOnlyIndexAsync(SqliteCatalog catalog, ConvertToLiveOnlyIndex node, CancellationToken ct)
    {
        var key = MarkerKey(SqliteDataLiterals.IndexKind, node.LiveIndex);
        if (!node.Revert)
        {
            var live = new CreateIndex(node.LiveIndex, node.Table, node.KeyTerms, true, new Where([new IsNotNull(new ColumnRef(node.SoftColumn))]));
            var origin = (await catalog.RowsAsync(new SqlitePragma("index_list", node.Table), ct))
                .Where(r => Same((string)r[1]!, node.TotalIndex)).Select(r => (string)r[3]!).FirstOrDefault();
            if (origin is null) return [Compile(live)];
            if (origin != SqliteDataLiterals.ExplicitIndexOrigin)
                throw new NotSupportedException(
                    $"index '{node.TotalIndex}' is owned by a constraint of table '{node.Table}'; SQLite cannot drop a constraint's index, so only a plain unique index converts.");
            return Compile([live, .. RememberMarker(key, node.Version), new DropIndex(node.TotalIndex, false)]);
        }
        if (await ReadMarkerAsync(catalog, key, ct) != node.Version) return [];
        var columns = node.KeyTerms.Select(ColumnOf).Distinct(StringComparer.Ordinal).Select(c => (Node)new ColumnRef(c)).ToList();
        if ((await catalog.RowsAsync(new SqliteDuplicateKeys(node.Table, node.KeyTerms, NodeList.Of(columns)), ct)).Count > 0)
            throw new InvalidOperationException(string.Format(
                CultureInfo.InvariantCulture, SqliteDataLiterals.DuplicateKeyMessage, node.TotalIndex, node.Table,
                string.Join(SqliteDataLiterals.ListSeparator, node.KeyTerms.Select(ColumnOf))));
        var restore = new List<Node> { new CreateIndex(node.TotalIndex, node.Table, node.KeyTerms, true) };
        if (!node.LiveIsDeclared) restore.Add(new DropIndex(node.LiveIndex, false));
        restore.Add(ForgetMarker(key));
        return Compile(restore);
    }
}
