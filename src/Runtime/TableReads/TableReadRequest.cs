using System.Text;
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite;

// The argument checks of a whole-row read, shared by the four members and made before any connection or command exists, in
// this order: the table (null, blank, text no name can carry, a schema separator, too long), the provider's port, who owns the
// name (the engine, the library), then the options. A defect of an argument is an ArgumentException, as for every typed
// statement (ORML-290); a library table is a LibraryOwnedObjectException, as for a migration (ORML-277).
internal static class TableReadRequest
{
    internal const string TableArgument = "table";
    internal const string OptionsArgument = "options";

    internal static ITableReads Validate(ISqlProvider provider, string table, TableReadOptions? options)
    {
        Name(provider, table);
        var port = provider.TableReads
            ?? throw new NotSupportedException($"provider '{provider.Id}' does not read a table by name.");
        switch (port.OwnerOf(table))
        {
            case TableOwner.Engine:
                throw new ArgumentException(
                    $"the name '{table}' is an object of the database engine itself, which a whole-row read does not read.", TableArgument);
            case TableOwner.Library:
                throw LibraryOwnedObjectException.ForRead(provider.Id, table);
        }
        if (options is not null) Options(options);
        return port;
    }

    private static void Name(ISqlProvider provider, string table)
    {
        ArgumentNullException.ThrowIfNull(table);
        if (string.IsNullOrWhiteSpace(table))
            throw new ArgumentException("the table name is empty or blank.", TableArgument);
        if (DdlLiterals.TextDefect(table) is { } defect)
            throw new ArgumentException("the table name holds " + defect + "; give the name of a table.", TableArgument);
        if (table.Contains('.'))
            throw new ArgumentException(
                "the table name holds a dot, the separator of a schema; a read takes one unqualified table name "
                + "(the connection's own search order decides the schema).", TableArgument);
        var bytes = Encoding.UTF8.GetByteCount(table);
        if (provider.Capabilities.MaxIdentifierBytes is { } limit && bytes > limit)
            throw new ArgumentException(
                $"the table name is {bytes} bytes, over the {limit} that provider '{provider.Id}' keeps of a name.", TableArgument);
    }

    private static void Options(TableReadOptions options)
    {
        if (options.Limit < 0) throw new ArgumentOutOfRangeException(OptionsArgument, "Limit is below 0.");
        if (options.Offset < 0) throw new ArgumentOutOfRangeException(OptionsArgument, "Offset is below 0.");
        if (options.OrderBy is { } order)
            for (var i = 0; i < order.Count; i++)
            {
                var column = order[i].Column;
                if (column is null || string.IsNullOrWhiteSpace(column))
                    throw new ArgumentException("OrderBy[" + i + "] names no column.", OptionsArgument);
                if (DdlLiterals.TextDefect(column) is { } defect)
                    throw new ArgumentException("OrderBy[" + i + "] holds " + defect + "; name a column.", OptionsArgument);
            }
        if (options.Where is { } where && Columns(where).Any(c => c.Owner is not null))
            throw new ArgumentException(
                "Where names a column through a source alias; a table read has no alias, so name the column alone.", OptionsArgument);
    }

    // Every column a predicate names, in the order the tree names them: the ColumnRef nodes of ColumnValue.Column and of
    // JsonKeyValue are the only sources (Always names none).
    internal static IEnumerable<ColumnRef> Columns(ColumnPredicate predicate)
    {
        var pending = new Stack<Node>();
        pending.Push(predicate.ToNode());
        while (pending.Count > 0)
        {
            var node = pending.Pop();
            if (node is ColumnRef column) yield return column;
            var children = node.Children();
            for (var i = children.Count - 1; i >= 0; i--) pending.Push(children[i]);
        }
    }
}
