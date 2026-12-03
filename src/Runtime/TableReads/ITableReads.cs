using System.Data.Common;

namespace Neemle.OrmLite;

// Who owns a table a whole-row read is asked for by name. A pure function of the name and of the provider's own case rule.
internal enum TableOwner
{
    None,
    Library,
    Engine,
}

// One column of a table read: what the catalogue says of it and how a value of it is read from a data reader.
internal sealed record TableColumnPlan(TableColumnInfo Info, Func<DbDataReader, int, object?> Read);

// The three facts of a whole-row read that only a provider knows: how it compares names, which tables are not the host's, and
// what CLR value a native type is. The library's own two providers return one from ISqlProvider.TableReads (ORML-291), the
// same mechanism as ISqlProvider.Dialect; a provider written elsewhere has none, and a read on it is refused by name.
internal interface ITableReads
{
    // How the provider compares two names: the lookup of a column of the table and the validation of the columns a read names.
    IEqualityComparer<string> Names { get; }

    // None, the library's own bookkeeping tables, or an object of the engine itself; the case rule of the provider applies.
    TableOwner OwnerOf(string table);

    // The kind, the native type and the reader of every column, in the order given; a native type the provider does not map
    // is refused by the name of its column (TableReadError.UnsupportedColumnType).
    Task<IReadOnlyList<TableColumnPlan>> PlanColumnsAsync(
        string table, IReadOnlyList<CatalogColumn> columns, DbConnection connection, DbTransaction? transaction,
        CancellationToken ct);
}
