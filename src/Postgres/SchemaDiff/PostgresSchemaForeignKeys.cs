using Data = global::Neemle.OrmLite.Postgres.PostgresSchemaDataLiterals;
namespace Neemle.OrmLite.Postgres;

// ORML-359: the foreign keys of a table, from pg_constraint. Map is a pure function of the rows ForeignKeys selects, in the
// order that literal gives: name, local columns, target namespace, target relation, target columns, delete, update and match
// codes, deferrable, initially deferred, validated, enforced, partition child.
internal static class PostgresSchemaForeignKeys
{
    internal static async Task<SchemaFact<IReadOnlyList<SchemaObservedForeignKey>>> ReadAsync(PostgresSchemaRead read,
        uint relation, CancellationToken ct)
    {
        var rows = await read.RowsAsync(Data.ForeignKeys, PostgresSchemaRead.Parameter("relation", relation),
            read.Request.Target.Limits.MaxCatalogObjects, ct);
        foreach (var _ in rows) read.Object();
        return Map(rows);
    }

    internal static SchemaFact<IReadOnlyList<SchemaObservedForeignKey>> Map(IReadOnlyList<object?[]> rows)
    {
        var keys = new List<SchemaObservedForeignKey>();
        foreach (var row in rows)
        {
            if ((bool)row[12]!)
                return SchemaFact<IReadOnlyList<SchemaObservedForeignKey>>.Unsupported("partition-key");
            if (Action((string)row[5]!) is not { } onDelete || Action((string)row[6]!) is not { } onUpdate)
                return SchemaFact<IReadOnlyList<SchemaObservedForeignKey>>.Unsupported("key-action");
            var plain = (string)row[7]! == "s" && !(bool)row[8]! && !(bool)row[9]! && (bool)row[10]! && (bool)row[11]!;
            keys.Add(new((string)row[0]!, Names(row[1]), new((string)row[2]!, (string)row[3]!, Names(row[4])),
                new(onDelete, onUpdate, plain)));
        }
        return SchemaFact<IReadOnlyList<SchemaObservedForeignKey>>.Known(keys);
    }

    private static string[] Names(object? value) =>
        ((System.Collections.IEnumerable)value!).Cast<object>().Select(o => (string)o).ToArray();

    private static SchemaForeignKeyAction? Action(string code) => code switch
    {
        "a" => SchemaForeignKeyAction.NoAction,
        "r" => SchemaForeignKeyAction.Restrict,
        "c" => SchemaForeignKeyAction.Cascade,
        "n" => SchemaForeignKeyAction.SetNull,
        "d" => SchemaForeignKeyAction.SetDefault,
        _ => null,
    };
}
