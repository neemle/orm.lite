using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Tests.Unit.Doubles;
using Diff = global::Neemle.OrmLite.SchemaDiff;

namespace Neemle.OrmLite.Tests.Unit.SchemaDiff;

/// <summary>
/// ORML-120 and schema diff over hand-built observations (QA round 2, F15/F16): the generated-key flag travels through
/// compare, emit, the emitted source, the recipe identity and the strict CREATE, and an identity key re-diffs to NoOp.
/// </summary>
public sealed class GeneratedKeySchemaDiffTests
{
    private const string Postgres = "postgres:schema-diff-v1";

    private const string Sqlite = "sqlite:schema-diff-v1";

    private static EntityDescriptor Entity(string table, ColumnType key, bool generated)
    {
        var entity = EntityDescriptor.Of("E" + table, table, true)
            .Property("Id", "id", key, false, true)
            .Property("Note", "note", ColumnType.Text, true, false);
        return generated ? entity.GeneratedKey() : entity;
    }

    private static SchemaDiffTarget Target(string profile, params EntityDescriptor[] entities) =>
        new(OrmSchema.Of("unit_sd", entities), "unit-v1",
            new("unit-scope", profile == Postgres ? "public" : "main", entities.Select(e => e.Table).ToArray()),
            new(8, 40, 400, 20, 500));

    private static SchemaFact<IReadOnlyList<SchemaObjectStamp>> None() => SchemaFact<IReadOnlyList<SchemaObjectStamp>>.Known([]);

    private static SchemaObservedColumn Column(string name, string type, bool key, bool identity) =>
        new(name, SchemaFact<SchemaStorageType>.Known(new(type, null, null)), SchemaFact<bool>.Known(!key),
            SchemaFact<int>.Known(key ? 1 : 0), new(SchemaFact<SchemaDefault>.Known(new(SchemaDefaultKind.None)),
                SchemaFact<bool>.Known(false), SchemaFact<bool>.Known(identity), SchemaFact<string?>.Known(null)));

    private static SchemaObservedTable Existing(string table, string keyType, bool keyIdentity, bool noteIdentity = false,
        params (string Column, string Digest)[] constrained) =>
        new(table, SchemaFact<bool>.Known(true),
            [Column("id", keyType, true, keyIdentity), Column("note", "text", false, noteIdentity)],
            new(None(), SchemaFact<IReadOnlyList<SchemaObjectStamp>>.Known(
                constrained.Select(c => new SchemaObjectStamp("constraint", c.Column, c.Digest)).ToArray()),
                None(), None())
            { ForeignKeys = SchemaCreatedInventory.NoKeys() });

    // The digest SQLite reports for "id" integer NOT NULL PRIMARY KEY AUTOINCREMENT CHECK ("id" <= 2147483647).
    private const string IntRange = "686c4c48b58c453e8e799a90395d19d22e3bd2d77f8fdd96e0fa754239f356dc";

    private static SchemaObservedTable Missing(string table) => new(table, SchemaFact<bool>.Known(false), [],
        new(None(), None(), None(), None()) { ForeignKeys = SchemaCreatedInventory.NoKeys() });

    private static SchemaDiffReport Compare(SchemaDiffTarget target, string profile, params SchemaObservedTable[] tables) =>
        Diff.Compare(target, SchemaDiffObservation.FromFacts(new("unit-database", profile, true), tables,
            new(SchemaFact<bool>.Known(true), SchemaFact<IReadOnlyList<string>>.Known([OrmSchema.BaselinePrefix + "unit_sd"])),
            new(target, profile)));

    [Theory(DisplayName = "AC-120-01 an identity key of a generated-key table re-diffs to NoOp; identity anywhere else is a change")]
    [InlineData(true, true, false, SchemaDiffStatus.NoOp)]
    [InlineData(true, false, false, SchemaDiffStatus.ManualRequired)]
    [InlineData(true, true, true, SchemaDiffStatus.ManualRequired)]
    [InlineData(false, true, false, SchemaDiffStatus.ManualRequired)]
    [InlineData(false, false, false, SchemaDiffStatus.NoOp)]
    public void Identity_is_expected_on_the_generated_key_only(bool generated, bool keyIdentity, bool noteIdentity,
        SchemaDiffStatus status)
    {
        var target = Target(Postgres, Entity("items", ColumnType.Int64, generated));

        var report = Compare(target, Postgres, Existing("items", "bigint", keyIdentity, noteIdentity));

        Assert.Equal(status, report.Status);
    }

    [Fact(DisplayName = "AC-120-01 a new generated-key table is emitted with its identity flag, in the nodes, the source and the version")]
    public void A_new_generated_table_keeps_its_identity()
    {
        var generated = Target(Postgres, Entity("plain_items", ColumnType.Int64, false), Entity("items", ColumnType.Int64, true));
        var plain = Target(Postgres, Entity("plain_items", ColumnType.Int64, false), Entity("items", ColumnType.Int64, false));

        var artifact = Diff.Emit(Compare(generated, Postgres, Missing("plain_items"), Missing("items")),
            new("0099_unit", "Unit.Recipes", "Recipe"));
        var control = Diff.Emit(Compare(plain, Postgres, Missing("plain_items"), Missing("items")),
            new("0099_unit", "Unit.Recipes", "Recipe"));

        Assert.Single(System.Text.RegularExpressions.Regex.Matches(artifact.CSharpSource, "with \\{ Generated = true \\}"));
        Assert.Contains(".GeneratedKey()", artifact.CSharpSource, StringComparison.Ordinal);
        Assert.DoesNotContain("Generated", control.CSharpSource, StringComparison.Ordinal);
        Assert.NotEqual(control.Version, artifact.Version);
    }

    [Theory(DisplayName = "AC-120-01 schema diff refuses to create an identity table it cannot build like the baseline does")]
    [InlineData(Postgres, ColumnType.Int64, "items", SchemaDiffStatus.Changes)]
    [InlineData(Postgres, ColumnType.Int32, "items", SchemaDiffStatus.Changes)]
    [InlineData(Postgres, ColumnType.Int64, "items_with_a_name_long_enough_that_its_sequence_would_be_cut", SchemaDiffStatus.ManualRequired)]
    [InlineData(Sqlite, ColumnType.Int64, "items", SchemaDiffStatus.Changes)]
    [InlineData(Sqlite, ColumnType.Int32, "items", SchemaDiffStatus.ManualRequired)]
    public void Only_a_baseline_identity_is_created(string profile, ColumnType key, string table, SchemaDiffStatus status)
    {
        var report = Compare(Target(profile, Entity(table, key, true)), profile, Missing(table));

        Assert.Equal(status, report.Status);
    }

    [Fact(DisplayName = "AC-120-01 an observation taken for a target without the generated key cannot be compared with one that has it")]
    public void The_generated_key_is_part_of_the_target()
    {
        var with = Target(Postgres, Entity("items", ColumnType.Int64, true));
        var without = Target(Postgres, Entity("items", ColumnType.Int64, false));
        var observation = SchemaDiffObservation.FromFacts(new("unit-database", Postgres, true), [Missing("items")],
            new(SchemaFact<bool>.Known(true), SchemaFact<IReadOnlyList<string>>.Known([])), new(without, Postgres));

        Assert.Equal(SchemaDiffError.ScopeMismatch,
            Assert.Throws<SchemaDiffException>(() => Diff.Compare(with, observation)).Error);
    }

    [Fact(DisplayName = "AC-120-01 the strict PostgreSQL CREATE of schema diff spells the identity the baseline spells")]
    public void The_strict_create_spells_the_identity()
    {
        var serializer = (ISchemaDiffDdlSerializer)Postgres_.Provider.CreateSerializer();
        var table = new CreateTable("items", [
            new ColumnDef("id", new TypeRef(ColumnType.Int64), false, true) { Generated = true },
            new ColumnDef("note", new TypeRef(ColumnType.Text)),
        ]);

        var text = serializer.SerializeStrictCreate(table).Text;

        Assert.Contains("\"id\" bigint CONSTRAINT", text, StringComparison.Ordinal);
        Assert.Contains("NOT NULL GENERATED BY DEFAULT AS IDENTITY CONSTRAINT", text, StringComparison.Ordinal);
        Assert.DoesNotContain("\"note\" text GENERATED", text, StringComparison.Ordinal);
    }

    // A provider double whose catalog is the hand-built observation of the target it is asked about.
    private sealed class Inspecting : ISqlProvider, ISchemaDiffProvider
    {
        public SchemaDiffInspection? Request { get; private set; }

        public string Id => "postgres";

        public CapabilitySet Capabilities => Postgres_.Provider.Capabilities;

        public ISerializer CreateSerializer() => Postgres_.Provider.CreateSerializer();

        public Task<SchemaDiffObservation> InspectAsync(System.Data.Common.DbConnection connection,
            SchemaDiffInspection request, CancellationToken ct)
        {
            Request = request;
            return Task.FromResult(SchemaDiffObservation.FromFacts(new("unit-database", Postgres, true),
                [Existing("items", "bigint", true)],
                new(SchemaFact<bool>.Known(true), SchemaFact<IReadOnlyList<string>>.Known([OrmSchema.BaselinePrefix + "unit_sd"])),
                new(request.Target, Postgres)));
        }

        public Task<ISchemaDiffApplySession> BeginDiffApplyAsync(System.Data.Common.DbConnection connection,
            SchemaDiffInspection request, CancellationToken ct) => throw new NotSupportedException();
    }

    [Fact(DisplayName = "AC-120-01 observing a generated-key target inspects a copy that keeps the generated key (QA round 3, R3M12)")]
    public async Task Observing_copies_the_target_with_its_generated_key()
    {
        var provider = new Inspecting();
        await using var db = new OrmContext(new FakeDatabase().Source(), provider);
        var target = Target(Postgres, Entity("items", ColumnType.Int64, true));

        var observation = await Diff.ObserveAsync(db, target);

        Assert.True(provider.Request!.Target.Schema.Entities.Single().KeyGenerated);
        Assert.NotSame(target, provider.Request.Target);
        Assert.Equal(SchemaDiffStatus.NoOp, Diff.Compare(target, observation).Status);
    }

    [Fact(DisplayName = "AC-120-01 two recipes that differ only in whether an existing table's key is generated have different versions (QA round 3, R3M7)")]
    public void The_generated_key_of_an_existing_table_is_part_of_the_version()
    {
        var generated = Target(Postgres, Entity("items", ColumnType.Int64, true), Entity("other", ColumnType.Int64, false));
        var plain = Target(Postgres, Entity("items", ColumnType.Int64, false), Entity("other", ColumnType.Int64, false));

        var a = Diff.Emit(Compare(generated, Postgres, Existing("items", "bigint", true), Missing("other")),
            new("0099_unit", "Unit.Recipes", "Recipe"));
        var b = Diff.Emit(Compare(plain, Postgres, Existing("items", "bigint", false), Missing("other")),
            new("0099_unit", "Unit.Recipes", "Recipe"));

        Assert.DoesNotContain("Generated = true", a.CSharpSource, StringComparison.Ordinal);
        Assert.NotEqual(b.Version, a.Version);
    }

    [Theory(DisplayName = "AC-120-01 a SQLite identity is compared by its key column's constraint: exactly the baseline's int-range CHECK for an int, none for a long (QA round 3 F22, fresh pass R1-F3)")]
    [InlineData(ColumnType.Int32, "id", IntRange, SchemaDiffStatus.NoOp)]
    [InlineData(ColumnType.Int64, "note", "unrelated", SchemaDiffStatus.NoOp)]
    [InlineData(ColumnType.Int32, "note", IntRange, SchemaDiffStatus.ManualRequired)]
    [InlineData(ColumnType.Int64, "id", IntRange, SchemaDiffStatus.ManualRequired)]
    [InlineData(ColumnType.Int32, "id", "check-id-at-least-zero", SchemaDiffStatus.ManualRequired)]
    [InlineData(ColumnType.Int64, "id", "check-id-at-least-zero", SchemaDiffStatus.ManualRequired)]
    public void A_sqlite_identity_is_held_to_its_range(ColumnType key, string column, string digest, SchemaDiffStatus status)
    {
        var report = Compare(Target(Sqlite, Entity("items", key, true)), Sqlite,
            Existing("items", "integer", true, false, (column, digest)));

        Assert.Equal(status, report.Status);
        Assert.Equal(status != SchemaDiffStatus.NoOp, report.Changes.Any(c => c.Category == "identity-range"));
    }

    [Theory(DisplayName = "AC-120-01 a PostgreSQL identity sequence may not share its name with a requested table or another identity's sequence (QA round 3, F21)")]
    [InlineData(Postgres, "unsupported-create-effects")]
    [InlineData(Sqlite, "plain-managed-table")]
    public void Sequence_names_are_unique_on_postgres(string profile, string category)
    {
        // items_y has the sequence items_y_id_seq, and so has items with its key y_id; the table owner_id_seq takes the
        // name of the sequence of owner, which on its own would be created (a plain table never is refused for it).
        var other = EntityDescriptor.Of("Other", "items", true)
            .Property("Id", "y_id", ColumnType.Int64, false, true).GeneratedKey();
        var target = Target(profile, Entity("items_y", ColumnType.Int64, true), other, Entity("plain", ColumnType.Int64, false),
            Entity("owner_id_seq", ColumnType.Int64, false));
        var owner = Target(profile, Entity("owner", ColumnType.Int64, true), Entity("owner_id_seq", ColumnType.Int64, false));

        var report = Compare(target, profile, Missing("items"), Missing("items_y"), Missing("plain"), Missing("owner_id_seq"));
        var squatted = Compare(owner, profile, Missing("owner"), Missing("owner_id_seq"));

        Assert.Equal(category, report.Changes.Single(c => c.Object.Table == "items").Category);
        Assert.Equal(category, report.Changes.Single(c => c.Object.Table == "items_y").Category);
        Assert.Equal("plain-managed-table", report.Changes.Single(c => c.Object.Table == "plain").Category);
        Assert.Equal("plain-managed-table", report.Changes.Single(c => c.Object.Table == "owner_id_seq").Category);
        Assert.Equal(category, squatted.Changes.Single(c => c.Object.Table == "owner").Category);
        Assert.Equal(category, squatted.Changes.Single(c => c.Object.Table == "owner_id_seq").Category);
    }

    private static class Postgres_
    {
        internal static readonly ISqlProvider Provider = Neemle.OrmLite.Postgres.PostgresProvider.Instance;
    }
}
