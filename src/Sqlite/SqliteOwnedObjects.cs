using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Sqlite;

// The tables the library keeps for itself on SQLite are owned: a migration neither changes their constraints nor their
// rows. The rule is registered with the runtime under the provider id and runs for every node DdlCompiler reaches.
internal static class SqliteOwnedObjects
{
    // The tables the library keeps for itself on SQLite: its migration history, its object markers and its sequences. A
    // constraint of one of them is not dropped by a migration, whatever its kind, and its rows are not changed by one.
    internal static (string Kind, string Name)? Rule(Node node) =>
        OwnedObjects.TableOfRefusedChange(node) is { } table && SqliteLibraryTables.Holds(table)
            ? (LibraryOwnedObjectException.TableKind, table)
            : SequenceTableChangedBy(node) is { } sequences
                ? (LibraryOwnedObjectException.TableKind, sequences)
                : null;

    private static string? SequenceTableChangedBy(Node node) => node switch
    {
        RenameTable rename => Sequences(rename.From) ?? Sequences(rename.To),
        CreateTable create => Sequences(create.Table),
        DropTable drop => Sequences(drop.Table),
        CreateView view => Sequences(view.View),
        AddColumn add => Sequences(add.Table),
        DropColumn drop => Sequences(drop.Table),
        RenameColumn rename => Sequences(rename.Table),
        AlterColumn alter => Sequences(alter.Table),
        SoftDeleteColumn soft => Sequences(soft.Table),
        CreateIndex index => Sequences(index.Table),
        ConvertToLiveOnlyIndex convert => Sequences(convert.Table),
        AddForeignKey key => Sequences(key.Table),
        ConvertForeignKeyAction action => Sequences(action.Table),
        InsertData insert => Sequences(insert.Table),
        DeleteData delete => Sequences(delete.Table),
        _ => null,
    };

    private static string? Sequences(string table) =>
        SqliteNames.Same(table, SqliteDataLiterals.SequenceTable) ? table : null;
}

// SQLite folds the case of ASCII letters in an identifier and of nothing else; the one implementation of that fold is AsciiNames
// of the Runtime (ORML-286), which the neutral duplicate-name rule shares.
internal static class SqliteNames
{
    internal static bool Same(string left, string right) => AsciiNames.Same(left, right);
}
