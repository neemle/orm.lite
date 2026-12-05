using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Tests.Unit.Doubles;
using Neemle.OrmLite.Tests.Unit.Fakes;
using Diff = global::Neemle.OrmLite.SchemaDiff;

namespace Neemle.OrmLite.Tests.Unit.SchemaDiff;

/// <summary>
/// ORML-357 (F1 D1): a table that owns a declared one-to-one is a declared effect the diff cannot verify
/// (its unique index is not observed), so the schema diff refuses it, as it refuses a declared index: ComplexEffects
/// on the snapshot, OneToOnes kept by the target copy (flag without copy is a ScopeMismatch), and ManualRequired for
/// a missing, unchanged or extended table. Hand-built observations, no engine.
/// </summary>
public sealed class OneToOneSchemaDiffTests
{
    private const string Profile = "sqlite:schema-diff-v1";

    private static EntityDescriptor Parent() => EntityDescriptor.Of("Parent", "oto_parents", true)
        .Property("Id", "id", ColumnType.Text, false, true);

    private static EntityDescriptor Child(bool relationship)
    {
        var child = EntityDescriptor.Of("Child", "oto_children", true)
            .Property("Id", "id", ColumnType.Text, false, true);
        if (!relationship) return child;
        return child.Property("ParentId", "parent_id", ColumnType.Text, true, false)
            .OneToOne(new OneToOneDescriptor(new OneToOneOwner("Child", "ParentId", "parent_id"),
                new OneToOneTarget("Parent", "id", "Parent", "Child"),
                new OneToOneConstraints("fk_oto_child_parent", "uq_oto_child_parent", ReferentialAction.Restrict)));
    }

    private static SchemaDiffTarget Target(bool relationship) =>
        new(OrmSchema.Of("unit_oto", Parent(), Child(relationship)), "unit-v1",
            new("unit-scope", "main", ["oto_parents", "oto_children"]), new(8, 40, 400, 20, 500));

    private static SchemaFact<IReadOnlyList<SchemaObjectStamp>> None() =>
        SchemaFact<IReadOnlyList<SchemaObjectStamp>>.Known([]);

    private static SchemaObservedColumn Column(string name, bool key) =>
        new(name, SchemaFact<SchemaStorageType>.Known(new("text", null, null)), SchemaFact<bool>.Known(!key),
            SchemaFact<int>.Known(key ? 1 : 0), new(SchemaFact<SchemaDefault>.Known(new(SchemaDefaultKind.None)),
                SchemaFact<bool>.Known(false), SchemaFact<bool>.Known(false), SchemaFact<string?>.Known(null)));

    private static SchemaObservedTable Existing(string table, params string[] columns) =>
        new(table, SchemaFact<bool>.Known(true), [Column("id", true), ..columns.Select(c => Column(c, false))],
            new(None(), None(), None(), None()) { ForeignKeys = SchemaCreatedInventory.NoKeys() });

    private static SchemaObservedTable Missing(string table) =>
        new(table, SchemaFact<bool>.Known(false), [],
            new(None(), None(), None(), None()) { ForeignKeys = SchemaCreatedInventory.NoKeys() });

    private static SchemaDiffReport Compare(SchemaDiffTarget target, params SchemaObservedTable[] tables) =>
        Diff.Compare(target, SchemaDiffObservation.FromFacts(new("unit-database", Profile, true), tables,
            new(SchemaFact<bool>.Known(true),
                SchemaFact<IReadOnlyList<string>>.Known([OrmSchema.BaselinePrefix + "unit_oto"])),
            new(target, Profile)));

    private static string Describe(SchemaDiffReport report) => report.Status + " [" + string.Join(";",
        report.Changes.Select(c => c.Kind + " " + c.Object.Table + "." + c.Object.Column + " " + c.Category)) + "]";

    [Fact(DisplayName =
        "ORML-357 the snapshot of a model with a one-to-one flags the owner table as having complex " +
        "effects")]
    public void The_snapshot_flags_the_owner_table()
    {
        var desired = SchemaDiffSnapshot.Capture(Target(true)).Desired;

        Assert.True(desired.Single(t => t.Name == "oto_children").ComplexEffects);
        Assert.False(desired.Single(t => t.Name == "oto_parents").ComplexEffects);
        Assert.All(SchemaDiffSnapshot.Capture(Target(false)).Desired, t => Assert.False(t.ComplexEffects));
    }

    [Fact(DisplayName = "ORML-357 the copy of a target keeps the one-to-ones of its entities")]
    public void The_target_copy_keeps_the_one_to_ones()
    {
        var copy = SchemaTargetCopies.Capture(Target(true));

        var relation = Assert.Single(copy.Schema.Entities.Single(e => e.Table == "oto_children").OneToOnes);
        Assert.Equal("fk_oto_child_parent", relation.Constraints.ForeignKeyName);
        Assert.Equal("uq_oto_child_parent", relation.Constraints.UniqueName);
        Assert.Empty(copy.Schema.Entities.Single(e => e.Table == "oto_parents").OneToOnes);
    }

    [Fact(DisplayName = "ORML-357 a one-to-one table is refused when its table is missing")]
    public void A_missing_one_to_one_table_is_refused()
    {
        var report = Compare(Target(true), Existing("oto_parents"), Missing("oto_children"));

        Assert.Equal(
            "ManualRequired [KeyOrConstraintChange oto_children. unsupported-declared-effects]", Describe(report));
    }

    [Fact(DisplayName =
        "ORML-357 a one-to-one table is refused when it is unchanged (its unique index cannot be " +
        "observed)")]
    public void An_unchanged_one_to_one_table_is_refused()
    {
        var report = Compare(Target(true), Existing("oto_parents"), Existing("oto_children", "parent_id"));

        Assert.Equal(
            "ManualRequired [KeyOrConstraintChange oto_children. unsupported-declared-effects]", Describe(report));
    }

    [Fact(DisplayName =
        "ORML-357 a one-to-one column that the table lacks is refused, not added as a plain nullable " +
        "column")]
    public void An_added_one_to_one_column_is_refused()
    {
        var report = Compare(Target(true), Existing("oto_parents"), Existing("oto_children"));

        Assert.Equal(
            "ManualRequired [KeyOrConstraintChange oto_children. unsupported-declared-effects]", Describe(report));
        Assert.DoesNotContain(report.Changes, c => c.Kind == SchemaDiffChangeKind.AddNullableColumn);
    }

    [Fact(DisplayName =
        "ORML-357 a model without a one-to-one still compares NoOp (the refusal is the relation's " +
        "only)")]
    public void A_model_without_a_relation_is_noop()
    {
        var report = Compare(Target(false), Existing("oto_parents"), Existing("oto_children"));

        Assert.Equal("NoOp []", Describe(report));
    }

    [Fact(DisplayName =
        "ORML-357 through the facade a one-to-one model is ManualRequired (no ScopeMismatch), and " +
        "apply runs nothing")]
    public async Task The_facade_refuses_the_model_before_any_statement()
    {
        var model = OrmSchema.Of("unit_oto", Parent(), Child(true));
        var database = new ScriptedSchemaProvider();
        database.Tables.AddRange([Parent(), Child(false)]);
        database.Model.AddRange(model.Entities);
        database.Applied.Add(OrmSchema.BaselinePrefix + "unit_oto");
        var source = database.Source();
        var db = new OrmContext(source, database);

        var preview = await DevelopmentSchemaSync.PreviewAsync(db, model);
        var refusal = await Assert.ThrowsAsync<DevelopmentSchemaSyncException>(
            () => DevelopmentSchemaSync.ApplyAsync(db, model));

        Assert.Equal(SchemaDiffStatus.ManualRequired, preview.Status);
        Assert.Equal(SchemaDiffStatus.ManualRequired, refusal.Report.Status);
        Assert.Equal("unsupported-declared-effects", Assert.Single(refusal.Report.Changes).Category);
        Assert.Empty(source.Executed);
    }
}
