using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Tests.Unit.Doubles;
using Diff = global::Neemle.OrmLite.SchemaDiff;

namespace Neemle.OrmLite.Tests.Unit.SchemaDiff;

/// <summary>
/// ORML-590 F2: the schema diff compares a key by position and column set, so a composite key compares part by part on an
/// existing table, and a different set, arity or order is the named KeyOrConstraintChange. Hand-built observations, no engine.
/// </summary>
public sealed class CompositeKeySchemaDiffTests
{
    private const string Postgres = "postgres:schema-diff-v1";

    private const string Sqlite = "sqlite:schema-diff-v1";

    private static string Long(string profile) => profile == Postgres ? "bigint" : "integer";

    // Three int64 columns a, b, c and a note; the key is the columns named, in the order given, the others are nullable.
    private static EntityDescriptor Entity(string table, params string[] key)
    {
        var entity = EntityDescriptor.Of("E" + table, table, true);
        foreach (var column in new[] { "a", "b", "c" })
            entity.Property(column.ToUpperInvariant(), column, ColumnType.Int64, !key.Contains(column), key.Contains(column));
        entity.Property("Note", "note", ColumnType.Text, true, false);
        return key.Length > 1 ? entity.CompositeKey(key.Select(k => k.ToUpperInvariant()).ToArray()) : entity;
    }

    private static SchemaDiffTarget Target(string profile, params EntityDescriptor[] entities) =>
        new(OrmSchema.Of("unit_ck", entities), "unit-v1",
            new("unit-scope", profile == Postgres ? "public" : "main", entities.Select(e => e.Table).ToArray()),
            new(8, 40, 400, 20, 500));

    private static SchemaFact<IReadOnlyList<SchemaObjectStamp>> None() =>
        SchemaFact<IReadOnlyList<SchemaObjectStamp>>.Known([]);

    private static SchemaObservedColumn Column(string name, string type, int position, bool nullable) =>
        new(name, SchemaFact<SchemaStorageType>.Known(new(type, null, null)), SchemaFact<bool>.Known(nullable),
            SchemaFact<int>.Known(position), new(SchemaFact<SchemaDefault>.Known(new(SchemaDefaultKind.None)),
                SchemaFact<bool>.Known(false), SchemaFact<bool>.Known(false), SchemaFact<string?>.Known(null)));

    // The table as the catalogue reports it: a, b and c at the key positions given (0 outside the key), and the note. A column is
    // NOT NULL when the model's key (the names in notNull) holds it, so that only the key differs from the model.
    private static SchemaObservedTable Existing(string profile, string table, string notNull, int a, int b, int c) =>
        new(table, SchemaFact<bool>.Known(true),
            [Column("a", Long(profile), a, !notNull.Contains('a')), Column("b", Long(profile), b, !notNull.Contains('b')),
                Column("c", Long(profile), c, !notNull.Contains('c')), Column("note", "text", 0, true)],
            new(None(), None(), None(), None()) { ForeignKeys = SchemaCreatedInventory.NoKeys() });

    private static SchemaObservedTable Missing(string table) =>
        new(table, SchemaFact<bool>.Known(false), [],
            new(None(), None(), None(), None()) { ForeignKeys = SchemaCreatedInventory.NoKeys() });

    private static SchemaDiffReport Compare(SchemaDiffTarget target, string profile, params SchemaObservedTable[] tables) =>
        Diff.Compare(target, SchemaDiffObservation.FromFacts(new("unit-database", profile, true), tables,
            new(SchemaFact<bool>.Known(true), SchemaFact<IReadOnlyList<string>>.Known([OrmSchema.BaselinePrefix + "unit_ck"])),
            new(target, profile)));

    private static string Describe(SchemaDiffReport report) => report.Status + " [" + string.Join(";",
        report.Changes.Select(c => c.Kind + " " + c.Object.Table + "." + c.Object.Column + " " + c.Category)) + "]";

    [Theory(DisplayName = "AC-590-03 identical composite keys are equal, on both providers")]
    [InlineData(Postgres)]
    [InlineData(Sqlite)]
    public void The_same_composite_key_is_no_difference(string profile)
    {
        var report = Compare(Target(profile, Entity("t", "a", "b")), profile, Existing(profile, "t", "ab", 1, 2, 0));

        Assert.Equal("NoOp []", Describe(report));
    }

    [Theory(DisplayName = "AC-590-03 a key column the model adds is a named key change (the model key has one column more than the table's)")]
    [InlineData(Postgres)]
    [InlineData(Sqlite)]
    public void An_added_key_column_is_the_named_change(string profile)
    {
        var report = Compare(Target(profile, Entity("t", "a", "b", "c")), profile, Existing(profile, "t", "abc", 1, 2, 0));

        Assert.Equal("ManualRequired [KeyOrConstraintChange t.c key]", Describe(report));
    }

    [Theory(DisplayName = "AC-590-03 a key column the model drops is a named key change (the table's key has one column more than the model's)")]
    [InlineData(Postgres)]
    [InlineData(Sqlite)]
    public void A_removed_key_column_is_the_named_change(string profile)
    {
        var report = Compare(Target(profile, Entity("t", "a", "b")), profile, Existing(profile, "t", "ab", 1, 2, 3));

        Assert.Equal("ManualRequired [KeyOrConstraintChange t.c key]", Describe(report));
    }

    [Theory(DisplayName = "AC-590-03 a reordered composite key is a named key change on each column that moved")]
    [InlineData(Postgres)]
    [InlineData(Sqlite)]
    public void A_reordered_key_is_the_named_change(string profile)
    {
        var report = Compare(Target(profile, Entity("t", "a", "b")), profile, Existing(profile, "t", "ab", 2, 1, 0));

        Assert.Equal("ManualRequired [KeyOrConstraintChange t.a key;KeyOrConstraintChange t.b key]", Describe(report));
    }

    [Theory(DisplayName = "AC-590-03 a sole key is compared as before: position 1, and no key at all differs")]
    [InlineData(Postgres)]
    [InlineData(Sqlite)]
    public void A_sole_key_is_unchanged(string profile)
    {
        var target = Target(profile, Entity("t", "a"));

        Assert.Equal("NoOp []", Describe(Compare(target, profile, Existing(profile, "t", "a", 1, 0, 0))));
        Assert.Equal("ManualRequired [KeyOrConstraintChange t.a key]",
            Describe(Compare(target, profile, Existing(profile, "t", "a", 0, 0, 0))));
    }

    [Fact(DisplayName = "AC-590-03 a table that does not exist and has a composite key keeps today's refusal")]
    public void A_missing_composite_table_is_still_refused()
    {
        var report = Compare(Target(Sqlite, Entity("t", "a", "b")), Sqlite, Missing("t"));

        Assert.Equal("ManualRequired [KeyOrConstraintChange t. unsupported-declared-effects]", Describe(report));
    }

    [Fact(DisplayName = "AC-590-03 a composite key declared as generated is refused, not compared")]
    public void A_generated_composite_key_is_refused()
    {
        var report = Compare(Target(Sqlite, Entity("t", "a", "b").GeneratedKey()), Sqlite,
            Existing(Sqlite, "t", "ab", 1, 2, 0));

        Assert.Equal("ManualRequired [KeyOrConstraintChange t. unsupported-declared-effects]", Describe(report));
    }

    [Fact(DisplayName = "AC-590-03 a composite-key table that declares an index keeps the declared-effects refusal")]
    public void A_composite_table_with_a_declared_index_is_still_refused()
    {
        var entity = Entity("t", "a", "b");
        entity.Index("ix_t_note", false, false, "note");

        var report = Compare(Target(Sqlite, entity), Sqlite, Existing(Sqlite, "t", "ab", 1, 2, 0));

        Assert.Equal("ManualRequired [KeyOrConstraintChange t. unsupported-declared-effects]", Describe(report));
    }

    private static SchemaDiffArtifact Emit(string profile, params string[] key)
    {
        var entity = Entity("t", key);
        entity.Property("Extra", "extra", ColumnType.Int64, true, false);
        var target = Target(profile, entity);
        var observed = Existing(profile, "t", string.Concat(key), key.ToList().IndexOf("a") + 1, key.ToList().IndexOf("b") + 1, 0);
        var report = Compare(target, profile, observed);
        Assert.Equal(SchemaDiffStatus.Changes, report.Status);
        return Diff.Emit(report, new("0099_unit", "Unit.Recipes", "Recipe"));
    }

    [Theory(DisplayName = "AC-590-03 two models that differ only in the order of their composite key have different recipe versions, and the source names the key order")]
    [InlineData(Postgres)]
    [InlineData(Sqlite)]
    public void The_key_order_is_part_of_the_target_identity_and_the_emitted_source(string profile)
    {
        var forward = Emit(profile, "a", "b");
        var backward = Emit(profile, "b", "a");

        Assert.NotEqual(forward.Version, backward.Version);
        Assert.Contains(".CompositeKey(", forward.CSharpSource, StringComparison.Ordinal);
        Assert.Contains("\"A\", \"B\"", forward.CSharpSource.Replace("\n", "").Replace("            ", ""), StringComparison.Ordinal);
        Assert.Contains("\"B\", \"A\"", backward.CSharpSource.Replace("\n", "").Replace("            ", ""), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "AC-590-03 a sole-key target emits no composite key")]
    public void A_sole_key_emits_no_composite_declaration()
    {
        Assert.DoesNotContain("CompositeKey", Emit(Sqlite, "a").CSharpSource, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "AC-590-03 an observation taken for a target with another key order cannot be compared with this one")]
    public void An_observation_of_another_key_order_is_a_scope_mismatch()
    {
        var forward = Target(Sqlite, Entity("t", "a", "b"));
        var backward = Target(Sqlite, Entity("t", "b", "a"));
        var observation = SchemaDiffObservation.FromFacts(new("unit-database", Sqlite, true),
            [Existing(Sqlite, "t", "ab", 1, 2, 0)], new(SchemaFact<bool>.Known(true),
                SchemaFact<IReadOnlyList<string>>.Known([])), new(backward, Sqlite));

        Assert.Equal(SchemaDiffError.ScopeMismatch,
            Assert.Throws<SchemaDiffException>(() => Diff.Compare(forward, observation)).Error);
    }

    // A provider double whose inspection records the target it is asked about.
    private sealed class Inspecting : ISqlProvider, ISchemaDiffProvider
    {
        public SchemaDiffInspection? Request { get; private set; }

        public string Id => "sqlite";

        public CapabilitySet Capabilities => Neemle.OrmLite.Sqlite.SqliteProvider.Instance.Capabilities;

        public ISerializer CreateSerializer() => Neemle.OrmLite.Sqlite.SqliteProvider.Instance.CreateSerializer();

        public Task<SchemaDiffObservation> InspectAsync(System.Data.Common.DbConnection connection,
            SchemaDiffInspection request, CancellationToken ct)
        {
            Request = request;
            return Task.FromResult(SchemaDiffObservation.FromFacts(new("unit-database", Sqlite, true),
                [Existing(Sqlite, "t", "ab", 2, 1, 0)], new(SchemaFact<bool>.Known(true),
                    SchemaFact<IReadOnlyList<string>>.Known([OrmSchema.BaselinePrefix + "unit_ck"])),
                new(request.Target, Sqlite)));
        }

        public Task<ISchemaDiffApplySession> BeginDiffApplyAsync(System.Data.Common.DbConnection connection,
            SchemaDiffInspection request, CancellationToken ct) => throw new NotSupportedException();
    }

    [Fact(DisplayName = "AC-590-03 observing a composite-key target inspects a copy that keeps the key order")]
    public async Task Observing_copies_the_target_with_its_key_order()
    {
        var provider = new Inspecting();
        await using var db = new OrmContext(new FakeDatabase().Source(), provider);
        var target = Target(Sqlite, Entity("t", "b", "a"));

        var observation = await Diff.ObserveAsync(db, target);

        var copy = provider.Request!.Target.Schema.Entities.Single();
        Assert.Equal(["b", "a"], copy.KeyColumns.Select(c => c.Column));
        Assert.Equal("NoOp []", Describe(Diff.Compare(target, observation)));
    }
}
