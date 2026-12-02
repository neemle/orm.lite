using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Postgres;

// The names row history installs on PostgreSQL: the capture function and one pair of triggers per tracked table, the
// same names on every table. A quoted PostgreSQL identifier is case-sensitive, so the comparison is exact. The rule is
// registered with the runtime under the provider id and runs for every node DdlCompiler reaches.
internal static class PostgresOwnedObjects
{
    private const string TriggerKind = "trigger";

    private const string FunctionKind = "function";

    internal static (string Kind, string Name)? Rule(Node node) => node switch
    {
        DropTrigger drop when drop.Trigger == RowHistoryDdl.UpdateTrigger || drop.Trigger == RowHistoryDdl.DeleteTrigger =>
            (TriggerKind, drop.Trigger),
        DropFunction function when function.Function == RowHistoryDdl.FunctionName => (FunctionKind, function.Function),
        _ when OwnedObjects.TableOfConstraintDrop(node) is { } table && OwnedObjects.LibraryTables.Contains(table, StringComparer.Ordinal) =>
            (LibraryOwnedObjectException.TableKind, table),
        _ => null,
    };
}
