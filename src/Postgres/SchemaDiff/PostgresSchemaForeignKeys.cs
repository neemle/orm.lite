using Data = global::Neemle.OrmLite.Postgres.PostgresSchemaDataLiterals;
namespace Neemle.OrmLite.Postgres;

// ORML-359: the foreign keys of a table, from pg_constraint. Map is a pure function of the rows ForeignKeys selects, in
// the order that literal gives: name, local columns, target namespace, target relation, target columns, delete, update
// and match codes, deferrable, initially deferred, validated, partition child.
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
            var onDelete = Action((string)row[5]!);
            var onUpdate = Action((string)row[6]!);
            if ((bool)row[11]!) return Refused("partition-key");
            if (onDelete is null || onUpdate is null) return Refused("key-action");
            keys.Add(new((string)row[0]!, Names(row[1]), new((string)row[2]!, (string)row[3]!, Names(row[4])),
                new(onDelete.Value, onUpdate.Value, Plain(row))));
        }
        return SchemaFact<IReadOnlyList<SchemaObservedForeignKey>>.Known(keys);
    }

    private static SchemaFact<IReadOnlyList<SchemaObservedForeignKey>> Refused(string reason) =>
        SchemaFact<IReadOnlyList<SchemaObservedForeignKey>>.Unsupported(reason);

    // ORML-433: the ONE definition of a plain key, a key that nothing a declaration cannot state is on: the
    // pg_constraint columns and the value each holds for MATCH SIMPLE, not deferrable, not initially deferred and
    // validated, in the order the ForeignKeys literal selects them. A NOT ENFORCED key (PostgreSQL 18) is never
    // validated, so the validated term refuses it without naming that column. Plain reads a row against it; the
    // conversion of a key's delete action (PostgresLowering) writes the same terms as a condition, so the two agree on
    // what a plain key is (the observation additionally refuses the key of a partition, which the conversion leaves to
    // PostgreSQL).
    internal static readonly (string Column, object Value)[] PlainTerms =
        [("confmatchtype", "s"), ("condeferrable", false), ("condeferred", false), ("convalidated", true)];

    private const int FirstPlainCell = 7;

    private static bool Plain(object?[] row) =>
        PlainTerms.Select((term, at) => Equals(row[FirstPlainCell + at], term.Value)).All(same => same);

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
