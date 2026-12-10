using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Sqlite;

internal sealed partial class SqliteMigrationUnit
{
    // ORML-386: the schema is read once; the marker reads of the move all take that snapshot.
    private async Task<IReadOnlyList<Statement>> RenameTableAsync(SqliteCatalog catalog, RenameTable node, CancellationToken ct)
    {
        var objects = await catalog.ObjectsAsync(ct);
        var statements = new List<Statement> { Compile(node) };
        // Every marker keyed by the table follows it: the marker of each of its columns (the soft-delete column and any
        // column a rename moved a marker to). The keys are exact, built from the stored spelling of the table and the
        // columns the catalogue names (no LIKE, no prefix: '_' is a wildcard and a name may hold a dot); the marker read
        // and delete match under SQLite's own fold.
        var stored = SqliteCatalog.TableOf(objects, node.From)?.Name ?? node.From;
        var columns = (await catalog.TableColumnsAsync(node.From, ct)).Select(c => c.Name)
            .Prepend(SoftDeleteColumnDdl.Column)
            .Aggregate(new List<string>(), (all, name) => { if (!all.Any(n => Same(n, name))) all.Add(name); return all; });
        statements.AddRange(await MoveMarkersAsync(
            catalog,
            objects,
            stored,
            node.To,
            columns.Select(c => (ColumnKey(stored, c), ColumnKey(node.To, c))),
            ct));
        return statements;
    }

    // ORML-386: the marker of the column follows it, inside the change list.
    private async Task<IReadOnlyList<Statement>> RenameColumnAsync(SqliteCatalog catalog, RenameColumn node, CancellationToken ct)
    {
        var change = new List<Statement> { Compile(node) };
        change.AddRange(await MoveMarkersAsync(
            catalog,
            await catalog.ObjectsAsync(ct),
            node.Table,
            node.Table,
            [(ColumnKey(node.Table, node.From), ColumnKey(node.Table, node.To))],
            ct));
        return change;
    }
}
