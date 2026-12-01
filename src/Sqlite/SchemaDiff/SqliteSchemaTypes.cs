using Data = global::Neemle.OrmLite.Sqlite.SqliteSchemaDataLiterals;
namespace Neemle.OrmLite.Sqlite;

internal static class SqliteSchemaTypes
{
    // The spellings the SQLite serializer writes; a bool column is `boolean`, a known type of its own.
    internal static SchemaFact<SchemaStorageType> Parse(string native) => native.ToUpperInvariant() switch
    {
        "TEXT" => SchemaFact<SchemaStorageType>.Known(new("text", null, null)),
        "INTEGER" => SchemaFact<SchemaStorageType>.Known(new("integer", null, null)),
        "REAL" => SchemaFact<SchemaStorageType>.Known(new("real", null, null)),
        "BOOLEAN" => SchemaFact<SchemaStorageType>.Known(new("boolean", null, null)),
        _ => SchemaFact<SchemaStorageType>.Unsupported("native-type-grammar"),
    };

    internal static SchemaFact<SchemaDefault> Default(string? text) => text switch
    {
        null => SchemaFact<SchemaDefault>.Known(new(SchemaDefaultKind.None)),
        "0" => SchemaFact<SchemaDefault>.Known(new(SchemaDefaultKind.Zero)),
        "FALSE" or "false" => SchemaFact<SchemaDefault>.Known(new(SchemaDefaultKind.False)),
        Data.EmptyTextDefault => SchemaFact<SchemaDefault>.Known(new(SchemaDefaultKind.EmptyText)),
        "CURRENT_TIMESTAMP" or Data.ClockDefault
            or Data.ParenthesizedClockDefault =>
            SchemaFact<SchemaDefault>.Known(new(SchemaDefaultKind.CurrentTime)),
        _ => SchemaFact<SchemaDefault>.Unsupported("default-grammar"),
    };
}
