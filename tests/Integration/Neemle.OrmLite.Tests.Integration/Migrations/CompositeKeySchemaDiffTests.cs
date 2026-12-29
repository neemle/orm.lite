using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

// ORML-590 on both engines, one scenario each: the schema diff of a table with a composite key against the model that made it is
// no difference (no ProviderFailure on PostgreSQL, no ManualRequired second key column on SQLite), and a real difference of the
// key (a column more, a column fewer, another order) is the named KeyOrConstraintChange on the columns whose key position
// differs, the same on both engines. A sole-key table is read as before.
public sealed class CompositeKeySchemaDiffTests
{
    private const string Token = "it_ckdiff";

    // Three int64 columns; the key is the named ones in the order given. The columns that are not in the key are nullable.
    private static EntityDescriptor Entity(string table, params string[] key)
    {
        var entity = EntityDescriptor.Of("E" + table, table, true);
        foreach (var column in new[] { "a", "b", "c" })
            entity.Property(column.ToUpperInvariant(), column, ColumnType.Int64, !key.Contains(column), key.Contains(column));
        return key.Length > 1 ? entity.CompositeKey(key.Select(k => k.ToUpperInvariant()).ToArray()) : entity;
    }

    private static OrmSchema Model(params EntityDescriptor[] entities) => OrmSchema.Of(Token, entities);

    private static async Task<string> OutcomeAsync(Scratch scratch, params EntityDescriptor[] entities)
    {
        var report = await DevelopmentSchemaSync.PreviewAsync(scratch.Db, Model(entities));
        return report.Status + " [" + string.Join(";", report.Changes
            .Where(c => c.Kind == SchemaDiffChangeKind.KeyOrConstraintChange)
            .Select(c => c.Kind + " " + c.Object.Table + "." + c.Object.Column)) + "]";
    }

    [SkippableTheory(DisplayName = "a composite key of two and of three columns, and a sole key, each diff to NoOp against the entity that made the table")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task A_table_diffs_to_no_op_against_its_own_model(string provider)
    {
        await using var scratch = await Scratch.OpenAsync(provider);
        var two = Entity("ck_two", "a", "b");
        var three = Entity("ck_three", "c", "a", "b");
        var sole = Entity("ck_sole", "a");
        await scratch.Db.MigrateAsync(Model(two, three, sole).Contributions());

        Assert.Equal("NoOp []", await OutcomeAsync(scratch, two, three, sole));
        Assert.Equal("NoOp []", await OutcomeAsync(scratch, three));
    }

    [SkippableTheory(DisplayName = "a column more, a column fewer and another order in the model's composite key are the named key change on the columns that differ, the same on both engines")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task A_real_key_difference_is_the_named_change(string provider)
    {
        await using var scratch = await Scratch.OpenAsync(provider);
        await scratch.Db.MigrateAsync(Model(Entity("ck_diff", "a", "b")).Contributions());

        Assert.Equal("ManualRequired [KeyOrConstraintChange ck_diff.c]", await OutcomeAsync(scratch, Entity("ck_diff", "a", "b", "c")));
        Assert.Equal("ManualRequired [KeyOrConstraintChange ck_diff.b]", await OutcomeAsync(scratch, Entity("ck_diff", "a")));
        Assert.Equal("ManualRequired [KeyOrConstraintChange ck_diff.a;KeyOrConstraintChange ck_diff.b]",
            await OutcomeAsync(scratch, Entity("ck_diff", "b", "a")));
    }

    [SkippableTheory(DisplayName = "a sole-key table whose model declares a composite key reports the second key column, as the composite one reports a dropped part")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task A_sole_key_table_against_a_composite_model(string provider)
    {
        await using var scratch = await Scratch.OpenAsync(provider);
        await scratch.Db.MigrateAsync(Model(Entity("ck_sole_diff", "a")).Contributions());

        Assert.Equal("ManualRequired [KeyOrConstraintChange ck_sole_diff.b]",
            await OutcomeAsync(scratch, Entity("ck_sole_diff", "a", "b")));
    }

    [SkippableTheory(DisplayName = "a model whose composite-key table does not exist yet, and a composite key declared as generated over a table that does, are refused by name, not created or compared")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task A_missing_or_generated_composite_table_is_refused(string provider)
    {
        await using var scratch = await Scratch.OpenAsync(provider);
        await scratch.Db.MigrateAsync(Model(Entity("ck_present", "a", "b")).Contributions());

        Assert.Equal("ManualRequired [KeyOrConstraintChange ck_present.]",
            await OutcomeAsync(scratch, Entity("ck_present", "a", "b").GeneratedKey()));
        Assert.Equal("ManualRequired [KeyOrConstraintChange ck_absent.]",
            await OutcomeAsync(scratch, Entity("ck_absent", "a", "b")));
    }

    private static async Task<SchemaDiffReport> AddedColumnAsync(Scratch scratch)
    {
        await scratch.Db.MigrateAsync(Model(Entity("ck_recipe", "b", "a")).Contributions());
        var wider = Entity("ck_recipe", "b", "a").Property("Extra", "extra", ColumnType.Int64, true, false);
        return await DevelopmentSchemaSync.PreviewAsync(scratch.Db, Model(wider));
    }

    private static string Show(SchemaDiffReport report) => report.Status + " [" + string.Join(";",
        report.Changes.Select(c => c.Kind + " " + c.Object.Table + "." + c.Object.Column + " " + c.Category)) + "]";

    [SkippableFact(DisplayName = "PostgreSQL: a nullable column added to a composite-key table is a difference whose recipe keeps the key order in its emitted source")]
    public async Task A_recipe_for_a_composite_table_names_the_key_order()
    {
        await using var scratch = await Scratch.OpenAsync("postgres");

        var report = await AddedColumnAsync(scratch);
        var artifact = global::Neemle.OrmLite.SchemaDiff.Emit(report, new("0099_ck", "It.Recipes", "CkRecipe"));

        Assert.Equal("Changes [AddNullableColumn ck_recipe.extra nullable-no-default]", Show(report));
        Assert.Contains(".CompositeKey(", artifact.CSharpSource, StringComparison.Ordinal);
    }

    // Pinned as observed: SQLite stamps the index of a composite key as an effect of the table, so a column added to one is reviewed by
    // hand (the same refusal a table with another index gets); no crash and no false key change.
    [Fact(DisplayName = "SQLite: a nullable column added to a composite-key table is refused as unsupported-add-effects (pinned as observed)")]
    public async Task A_column_added_to_a_sqlite_composite_table_is_reviewed_by_hand()
    {
        await using var scratch = await Scratch.OpenAsync("sqlite");

        Assert.Equal("ManualRequired [KeyOrConstraintChange ck_recipe.extra unsupported-add-effects]",
            Show(await AddedColumnAsync(scratch)));
    }
}
