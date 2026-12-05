namespace Neemle.OrmLite;

// What a database does with the rows that reference a row that is deleted or has its key updated. The model's
// ReferentialAction has no SetDefault, so an observed SET DEFAULT never equals a declaration.
public enum SchemaForeignKeyAction
{
    NoAction,
    Restrict,
    Cascade,
    SetNull,
    SetDefault,
}
