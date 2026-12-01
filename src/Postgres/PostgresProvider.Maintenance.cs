using System.Data.Common;
using System.Globalization;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Sql;
using Npgsql;

namespace Neemle.OrmLite.Postgres;

/// <summary>
/// PostgreSQL maintenance: VACUUM, ANALYZE and REINDEX. A name is the descriptor's name as every other statement writes
/// it, so it resolves through search_path as any ORM statement does. Checkpoint and the integrity check are refused by
/// capability. An exclusive scope holds one session-level advisory lock, on a reserved key, for as long as it lives.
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

    /// <summary>
    /// The advisory-lock key an exclusive scope takes: the ASCII of <c>ORMLEXCL</c> (decimal 5715715867062846284). It is
    /// reserved, so a user of <see cref="AdvisorySessionLocks"/> must not pick it, and it differs from the key of the
    /// migration lock.
    /// </summary>
    internal const long ExclusiveKey = 0x4F524D4C4558434C;

    /// <summary><c>SELECT pg_advisory_lock(&lt;reserved key&gt;)</c>: waits while another session holds it.</summary>
    public string? RenderExclusiveEnter() => ExclusiveLock(SessionLockOp.Wait);

    /// <summary><c>SELECT pg_advisory_unlock(&lt;reserved key&gt;)</c>.</summary>
    public string? RenderExclusiveExit() => ExclusiveLock(SessionLockOp.Release);

    private string ExclusiveLock(SessionLockOp op) =>
        StatementCompiler.Compile(new SessionLock(op, new IntLit(ExclusiveKey)), this, StatementKind.Read).Text;

    /// <summary>
    /// <c>length:host:port/database</c> of the data source (the length of the host, so that no host can run into the port
    /// or the database name): the host lower-cased, the port 5432 when the connection string
    /// names none, the database or else the user name. Null when any part is empty or the connection string does not
    /// parse, which gives the data source a gate of its own. Used only as an in-process dictionary key and never
    /// printed; two spellings of one server (an alias, a pooler) are two keys.
    /// </summary>
    public string? DatabaseKeyOf(DbDataSource source)
    {
        NpgsqlConnectionStringBuilder builder;
        try { builder = new NpgsqlConnectionStringBuilder(source.ConnectionString); }
        catch (Exception refusal) when (refusal is ArgumentException or FormatException) { return null; }
        var host = builder.Host?.Trim().ToLowerInvariant();
        var database = builder.Database ?? builder.Username;
        return string.IsNullOrEmpty(host) || string.IsNullOrEmpty(database)
            ? null
            : host.Length.ToString(CultureInfo.InvariantCulture) + ":" + host + ":"
                + builder.Port.ToString(CultureInfo.InvariantCulture) + "/" + database;
    }

    private static string Quoted(EntityDescriptor table) =>
        new PostgresSerializer().Fragment(new TableRef(table.Table));
}
