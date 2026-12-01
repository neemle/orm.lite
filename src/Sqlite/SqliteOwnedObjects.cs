using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Sqlite;

// The triggers row history installs on SQLite are the exact pair of SqliteHistorySpec.TriggerNames(table), compared
// ignoring case as SQLite folds ASCII case. Refusing the pair of the STATED table is sound only together with the
// rule of DropTriggerAsync that a trigger is dropped only when it sits on the stated table: a history trigger of
// table T sits on T, so any DropTrigger that can reach it states T. A user trigger that merely starts with the
// history prefix is not owned and stays droppable.
internal static class SqliteOwnedObjects
{
    internal static void Refuse(string provider, Node node)
    {
        if (node is DropTrigger drop
            && SqliteHistorySpec.TriggerNames(drop.Table).Contains(drop.Trigger, StringComparer.OrdinalIgnoreCase))
            throw new LibraryOwnedObjectException(provider, TriggerKind, drop.Trigger);
    }

    private const string TriggerKind = "trigger";
}
