namespace Neemle.OrmLite;

public static class MaterializedViews
{
    // Runs REFRESH MATERIALIZED VIEW for the [View(Materialized = true)] entity T. A provider without materialized views
    // refuses with CapabilityNotSupportedException before a connection is opened; a database error propagates as is.
    public static async Task RefreshMaterializedViewAsync<T>(this OrmContext db, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(db);
        var table = OrmMeta.Get(typeof(T)).Table;
        if (!OrmMeta.IsMaterializedView(typeof(T)))
            throw new InvalidOperationException(
                "'" + table + "' is not a materialized view; declare it [View(..., Materialized = true)].");
        var statement = db.Provider.RefreshMaterializedView(table);
        await using var conn = await db.DataSource.OpenConnectionAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = statement.Text;
        await cmd.ExecuteNonQueryAsync(ct);
    }
}
