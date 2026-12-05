namespace Neemle.OrmLite;

// Plain: the key carries nothing a declaration cannot state (MATCH SIMPLE, not deferrable, validated and enforced).
public sealed record SchemaObservedKeyActions(
    SchemaForeignKeyAction OnDelete, SchemaForeignKeyAction OnUpdate, bool Plain);
