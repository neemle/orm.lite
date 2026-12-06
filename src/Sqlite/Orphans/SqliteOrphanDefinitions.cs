using Neemle.OrmLite.Nodes;
using L = Neemle.OrmLite.Sqlite.SqliteOrphanDataLiterals;

namespace Neemle.OrmLite.Sqlite;

internal static class SqliteOrphanDefinitions
{
    internal static string Text(SqliteProvider provider, Node node, bool legacyFlags = false) =>
        new SqliteSerializer(provider.MaxBindParameters) { LegacyFlags = legacyFlags }
            .Serialize(node).Text.Trim().TrimEnd(';');

    internal static void Table(SqliteProvider provider, EntityDescriptor entity,
        IReadOnlyList<SqliteOrphanObject> objects)
    {
        var actual = objects.SingleOrDefault(o => o.Type == "table");
        if (actual is null) throw OrphanRefusal.At(OrphanError.UnverifiedEffects);
        if (provider.CreateSerializer() is not ISchemaDiffDdlSerializer serializer)
            throw OrphanRefusal.At(OrphanError.UnverifiedEffects);
        var table = EntityStatements.CreateTables(entity).OfType<CreateTable>().Single();
        var valid = new[] { false, true }.Select(explicitUpdate => serializer.SerializeStrictCreate(
            table with { Constraints = ForeignKeys(entity, explicitUpdate) }).Text.Trim().TrimEnd(';'));
        if (!valid.Contains(actual.Sql.Trim().TrimEnd(';'), StringComparer.Ordinal))
            throw OrphanRefusal.At(OrphanError.UnverifiedEffects);
    }

    private static NodeList ForeignKeys(EntityDescriptor entity, bool explicitUpdate) =>
        NodeList.Of(entity.ForeignKeys.Select(f => (Node)new ForeignKeyDef(f.Name, [new ColumnRef(f.LocalColumn)],
            f.Target.Table, [new ColumnRef(f.Target.Column)], f.OnDelete,
            explicitUpdate ? ReferentialAction.NoAction : null)));

    internal static void Indexes(SqliteProvider provider, EntityDescriptor entity,
        IReadOnlyList<SqliteOrphanObject> objects)
    {
        var expected = EntityStatements.CreateIndexes(entity)
            .SelectMany(n => new[] { IndexText(provider, n, false), IndexText(provider, n, true) }).ToArray();
        if (objects.Where(o => o.Type == "index").Any(o =>
            !expected.Contains(o.Sql.Trim().TrimEnd(';'), StringComparer.Ordinal)))
            throw OrphanRefusal.At(OrphanError.UnverifiedEffects);
    }

    private static string IndexText(SqliteProvider provider, CreateIndex index, bool legacyFlags)
    {
        var sql = Text(provider, index, legacyFlags);
        var create = index.Unique ? L.DefinitionsUniqueIndex : L.DefinitionsIndex;
        var expected = create + L.DefinitionsIfNotExists;
        if (!sql.StartsWith(expected, StringComparison.Ordinal))
            throw OrphanRefusal.At(OrphanError.UnverifiedEffects);
        return create + sql[expected.Length..];
    }
}
