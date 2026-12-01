using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Postgres;

// The names row history installs on PostgreSQL: the capture function and one pair of triggers per tracked table, the
// same names on every table. A quoted PostgreSQL identifier is case-sensitive, so the comparison is exact.
internal static class PostgresOwnedObjects
{
    private const string TriggerKind = "trigger";

    private const string FunctionKind = "function";

    internal static void Refuse(string provider, Node node)
    {
        if (node is DropTrigger drop
            && (drop.Trigger == RowHistoryDdl.UpdateTrigger || drop.Trigger == RowHistoryDdl.DeleteTrigger))
            throw new LibraryOwnedObjectException(provider, TriggerKind, drop.Trigger);
        if (node is DropFunction function && function.Function == RowHistoryDdl.FunctionName)
            throw new LibraryOwnedObjectException(provider, FunctionKind, function.Function);
        foreach (var child in node.Children()) Refuse(provider, child);
    }
}
