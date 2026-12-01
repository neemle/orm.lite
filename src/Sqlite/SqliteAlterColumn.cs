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
        return await RebuildAsync(catalog, node.Table, edit =>
        {
            if (node.To is not null) SqliteColumnText.RefuseReadingChecks(edit.Originals, node.Column, where);
            edit.EditColumn(node.Column, d => SqliteColumnText.Edit(d, node, provider, where));
        }, ct);
    }
}
