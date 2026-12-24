using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Sqlite;

internal sealed partial class SqliteMigrationUnit
{
    // SQLite trigger names are database-wide, so DROP TRIGGER by name alone would drop a trigger of another table.
    // Only a trigger that sits on the stated table is dropped. Names are matched as SQLite matches them (ASCII case folded only), the catalogue read is the main schema, and the
    // statement names the main schema: an unqualified DROP TRIGGER looks in the temp schema first, so a temp trigger of
    // the same name would be dropped in place of the one that was found here.
    private async Task<IReadOnlyList<Statement>> DropTriggerAsync(SqliteCatalog catalog, DropTrigger node, CancellationToken ct)
    {
        var found = (await catalog.ObjectsAsync(ct)).FirstOrDefault(o =>
            o.Type == SqliteDataLiterals.TriggerType && SqliteNames.Same(o.Name, node.Trigger) && SqliteNames.Same(o.Table, node.Table));
        if (found is not null)
            return [Compile(new SqliteDropObject(SqliteDataLiterals.TriggerKeyword, found.Name, SqliteDataLiterals.MainSchema))];
        if (node.IfExists) return [];
        throw new InvalidOperationException($"table '{node.Table}' has no trigger named '{node.Trigger}'.");
    }
}
