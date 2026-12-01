namespace Neemle.OrmLite;

public static class MaterializedViews
{
    // Runs REFRESH MATERIALIZED VIEW for the [View(Materialized = true)] entity T.
    // A ForReads() context and a provider without materialized views are refused (InvalidOperationException,
    // CapabilityNotSupportedException) before a connection is opened; a database error propagates as is.
    public static async Task RefreshMaterializedViewAsync<T>(this OrmContext db, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(db);
        db.RequirePrimary(nameof(RefreshMaterializedViewAsync));
        var table = OrmMeta.Get(typeof(T)).Table;
        if (!OrmMeta.IsMaterializedView(typeof(T)))
            throw new InvalidOperationException(
                "'" + table + "' is not a materialized view; declare it [View(..., Materialized = true)].");
        var statement = db.Provider.RefreshMaterializedView(table);
        using var cmd = StatementCommand.Create(db.DataSource, null, null, statement);
        await cmd.ExecuteNonQueryAsync(ct);
    }
}
