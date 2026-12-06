using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

// ORML-353 (D3): the reconcile version of a set with an index filter is named by the typed filter identity, so a
// database that ran the reconcile under the old name runs it once more under the new one. The renamed reconcile is
// idempotent: an index that already stands as declared is not rebuilt by that run or by the next, and the version is
// recorded once.
public sealed class IndexReconcileRenameTests
{
    private const string Token = "it_rename";

    private const string Index = "uq_rename_members";

    // The reconcile version a database that ran this set before the filter identity was typed carries.
    private const string OldVersion = "9900_orm_index_reconcile_it_rename_6b4207eaab0eabe3";

    private static OrmSchema Model() => OrmSchema.Of(
        Token,
        EntityDescriptor.Of("Rename.Member", "rename_members", true)
            .Property("Id", "id", ColumnType.Int64, false, true)
            .Property("Email", "email", ColumnType.Text, false, false)
            .Property("Status", "status", ColumnType.Text, false, false)
            .Property("Rank", "rank", ColumnType.Int32, false, false)
            .Property("Active", "active", ColumnType.Bool, false, false)
            .Index(Index, true, false, "email")
            .Filter(
                IndexCondition.Of("status", IndexFilterOp.Equal, "a  b"),
                IndexCondition.Of("rank", IndexFilterOp.GreaterOrEqual, 3L),
                IndexCondition.Of("active", IndexFilterOp.Equal, true)));

    // The row of the index in the catalog: it changes when the index is dropped and created again.
    private static string IdentityQuery(string provider) => provider == "sqlite"
        ? "SELECT rowid FROM sqlite_schema WHERE type = 'index' AND name = '" + Index + "'"
        : "SELECT oid FROM pg_class WHERE relname = '" + Index + "'";

    private static string Reconciles() =>
        "SELECT count(*) FROM schema_migrations WHERE version LIKE '" + OrmSchema.ReconcilePrefix + Token + "_%'";

    [SkippableTheory(DisplayName = "an old reconcile name runs the renamed one once and rebuilds nothing")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task The_renamed_reconcile_is_idempotent(string provider)
    {
        await using var scratch = await Scratch.OpenAsync(provider);
        var model = Model();
        var renamed = OrmSchema.ReconcilePrefix + Token + "_" + model.IndexSetHash;
        await scratch.Db.MigrateAsync(model.Contributions());
        // A later index, so that an index dropped and created again does not take back its old row on SQLite.
        await scratch.ExecuteAsync("CREATE INDEX later_rename ON rename_members (rank)");
        var built = await scratch.ScalarAsync(IdentityQuery(provider));
        Assert.NotNull(built);
        Assert.Equal("1", await scratch.ScalarAsync(Reconciles()));
        Assert.NotEqual(OldVersion, renamed);

        await scratch.ExecuteAsync(
            "UPDATE schema_migrations SET version = '" + OldVersion + "' WHERE version = '" + renamed + "'");
        await scratch.Db.MigrateAsync(model.Contributions());

        Assert.Equal("2", await scratch.ScalarAsync(Reconciles()));
        Assert.Equal(
            "1", await scratch.ScalarAsync("SELECT count(*) FROM schema_migrations WHERE version = '" + renamed + "'"));
        Assert.Equal(built, await scratch.ScalarAsync(IdentityQuery(provider)));

        await scratch.Db.MigrateAsync(model.Contributions());

        Assert.Equal("2", await scratch.ScalarAsync(Reconciles()));
        Assert.Equal(built, await scratch.ScalarAsync(IdentityQuery(provider)));
    }
}
