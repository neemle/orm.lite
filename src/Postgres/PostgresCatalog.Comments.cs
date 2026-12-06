using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Postgres;

public sealed partial class PostgresCatalog
{
    // The comment of an ordinary or partitioned table, by the oid its name resolves to; null when it has none or is not there.
    // A name with a NUL or a lone surrogate, or over the 63 bytes the server keeps, is refused before the query:
    // to_regclass would cut it at the limit and answer for the table its first 63 bytes name.
    public async Task<string?> TableCommentAsync(string table, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(table);
        NameRules.Name(provider, "table", nameof(table), table);
        var query = new Select(
            [new PgCall("obj_description", NodeList.Of([Name("c.oid"), new StringLit("pg_class")]))],
            new TableRef("pg_class", "c"),
            new Where([
                Eq(Name("c.oid"), ToRegclass(table)),
                new InList(Name("c.relkind"), [new StringLit("r"), new StringLit("p")]),
            ]));
        var rows = await RowsAsync(query, ct);
        return rows.Count == 0 ? null : (string?)rows[0][0];
    }

    // The comment of a live column of the table (a dropped column keeps its attribute row and is left out).
    public async Task<string?> ColumnCommentAsync(string table, string column, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(table);
        ArgumentException.ThrowIfNullOrEmpty(column);
        NameRules.Name(provider, "table", nameof(table), table);
        NameRules.Name(provider, "column", nameof(column), column);
        var query = new Select(
            [new PgCall("col_description", NodeList.Of([Name("a.attrelid"), Name("a.attnum")]))],
            new TableRef("pg_attribute", "a"),
            new Where([
                Eq(Name("a.attrelid"), ToRegclass(table)),
                Eq(Name("a.attname"), new StringLit(column)),
                new Compare(CompareOp.Greater, Name("a.attnum"), new IntLit(0)),
                new PgNegate(Name("a.attisdropped")),
            ]));
        var rows = await RowsAsync(query, ct);
        return rows.Count == 0 ? null : (string?)rows[0][0];
    }
}
