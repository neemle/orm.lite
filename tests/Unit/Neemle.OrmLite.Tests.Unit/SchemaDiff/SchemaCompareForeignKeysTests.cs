using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Tests.Unit.Doubles;
using Diff = global::Neemle.OrmLite.SchemaDiff;

namespace Neemle.OrmLite.Tests.Unit.SchemaDiff;

/// <summary>
/// ORML-359 (F1 D2, D3): the schema diff compares the foreign keys of an existing table with the keys the
/// model declares for it. Equal keys are NoOp; a declared key the table lacks, a key the model does not declare and a
/// key held differently are ManualRequired (the diff never creates or drops a key); an unobserved key set is
/// Incomplete, never an assumed empty one. Hand-built observations, no engine.
/// </summary>
public sealed class SchemaCompareForeignKeysTests
{
    private const string Sqlite = "sqlite:schema-diff-v1";

    private const string Postgres = "postgres:schema-diff-v1";

    private static EntityDescriptor Parent() => EntityDescriptor.Of("Parent", "fk_parents", true)
        .Property("Id", "id", ColumnType.Text, false, true);

    private static EntityDescriptor Child(ReferentialAction onDelete = ReferentialAction.Restrict, bool key = true)
    {
        var child = EntityDescriptor.Of("Child", "fk_children", true)
            .Property("Id", "id", ColumnType.Text, false, true)
            .Property("ParentId", "parent_id", ColumnType.Text, true, false);
        return key ? child.ForeignKey(new ForeignKeyDescriptor("fk_child_parent", "parent_id",
            new ForeignKeyTarget("fk_parents", "id"), onDelete)) : child;
    }

    private static SchemaDiffTarget Target(string profile, params EntityDescriptor[] entities) =>
        new(OrmSchema.Of("unit_fk", entities), "unit-v1",
            new("unit-scope", profile == Postgres ? "public" : "main", entities.Select(e => e.Table).ToArray()),
            new(8, 40, 400, 20, 500));

    private static SchemaFact<IReadOnlyList<SchemaObjectStamp>> None() =>
        SchemaFact<IReadOnlyList<SchemaObjectStamp>>.Known([]);

    private static SchemaObservedColumn Column(string name, bool key) =>
        new(name, SchemaFact<SchemaStorageType>.Known(new("text", null, null)), SchemaFact<bool>.Known(!key),
            SchemaFact<int>.Known(key ? 1 : 0), new(SchemaFact<SchemaDefault>.Known(new(SchemaDefaultKind.None)),
                SchemaFact<bool>.Known(false), SchemaFact<bool>.Known(false), SchemaFact<string?>.Known(null)));

    private static SchemaObservedForeignKey Key(string? name = "fk_child_parent", string local = "parent_id",
        string table = "fk_parents", string target = "id",
        SchemaForeignKeyAction onDelete = SchemaForeignKeyAction.Restrict,
        SchemaForeignKeyAction onUpdate = SchemaForeignKeyAction.NoAction, bool plain = true, string? space = null) =>
        new(name, [local], new(space, table, [target]), new(onDelete, onUpdate, plain));

    private static SchemaObservedTable Parent(string profile) => Existing(profile, "fk_parents", [], false);

    private static SchemaObservedTable Existing(string profile, string table, SchemaObservedForeignKey[] keys,
        bool withParent = true) =>
        new(table, SchemaFact<bool>.Known(true),
            [Column("id", true), .. withParent ? [Column("parent_id", false)] : Array.Empty<SchemaObservedColumn>()],
            new(None(), None(), None(), None())
            { ForeignKeys = SchemaFact<IReadOnlyList<SchemaObservedForeignKey>>.Known(keys) });

    private static SchemaObservedTable Child(string profile, params SchemaObservedForeignKey[] keys) =>
        Existing(profile, "fk_children", keys);

    private static SchemaDiffReport Compare(SchemaDiffTarget target, string profile,
        params SchemaObservedTable[] tables) =>
        Diff.Compare(target, Observe(target, profile, tables));

    private static SchemaDiffObservation Observe(SchemaDiffTarget target, string profile,
        params SchemaObservedTable[] tables) =>
        SchemaDiffObservation.FromFacts(new("unit-database", profile, true), tables,
            new(SchemaFact<bool>.Known(true),
                SchemaFact<IReadOnlyList<string>>.Known([OrmSchema.BaselinePrefix + "unit_fk"])),
            new(target, profile));

    private static string Describe(SchemaDiffReport report) => report.Status + " [" + string.Join(";",
        report.Changes.Select(c => c.Kind + " " + c.Object.Table + "." + c.Object.Column + " " + c.Category)) + "]";

    [Theory(DisplayName =
        "ORML-359 a declared key and an observed key that agree are NoOp, for every action the model " +
        "can declare")]
    [InlineData(Sqlite, ReferentialAction.Restrict, SchemaForeignKeyAction.Restrict)]
    [InlineData(Sqlite, ReferentialAction.Cascade, SchemaForeignKeyAction.Cascade)]
    [InlineData(Postgres, ReferentialAction.SetNull, SchemaForeignKeyAction.SetNull)]
    [InlineData(Postgres, ReferentialAction.NoAction, SchemaForeignKeyAction.NoAction)]
    public void Equal_keys_are_no_difference(string profile,
        ReferentialAction declared, SchemaForeignKeyAction observed)
    {
        var target = Target(profile, Parent(), Child(declared));

        var report = Compare(target, profile, Parent(profile), Child(profile, Key(onDelete: observed)));

        Assert.Equal("NoOp []", Describe(report));
    }

    [Fact(DisplayName =
        "ORML-359 an observed key without a name stays equal (a provider that cannot attribute one " +
        "reports null)")]
    public void An_unnamed_observed_key_is_not_compared_by_name()
    {
        var report = Compare(Target(Sqlite, Parent(), Child()), Sqlite, Parent(Sqlite), Child(Sqlite, Key(name: null)));

        Assert.Equal("NoOp []", Describe(report));
    }

    [Fact(DisplayName = "ORML-359 SQLite folds the ASCII case of the names of a key, PostgreSQL does not")]
    public void Name_case_follows_the_provider()
    {
        var lower = Key(local: "PARENT_ID", table: "FK_PARENTS", target: "ID", name: "FK_CHILD_PARENT");

        var sqlite = Compare(Target(Sqlite, Parent(), Child()), Sqlite, Parent(Sqlite), Child(Sqlite, lower));
        var postgres = Compare(Target(Postgres, Parent(), Child()), Postgres, Parent(Postgres), Child(Postgres, lower));

        Assert.Equal("NoOp []", Describe(sqlite));
        Assert.Equal(SchemaDiffStatus.ManualRequired, postgres.Status);
        Assert.Equal(["fk_children.PARENT_ID foreign-key-undeclared", "fk_children.parent_id foreign-key-missing"],
            postgres.Changes.Select(c => c.Object.Table + "." + c.Object.Column + " " + c.Category).Order());
    }

    [Theory(DisplayName = "ORML-359 a declared key the table lacks is ManualRequired, nothing is added")]
    [InlineData(Sqlite)]
    [InlineData(Postgres)]
    public void A_missing_key_is_manual_required(string profile)
    {
        var report = Compare(Target(profile, Parent(), Child()), profile, Parent(profile), Child(profile));

        Assert.Equal(
            "ManualRequired [KeyOrConstraintChange fk_children.parent_id foreign-key-missing]", Describe(report));
        Assert.Empty(report.Comparison.Up);
    }

    [Theory(DisplayName = "ORML-359 an observed key the model does not declare is ManualRequired")]
    [InlineData(Sqlite)]
    [InlineData(Postgres)]
    public void An_undeclared_key_is_manual_required(string profile)
    {
        var report = Compare(Target(profile, Parent(), Child(key: false)), profile, Parent(profile),
            Child(profile, Key()));

        Assert.Equal(
            "ManualRequired [KeyOrConstraintChange fk_children.parent_id foreign-key-undeclared]", Describe(report));
    }

    [Theory(DisplayName =
        "ORML-359 a key held differently from its declaration is ManualRequired, named by what " +
        "differs")]
    [InlineData("table", "foreign-key-undeclared")]
    [InlineData("column", "foreign-key-undeclared")]
    [InlineData("delete", "foreign-key-differs")]
    [InlineData("update", "foreign-key-differs")]
    [InlineData("plain", "foreign-key-differs")]
    [InlineData("name", "foreign-key-differs")]
    public void A_differing_key_is_manual_required(string what, string category)
    {
        var observed = what switch
        {
            "table" => Key(table: "other_parents"),
            "column" => Key(target: "other"),
            "delete" => Key(onDelete: SchemaForeignKeyAction.Cascade),
            "update" => Key(onUpdate: SchemaForeignKeyAction.Cascade),
            "plain" => Key(plain: false),
            _ => Key(name: "fk_renamed"),
        };

        var report = Compare(Target(Sqlite, Parent(), Child()), Sqlite, Parent(Sqlite), Child(Sqlite, observed));

        Assert.Equal(SchemaDiffStatus.ManualRequired, report.Status);
        Assert.Contains(report.Changes,
            c => c.Category == category && c.Kind == SchemaDiffChangeKind.KeyOrConstraintChange
                && c.Impact == SchemaDiffImpact.CompatibilityRisk
                && c.Object == new SchemaObjectRef("fk_children", "parent_id"));
        Assert.All(report.Changes, c => Assert.StartsWith("foreign-key-", c.Category));
    }

    [Fact(DisplayName = "ORML-359 a target in another namespace is a different key")]
    public void A_key_to_another_namespace_is_not_the_declared_key()
    {
        var report = Compare(Target(Postgres, Parent(), Child()), Postgres, Parent(Postgres),
            Child(Postgres, Key(space: "other")));

        Assert.Equal(SchemaDiffStatus.ManualRequired, report.Status);
        Assert.Equal(["foreign-key-missing", "foreign-key-undeclared"], report.Changes.Select(c => c.Category).Order());
    }

    [Fact(DisplayName = "ORML-359 the target namespace of the scope equals an observed one")]
    public void A_key_to_the_scope_namespace_is_the_declared_key()
    {
        var report = Compare(Target(Postgres, Parent(), Child()), Postgres, Parent(Postgres),
            Child(Postgres, Key(space: "public")));

        Assert.Equal("NoOp []", Describe(report));
    }

    [Fact(DisplayName = "ORML-359 two declared keys with one held wrongly yield one change, for the wrong one")]
    public void Two_keys_one_wrong()
    {
        EntityDescriptor TwoKeys() => Child().Property("OtherId", "other_id", ColumnType.Text, true, false)
            .ForeignKey(new ForeignKeyDescriptor("fk_child_other", "other_id",
                new ForeignKeyTarget("fk_parents", "id"), ReferentialAction.Cascade));
        var observedChild = new SchemaObservedTable("fk_children", SchemaFact<bool>.Known(true),
            [Column("id", true), Column("other_id", false), Column("parent_id", false)],
            new(None(), None(), None(), None())
            {
                ForeignKeys = SchemaFact<IReadOnlyList<SchemaObservedForeignKey>>.Known(
                    [Key(), Key("fk_child_other", "other_id", onDelete: SchemaForeignKeyAction.Restrict)]),
            });

        var report = Compare(Target(Sqlite, Parent(), TwoKeys()), Sqlite, Parent(Sqlite), observedChild);

        Assert.Equal(
            "ManualRequired [KeyOrConstraintChange fk_children.other_id foreign-key-differs]", Describe(report));
    }

    [Fact(DisplayName =
        "ORML-359 a declared key on a column the table lacks is the add refusal only, not also a " +
        "missing key")]
    public void A_key_on_an_absent_column_is_the_add_refusal()
    {
        var report = Compare(Target(Sqlite, Parent(), Child()), Sqlite, Parent(Sqlite),
            Existing(Sqlite, "fk_children", [], withParent: false));

        Assert.Equal(
            "ManualRequired [KeyOrConstraintChange fk_children.parent_id unsupported-add-effects]", Describe(report));
    }

    [Fact(DisplayName = "ORML-359 an unknown key set is Incomplete and an unsupported one is ManualRequired")]
    public void Unknown_and_unsupported_key_facts_are_not_guessed()
    {
        SchemaObservedTable With(SchemaFact<IReadOnlyList<SchemaObservedForeignKey>> keys) =>
            Child(Sqlite) with { Facts = Child(Sqlite).Facts with { ForeignKeys = keys } };
        var target = Target(Sqlite, Parent(), Child());

        var unknown = Compare(target, Sqlite, Parent(Sqlite),
            With(SchemaFact<IReadOnlyList<SchemaObservedForeignKey>>.Unknown("scripted")));
        var unsupported = Compare(target, Sqlite, Parent(Sqlite),
            With(SchemaFact<IReadOnlyList<SchemaObservedForeignKey>>.Unsupported("scripted")));

        Assert.Equal("Incomplete [UnknownMetadata fk_children. foreign-keys]", Describe(unknown));
        Assert.Equal("ManualRequired [UnknownMetadata fk_children. foreign-keys]", Describe(unsupported));
    }

    [Fact(DisplayName =
        "ORML-359 a facts object from a provider that never sets the keys is Incomplete, not a table " +
        "without keys")]
    public void A_provider_that_reports_no_keys_is_incomplete()
    {
        var legacy = new SchemaObservedTableFacts(None(), None(), None(), None());
        var table = Child(Sqlite) with { Facts = legacy };

        var report = Compare(Target(Sqlite, Parent(), Child(key: false)), Sqlite, Parent(Sqlite), table);

        Assert.Equal(SchemaKnowledge.Unknown, legacy.ForeignKeys.Knowledge);
        Assert.Equal("foreign-keys-not-observed", legacy.ForeignKeys.Reason);
        Assert.Equal("Incomplete [UnknownMetadata fk_children. foreign-keys]", Describe(report));
    }

    [Fact(DisplayName = "ORML-359 the observation keeps the key facts it is given: copied, in one canonical order")]
    public void From_facts_keeps_the_keys_in_canonical_order()
    {
        var target = Target(Sqlite, Parent(), Child());
        var shared = new[] { Key("fk_b", "b", "t", "x"), Key("fk_a", "a", "t", "x"), Key(null, "c", "t", "x") };

        var observation = Observe(target, Sqlite, Parent(Sqlite), Child(Sqlite, shared));

        var kept = observation.Tables.Single(t => t.Name == "fk_children").Facts.ForeignKeys.GetKnown();
        Assert.Equal([null, "fk_a", "fk_b"], kept.Select(k => k.Name));
        var copy = kept.Single(k => k.Name == "fk_b");
        Assert.NotSame(shared[0], copy);
        Assert.Equal(["b"], copy.Columns);
        Assert.Equal("t", copy.Target.Table);
        Assert.Equal(["x"], copy.Target.Columns);
    }

    [Theory(DisplayName = "ORML-359 a malformed key fact is refused as an invalid request")]
    [InlineData("empty-name")]
    [InlineData("no-columns")]
    [InlineData("arity")]
    [InlineData("action")]
    public void A_malformed_key_is_refused(string defect)
    {
        var bad = defect switch
        {
            "empty-name" => Key(table: " "),
            "no-columns" => new SchemaObservedForeignKey("k", [], new(null, "t", []),
                new(SchemaForeignKeyAction.NoAction, SchemaForeignKeyAction.NoAction, true)),
            "arity" => new SchemaObservedForeignKey("k", ["a", "b"], new(null, "t", ["x"]),
                new(SchemaForeignKeyAction.NoAction, SchemaForeignKeyAction.NoAction, true)),
            _ => Key(onDelete: (SchemaForeignKeyAction)99),
        };
        var target = Target(Sqlite, Parent(), Child());

        var failure = Assert.Throws<SchemaDiffException>(
            () => Observe(target, Sqlite, Parent(Sqlite), Child(Sqlite, bad)));

        Assert.Equal(SchemaDiffError.InvalidRequest, failure.Error);
    }

    [Fact(DisplayName = "ORML-359 the keys spend the catalogue object budget, one object each")]
    public void The_keys_count_against_the_object_budget()
    {
        var target = new SchemaDiffTarget(OrmSchema.Of("unit_fk", Parent(), Child()), "unit-v1",
            new("unit-scope", "main", ["fk_parents", "fk_children"]), new(8, 40, 2, 20, 500));
        var keys = new[] { Key("fk_a", "a", "t", "x"), Key("fk_b", "b", "t", "x"), Key("fk_c", "c", "t", "x") };

        var failure = Assert.Throws<SchemaDiffException>(
            () => Observe(target, Sqlite, Parent(Sqlite), Child(Sqlite, keys)));

        Assert.Equal(SchemaDiffError.LimitExceeded, failure.Error);
    }

    [Fact(DisplayName =
        "ORML-359 the digest of an observation does not depend on its key facts (every stored digest " +
        "stays valid)")]
    public void The_digest_ignores_the_key_facts()
    {
        var target = Target(Sqlite, Parent(), Child());

        var with = Observe(target, Sqlite, Parent(Sqlite), Child(Sqlite, Key()));
        var without = Observe(target, Sqlite, Parent(Sqlite), Child(Sqlite));

        Assert.Equal(without.Digest, with.Digest);
    }

    [Fact(DisplayName =
        "ORML-359 a recipe whose model keeps an unchanged key is emitted and validated (the recipe " +
        "checks everything but the keys)")]
    public void A_recipe_beside_an_unchanged_key_is_valid()
    {
        EntityDescriptor Notes(bool added) => added
            ? EntityDescriptor.Of("Note", "fk_notes", true).Property("Id", "id", ColumnType.Text, false, true)
                .Property("Body", "body", ColumnType.Text, true, false)
            : EntityDescriptor.Of("Note", "fk_notes", true).Property("Id", "id", ColumnType.Text, false, true);
        var target = Target(Sqlite, Parent(), Child(), Notes(true));
        var observed = new[] { Parent(Sqlite), Child(Sqlite, Key()),
            new SchemaObservedTable("fk_notes", SchemaFact<bool>.Known(true), [Column("id", true)],
                new(None(), None(), None(), None()) { ForeignKeys = SchemaCreatedInventory.NoKeys() }) };
        var report = Compare(target, Sqlite, observed);

        var artifact = Diff.Emit(report, new("1900_unit_keys", "Unit", "UnitKeys"));

        Assert.Equal(SchemaDiffStatus.Changes, report.Status);
        Assert.Equal(["AddNullableColumn"], report.Changes.Select(c => c.Kind.ToString()));
        Assert.NotNull(artifact);
    }
}
