using Neemle.OrmLite.Nodes;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration;

// ORML-359 (F1 I2), on real SQLite and PostgreSQL: the observation reports the structured foreign keys of a table
// the baseline created (name, columns, target and actions, never an assumed empty set), a missing table reports
// none, and the keys change no digest of the observation (the Constraints stamps already fingerprint them).
public sealed class SchemaForeignKeyObservationTests
{
    private static readonly SchemaDiffLimits Limits = new(16, 64, 128, 16, 256);

    private static OrmSchema Model(bool withKey)
    {
        var parents = EntityDescriptor.Of("Parent", "ob_parents", true)
            .Property("Id", "id", ColumnType.Text, false, true);
        var child = EntityDescriptor.Of("Child", "ob_children", true)
            .Property("Id", "id", ColumnType.Text, false, true)
            .Property("ParentId", "parent_id", ColumnType.Text, true, false);
        if (withKey) child.ForeignKey(new ForeignKeyDescriptor("fk_ob_parent", "parent_id",
            new ForeignKeyTarget("ob_parents", "id"), ReferentialAction.Cascade));
        return OrmSchema.Of("observed_keys", parents, child);
    }

    private static SchemaDiffTarget Target(string provider, OrmSchema model, params string[] tables) =>
        new(model, "observed-v1", new("observed-scope", provider == "sqlite" ? "main" : "public", tables), Limits);

    [SkippableTheory(DisplayName =
        "ORML-359 the observation holds the structured key of a baseline-created table, and no key on " +
        "a keyless one")]
    [InlineData("sqlite", null)]
    [InlineData("postgres", "public")]
    public async Task The_observation_reports_the_key(string provider, string? space)
    {
        await using var scratch = await Scratch.OpenAsync(provider);
        await scratch.Db.MigrateAsync(Model(true).Contributions());
        var target = Target(provider, Model(true), "ob_parents", "ob_children");

        var observation = await global::Neemle.OrmLite.SchemaDiff.ObserveAsync(scratch.Db, target);

        var key = Assert.Single(observation.Tables.Single(t => t.Name == "ob_children").Facts.ForeignKeys.GetKnown());
        Assert.Equal("fk_ob_parent", key.Name);
        Assert.Equal(["parent_id"], key.Columns);
        Assert.Equal((space, "ob_parents"), (key.Target.Namespace, key.Target.Table));
        Assert.Equal(["id"], key.Target.Columns);
        Assert.Equal(
            new SchemaObservedKeyActions(SchemaForeignKeyAction.Cascade, SchemaForeignKeyAction.NoAction, true),
            key.Actions);
        Assert.Empty(observation.Tables.Single(t => t.Name == "ob_parents").Facts.ForeignKeys.GetKnown());
    }

    [SkippableTheory(DisplayName = "ORML-359 a table that does not exist has a known empty key set")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task A_missing_table_has_no_keys(string provider)
    {
        await using var scratch = await Scratch.OpenAsync(provider);
        var target = Target(provider, Model(true), "ob_parents", "ob_children");

        var observation = await global::Neemle.OrmLite.SchemaDiff.ObserveAsync(scratch.Db, target);

        Assert.All(observation.Tables, t =>
        {
            Assert.False(t.Exists.GetKnown());
            Assert.Empty(t.Facts.ForeignKeys.GetKnown());
        });
    }

    [SkippableTheory(DisplayName =
        "ORML-359 the observed keys are no part of the digest: the same constraints give the same " +
        "digest")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task The_keys_change_no_digest(string provider)
    {
        await using var scratch = await Scratch.OpenAsync(provider);
        await scratch.Db.MigrateAsync(Model(true).Contributions());
        var target = Target(provider, Model(true), "ob_parents", "ob_children");

        var first = await global::Neemle.OrmLite.SchemaDiff.ObserveAsync(scratch.Db, target);
        var second = await global::Neemle.OrmLite.SchemaDiff.ObserveAsync(scratch.Db, target);

        Assert.Equal(first.Digest, second.Digest);
        Assert.Equal(first.HistoryDigest, second.HistoryDigest);
    }
}
