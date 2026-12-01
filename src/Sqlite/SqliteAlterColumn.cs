using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Sqlite;

// ORML-282: SQLite has no way to change a column in place, so a column change is one rebuild of the table with the
// stored text of that one column edited clause by clause (SqliteColumnText); a change that alters no stored text (an
// integer column made wider, a uuid made text, a rule or a default already as asked) plans nothing and copies nothing.
internal sealed partial class SqliteMigrationUnit
{
    private async Task<IReadOnlyList<Statement>> AlterColumnAsync(SqliteCatalog catalog, AlterColumn node, CancellationToken ct)
    {
        var where = string.Format(System.Globalization.CultureInfo.InvariantCulture, SqliteColumnDataLiterals.Where, node.Column, node.Table);
        var columns = await catalog.TableColumnsAsync(node.Table, ct);
        if (columns.Count == 0)
            throw new InvalidOperationException($"table '{node.Table}' does not exist, so {where} cannot be changed; nothing was changed.");
        var column = columns.FirstOrDefault(c => Same(c.Name, node.Column))
            ?? throw new InvalidOperationException($"{where} does not exist, so it cannot be changed; nothing was changed.");
        if (column.KeyPosition > 0)
            throw new NotSupportedException(
                $"{where} is part of the primary key; provider 'sqlite' does not change a key column (an integer key carries its own range rule), so create the table anew or migrate the key by hand.");
        if (column.Hidden != 0)
            throw new NotSupportedException($"{where} is a generated column; provider 'sqlite' does not change it.");
        // A type change that rewrites the stored type is refused when any stored SQL the rebuild keeps reads the column
        // (SqliteColumnReaders); one that plans nothing (an integer made wider, a uuid made text) reads the same values
        // afterwards and is never refused. The scan runs once the rebuild has read the database, before its first statement.
        var rewrites = false;
        return await RebuildAsync(
            catalog,
            node.Table,
            edit =>
            {
                rewrites = SqliteColumnText.RewritesType(edit.StoredColumn(node.Column), node, provider, where);
                edit.EditColumn(node.Column, d => SqliteColumnText.Edit(d, node, provider, where));
            },
            ct,
            scope =>
            {
                if (rewrites) SqliteColumnReaders.Refuse(node.Table, node.Column, where, scope);
            });
    }
}
