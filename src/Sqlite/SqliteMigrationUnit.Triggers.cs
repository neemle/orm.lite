using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Sqlite;

internal sealed partial class SqliteMigrationUnit
{
    // SQLite trigger names are database-wide, so DROP TRIGGER by name alone would drop a trigger of another table,
    // and DropTrigger(other, history trigger of this table) would pass the owned-name refusal. Only a trigger that
    // sits on the stated table is dropped; that rule is what makes the exact-pair refusal of SqliteOwnedObjects sound.
    private async Task<IReadOnlyList<Statement>> DropTriggerAsync(SqliteCatalog catalog, DropTrigger node, CancellationToken ct)
    {
        var found = (await catalog.ObjectsAsync(ct)).FirstOrDefault(o =>
            o.Type == SqliteDataLiterals.TriggerType && Same(o.Name, node.Trigger) && Same(o.Table, node.Table));
        if (found is not null) return [Compile(new SqliteDropObject(SqliteDataLiterals.TriggerKeyword, found.Name))];
        if (node.IfExists) return [];
        throw new InvalidOperationException($"table '{node.Table}' has no trigger named '{node.Trigger}'.");
    }
}
