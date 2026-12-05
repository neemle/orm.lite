using Neemle.OrmLite.Nodes;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration;

// ORML-359 (F1 I1), on real SQLite and PostgreSQL: the development sync compares the foreign keys an existing table
// holds with the ones the model declares. Equal keys are NoOp for every action the model can declare (this pins the
// real catalogue text and codes); a declared key the database lacks, a key held with another ON DELETE, a key to
// another table and an undeclared key are ManualRequired, Apply throws before any statement, and history and rows
// stay as they were.
public sealed class DevelopmentSyncForeignKeyDeclaredTests
{
    private const string Token = "declared_keys";

    private static OrmSchema Model(ReferentialAction? first = ReferentialAction.Restrict,
        ReferentialAction? second = null, string firstTarget = "dk_parents")
    {
        var parents = EntityDescriptor.Of("Parent", "dk_parents", true)
            .Property("Id", "id", ColumnType.Text, false, true);
        var others = EntityDescriptor.Of("Other", "dk_others", true)
            .Property("Id", "id", ColumnType.Text, false, true);
        var child = EntityDescriptor.Of("Child", "dk_children", true)
            .Property("Id", "id", ColumnType.Text, false, true)
            .Property("ParentId", "parent_id", ColumnType.Text, true, false)
            .Property("OtherId", "other_id", ColumnType.Text, true, false);
        if (first is { } onDelete) child.ForeignKey(new ForeignKeyDescriptor("fk_dk_parent", "parent_id",
            new ForeignKeyTarget(firstTarget, "id"), onDelete));
        if (second is { } again) child.ForeignKey(new ForeignKeyDescriptor("fk_dk_other", "other_id",
            new ForeignKeyTarget("dk_others", "id"), again));
        return OrmSchema.Of(Token, parents, others, child);
    }

    private static async Task<(Scratch Scratch, string? History)> OpenAsync(string provider, OrmSchema database)
    {
        var scratch = await Scratch.OpenAsync(provider);
        await scratch.Db.MigrateAsync(database.Contributions());
        await scratch.ExecuteAsync("INSERT INTO dk_children(id) VALUES ('kept')");
        return (scratch, await scratch.ScalarAsync("SELECT count(*) FROM schema_migrations"));
    }

    private static async Task RefusedAsync(Scratch scratch, string? history,
        OrmSchema model, params string[] categories)
    {
        var preview = await DevelopmentSchemaSync.PreviewAsync(scratch.Db, model);
        var failure = await Record.ExceptionAsync(() => DevelopmentSchemaSync.ApplyAsync(scratch.Db, model));

        Assert.Equal(SchemaDiffStatus.ManualRequired, preview.Status);
        Assert.Equal(categories.Order(), preview.Changes.Select(c => c.Category).Order());
        Assert.All(preview.Changes, c => Assert.Equal(SchemaDiffImpact.CompatibilityRisk, c.Impact));
        Assert.Equal(SchemaDiffStatus.ManualRequired,
            Assert.IsType<DevelopmentSchemaSyncException>(failure).Report.Status);
        Assert.Equal(history, await scratch.ScalarAsync("SELECT count(*) FROM schema_migrations"));
        Assert.Equal("kept", await scratch.ScalarAsync("SELECT id FROM dk_children"));
    }

    [SkippableTheory(DisplayName =
        "ORML-359 a declared key that the database lacks is ManualRequired and nothing is applied")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task A_declared_key_the_database_lacks_is_refused(string provider)
    {
        var (scratch, history) = await OpenAsync(provider, Model(null));
        await using var _ = scratch;

        await RefusedAsync(scratch, history, Model(), "foreign-key-missing");
    }

    [SkippableTheory(DisplayName = "ORML-359 a key the database holds with another ON DELETE is ManualRequired")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task A_key_with_another_action_is_refused(string provider)
    {
        var (scratch, history) = await OpenAsync(provider, Model(ReferentialAction.Cascade));
        await using var _ = scratch;

        await RefusedAsync(scratch, history, Model(ReferentialAction.Restrict), "foreign-key-differs");
    }

    [SkippableTheory(DisplayName =
        "ORML-359 a key the database holds to another table than the declared one is ManualRequired")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task A_key_to_another_table_is_refused(string provider)
    {
        var (scratch, history) = await OpenAsync(provider, Model());
        await using var _ = scratch;

        await RefusedAsync(scratch, history, Model(firstTarget: "dk_others"), "foreign-key-missing",
            "foreign-key-undeclared");
    }

    [SkippableTheory(DisplayName = "ORML-359 a key the model does not declare is ManualRequired, whatever its target")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task An_undeclared_key_is_refused(string provider)
    {
        var (scratch, history) = await OpenAsync(
            provider, Model(ReferentialAction.Restrict, ReferentialAction.Cascade));
        await using var _ = scratch;

        await RefusedAsync(scratch, history, Model(), "foreign-key-undeclared");
    }

    [SkippableTheory(DisplayName =
        "ORML-359 unchanged keys are NoOp for every action the model can declare, and apply writes " +
        "nothing")]
    [InlineData("sqlite", ReferentialAction.NoAction, ReferentialAction.Restrict)]
    [InlineData("sqlite", ReferentialAction.Cascade, ReferentialAction.SetNull)]
    [InlineData("postgres", ReferentialAction.NoAction, ReferentialAction.Restrict)]
    [InlineData("postgres", ReferentialAction.Cascade, ReferentialAction.SetNull)]
    public async Task Unchanged_keys_are_noop(string provider, ReferentialAction first, ReferentialAction second)
    {
        var model = Model(first, second);
        var (scratch, history) = await OpenAsync(provider, model);
        await using var _ = scratch;

        var preview = await DevelopmentSchemaSync.PreviewAsync(scratch.Db, model);
        var applied = await DevelopmentSchemaSync.ApplyAsync(scratch.Db, model);

        Assert.Equal(SchemaDiffStatus.NoOp, preview.Status);
        Assert.Empty(preview.Changes);
        Assert.Equal(SchemaDiffStatus.NoOp, applied.Status);
        Assert.Equal(history, await scratch.ScalarAsync("SELECT count(*) FROM schema_migrations"));
    }

    [SkippableTheory(DisplayName =
        "ORML-359 two keys on one table: one held wrongly makes the table ManualRequired for that key " +
        "only")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task Two_keys_one_wrong(string provider)
    {
        var (scratch, history) = await OpenAsync(
            provider, Model(ReferentialAction.Restrict, ReferentialAction.Cascade));
        await using var _ = scratch;

        await RefusedAsync(scratch, history, Model(ReferentialAction.Restrict, ReferentialAction.SetNull),
            "foreign-key-differs");
    }

    [Fact(DisplayName =
        "ORML-359 SQLite: a hand-made table with an unnamed inline REFERENCES, equal in structure, is " +
        "NoOp")]
    public async Task An_unnamed_inline_key_is_noop()
    {
        await using var scratch = await Scratch.OpenAsync("sqlite");
        await scratch.ExecuteAsync("CREATE TABLE dk_parents (id text NOT NULL PRIMARY KEY)");
        await scratch.ExecuteAsync("CREATE TABLE dk_others (id text NOT NULL PRIMARY KEY)");
        await scratch.ExecuteAsync("CREATE TABLE dk_children (id text NOT NULL PRIMARY KEY, "
            + "parent_id text REFERENCES dk_parents (id), other_id text)");

        var preview = await DevelopmentSchemaSync.PreviewAsync(scratch.Db, Model(ReferentialAction.NoAction));

        Assert.Equal(SchemaDiffStatus.NoOp, preview.Status);
    }

    [Fact(DisplayName = "ORML-359 SQLite: a hand-made DEFERRABLE key is a different key from the plain declaration")]
    public async Task A_deferrable_key_is_not_the_declared_key()
    {
        await using var scratch = await Scratch.OpenAsync("sqlite");
        await scratch.ExecuteAsync("CREATE TABLE dk_parents (id text NOT NULL PRIMARY KEY)");
        await scratch.ExecuteAsync("CREATE TABLE dk_others (id text NOT NULL PRIMARY KEY)");
        await scratch.ExecuteAsync("CREATE TABLE dk_children (id text NOT NULL PRIMARY KEY, parent_id text "
            + "REFERENCES dk_parents (id) DEFERRABLE INITIALLY DEFERRED, other_id text)");

        var preview = await DevelopmentSchemaSync.PreviewAsync(scratch.Db, Model(ReferentialAction.NoAction));

        Assert.Equal(SchemaDiffStatus.ManualRequired, preview.Status);
        Assert.Equal(["foreign-key-differs"], preview.Changes.Select(c => c.Category));
    }

    [SkippableFact(DisplayName = "ORML-359 PostgreSQL: a DEFERRABLE key is a different key from the plain declaration")]
    public async Task A_deferrable_server_key_is_not_the_declared_key()
    {
        await using var scratch = await Scratch.OpenAsync("postgres");
        await scratch.Db.MigrateAsync(Model().Contributions());
        await scratch.ExecuteAsync(
            "ALTER TABLE dk_children ALTER CONSTRAINT " +
            "fk_dk_parent DEFERRABLE INITIALLY DEFERRED");

        var preview = await DevelopmentSchemaSync.PreviewAsync(scratch.Db, Model());

        Assert.Equal(SchemaDiffStatus.ManualRequired, preview.Status);
        Assert.Equal(["foreign-key-differs"], preview.Changes.Select(c => c.Category));
    }

    [SkippableFact(DisplayName = "ORML-359 PostgreSQL: a key added NOT VALID is a different key from the declaration")]
    public async Task A_not_valid_server_key_is_not_the_declared_key()
    {
        await using var scratch = await Scratch.OpenAsync("postgres");
        await scratch.Db.MigrateAsync(Model(null).Contributions());
        await scratch.ExecuteAsync("ALTER TABLE dk_children ADD CONSTRAINT fk_dk_parent FOREIGN KEY (parent_id) "
            + "REFERENCES dk_parents (id) ON DELETE RESTRICT NOT VALID");

        var preview = await DevelopmentSchemaSync.PreviewAsync(scratch.Db, Model());

        Assert.Equal(SchemaDiffStatus.ManualRequired, preview.Status);
        Assert.Equal(["foreign-key-differs"], preview.Changes.Select(c => c.Category));
    }

    [SkippableFact(DisplayName =
        "ORML-359 PostgreSQL: a NOT ENFORCED key is a different key from the declaration (it is never validated)")]
    public async Task A_not_enforced_server_key_is_not_the_declared_key()
    {
        await using var scratch = await Scratch.OpenAsync("postgres");
        await scratch.Db.MigrateAsync(Model(null).Contributions());
        await scratch.ExecuteAsync("ALTER TABLE dk_children ADD CONSTRAINT fk_dk_parent FOREIGN KEY (parent_id) "
            + "REFERENCES dk_parents (id) ON DELETE RESTRICT NOT ENFORCED");

        var preview = await DevelopmentSchemaSync.PreviewAsync(scratch.Db, Model());

        Assert.Equal(SchemaDiffStatus.ManualRequired, preview.Status);
        Assert.Equal(["foreign-key-differs"], preview.Changes.Select(c => c.Category));
    }
}
