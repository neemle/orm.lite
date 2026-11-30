using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Sql;

namespace Neemle.OrmLite.Postgres;

/// <summary>
/// PostgreSQL maintenance: VACUUM, ANALYZE and REINDEX. A name is the descriptor's name as every other statement writes
/// it, so it resolves through search_path as any ORM statement does. Checkpoint and the integrity check are refused by
/// capability.
/// </summary>
public sealed partial class PostgresProvider : IMaintenanceProvider
{
    /// <summary><c>VACUUM</c>.</summary>
    public string RenderVacuum() => new SqlWriter().Atom("VACUUM").ToString();

    /// <summary><c>ANALYZE</c>, or <c>ANALYZE &lt;table&gt;</c>.</summary>
    public string RenderAnalyze(EntityDescriptor? table)
    {
        var sql = new SqlWriter().Atom("ANALYZE");
        return (table is null ? sql : sql.Atom(Quoted(table))).ToString();
    }

    /// <summary>
    /// <c>REINDEX DATABASE</c>, <c>REINDEX TABLE &lt;table&gt;</c> or <c>REINDEX INDEX &lt;index&gt;</c>.
    /// </summary>
    public string RenderReindex(EntityDescriptor? table, IndexDescriptor? index)
    {
        var sql = new SqlWriter().Atom("REINDEX");
        if (table is not null) return sql.Atom("TABLE").Atom(Quoted(table)).ToString();
        if (index is not null) return sql.Atom("INDEX").Ident(index.Name).ToString();
        return sql.Atom("DATABASE").ToString();
    }

    private static string Quoted(EntityDescriptor table) =>
        new PostgresSerializer().Fragment(new TableRef(table.Table));
}
