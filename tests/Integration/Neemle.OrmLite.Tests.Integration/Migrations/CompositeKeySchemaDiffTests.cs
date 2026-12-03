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
}
