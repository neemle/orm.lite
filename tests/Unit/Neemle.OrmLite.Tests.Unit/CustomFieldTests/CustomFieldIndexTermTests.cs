using System.Reflection;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Neemle.OrmLite.Tests.Unit.Doubles;

namespace Neemle.OrmLite.Tests.Unit.CustomFieldTests;

/// <summary>
/// ORML-312 on the Unit tier (no engine runs): IndexTerm.CustomFieldOf builds the CustomFieldRead node the ORML-311 marker
/// builds, so a migration's index expression is the query's expression, text for text, on both providers (AC1); the term's
/// identity, the index-set hash, the capabilities it asks for and the way MigrationOps classes the index (AC3); a bad name
/// is an ArgumentException and a read a provider cannot index is refused by capability before any statement of the unit,
/// and no new public member takes SQL text (AC4).
/// </summary>
public sealed class CustomFieldIndexTermTests
{
    private sealed class Item
    {
        public Guid Id { get; set; }

        public CustomFields Fields { get; set; } = new();
    }

    private static readonly EntityDescriptor Entity = EntityDescriptor.Of("Item", "unit_cfi_items", true)
        .Property("Id", "id", ColumnType.Uuid, false, true)
        .Property("Fields", "fields", ColumnType.Json, false, false)
        .JsonColumn("Fields", CustomFields.Writer);

    static CustomFieldIndexTermTests() => OrmMeta.Register<Item>(Entity);

    public static TheoryData<string> Providers => new() { { "postgres" }, { "sqlite" } };

    private static ISqlProvider ProviderOf(string id) => id == "postgres" ? PostgresProvider.Instance : SqliteProvider.Instance;

    private static readonly DateOnly Day = new(2026, 1, 2);

    private static Query<Item> Query(ISqlProvider provider) =>
        new(new OrmContext(new FakeDatabase().Source(), provider), _ => new Item());

    // The index statement for the terms, written by the serializer (PostgreSQL's capability check is the builder's, so an
    // instant term can still be compared as text here).
    private static string IndexText(ISqlProvider provider, params IndexTerm[] terms) =>
        provider.CreateSerializer().Serialize(new CreateIndex("ix", "t", NodeList.Of([.. terms.Select(t => t.ToNode())]))).Text;

    // "CREATE INDEX IF NOT EXISTS "ix" ON "t" (<expression>)" -> <expression>
    private static string Expression(string index) => index[(index.IndexOf(" (", StringComparison.Ordinal) + 2)..^1];

    private static string Built(ISqlProvider provider, params IndexTerm[] terms) =>
        Assert.Single(new MigrationBuilder(provider).CreateIndex("ix", "t", terms).Render(provider));

    // One entry per type a custom field is compared as: the marker in Where, and the term for the same type and name.
    public static TheoryData<string, string> Kinds()
    {
        var data = new TheoryData<string, string>();
        foreach (var provider in new[] { "postgres", "sqlite" })
        foreach (var kind in new[]
                 {
                     "string", "string?", "Guid", "Guid?", "DateOnly", "int", "int?", "long", "decimal", "double", "bool", "bool?",
                     "DateTimeOffset", "DateTimeOffset?",
                 })
            data.Add(provider, kind);
        return data;
    }

    private static (Statement Marker, IndexTerm Term) Pair(ISqlProvider provider, string kind) => kind switch
    {
        "string" => (Query(provider).Where(d => Db.CustomField<string>(d.Fields, "f") == "x").CompileSelect(), IndexTerm.CustomFieldOf<string>(Entity, "f")),
        "string?" => (Query(provider).Where(d => Db.CustomField<string?>(d.Fields, "f") == "x").CompileSelect(), IndexTerm.CustomFieldOf<string?>(Entity, "f")),
        "Guid" => (Query(provider).Where(d => Db.CustomField<Guid>(d.Fields, "f") == Guid.Empty).CompileSelect(), IndexTerm.CustomFieldOf<Guid>(Entity, "f")),
        "Guid?" => (Query(provider).Where(d => Db.CustomField<Guid?>(d.Fields, "f") == Guid.Empty).CompileSelect(), IndexTerm.CustomFieldOf<Guid?>(Entity, "f")),
        "DateOnly" => (Query(provider).Where(d => Db.CustomField<DateOnly>(d.Fields, "f") == Day).CompileSelect(), IndexTerm.CustomFieldOf<DateOnly>(Entity, "f")),
        "int" => (Query(provider).Where(d => Db.CustomField<int>(d.Fields, "f") == 1).CompileSelect(), IndexTerm.CustomFieldOf<int>(Entity, "f")),
        "int?" => (Query(provider).Where(d => Db.CustomField<int?>(d.Fields, "f") == 1).CompileSelect(), IndexTerm.CustomFieldOf<int?>(Entity, "f")),
        "long" => (Query(provider).Where(d => Db.CustomField<long>(d.Fields, "f") == 1L).CompileSelect(), IndexTerm.CustomFieldOf<long>(Entity, "f")),
        "decimal" => (Query(provider).Where(d => Db.CustomField<decimal>(d.Fields, "f") == 1m).CompileSelect(), IndexTerm.CustomFieldOf<decimal>(Entity, "f")),
        "double" => (Query(provider).Where(d => Db.CustomField<double>(d.Fields, "f") == 1d).CompileSelect(), IndexTerm.CustomFieldOf<double>(Entity, "f")),
        "bool" => (Query(provider).Where(d => Db.CustomField<bool>(d.Fields, "f") == true).CompileSelect(), IndexTerm.CustomFieldOf<bool>(Entity, "f")),
        "bool?" => (Query(provider).Where(d => Db.CustomField<bool?>(d.Fields, "f") == true).CompileSelect(), IndexTerm.CustomFieldOf<bool?>(Entity, "f")),
        "DateTimeOffset" => (Query(provider).Where(d => Db.CustomField<DateTimeOffset>(d.Fields, "f") == DateTimeOffset.UnixEpoch).CompileSelect(), IndexTerm.CustomFieldOf<DateTimeOffset>(Entity, "f")),
        "DateTimeOffset?" => (Query(provider).Where(d => Db.CustomField<DateTimeOffset?>(d.Fields, "f") == DateTimeOffset.UnixEpoch).CompileSelect(), IndexTerm.CustomFieldOf<DateTimeOffset?>(Entity, "f")),
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    [Theory(DisplayName = "ORML-312 AC1 the index expression of every comparable type is a substring of the statement of the marker query: the same text, the column unqualified in both")]
    [MemberData(nameof(Kinds))]
    public void The_term_is_the_expression_of_the_marker(string id, string kind)
    {
        var provider = ProviderOf(id);
        var (marker, term) = Pair(provider, kind);

        var expression = Expression(IndexText(provider, term));

        Assert.Contains(expression, marker.Text, StringComparison.Ordinal);
        Assert.Contains("\"fields\"", expression, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "ORML-312 AC1 the ordering marker renders the same expression, and the Descending term wraps it in the direction only")]
    [MemberData(nameof(Providers))]
    public void The_order_key_is_the_same_expression(string id)
    {
        var provider = ProviderOf(id);
        var ordered = Query(provider).OrderBy(d => Db.CustomField<int>(d.Fields, "f")).CompileSelect().Text;
        var plain = IndexTerm.CustomFieldOf<int>(Entity, "f");
        var descending = IndexTerm.CustomFieldOf<int>(Entity, "f", descending: true);

        Assert.Contains(Expression(IndexText(provider, plain)), ordered, StringComparison.Ordinal);
        Assert.Equal(Expression(IndexText(provider, plain)) + " DESC", Expression(IndexText(provider, descending)));
    }

    public static TheoryData<string, string, string> Golden() => new()
    {
        {
            "postgres", "string",
            "CREATE INDEX IF NOT EXISTS \"ix\" ON \"t\" ((CASE WHEN jsonb_typeof((\"fields\" -> 'f')) = 'string' THEN (\"fields\" ->> 'f') END COLLATE \"C\"))"
        },
        {
            "postgres", "int",
            "CREATE INDEX IF NOT EXISTS \"ix\" ON \"t\" ((CASE WHEN jsonb_typeof((\"fields\" -> 'f')) = 'number' THEN (\"fields\" -> 'f')::numeric END))"
        },
        {
            "postgres", "bool",
            "CREATE INDEX IF NOT EXISTS \"ix\" ON \"t\" ((CASE WHEN jsonb_typeof((\"fields\" -> 'f')) = 'boolean' THEN (\"fields\" -> 'f')::boolean END))"
        },
        { "sqlite", "string", "CREATE INDEX IF NOT EXISTS \"ix\" ON \"t\" (orm_json_field(\"fields\", 'f', 'text'))" },
        { "sqlite", "int", "CREATE INDEX IF NOT EXISTS \"ix\" ON \"t\" (orm_json_field(\"fields\", 'f', 'number'))" },
        { "sqlite", "bool", "CREATE INDEX IF NOT EXISTS \"ix\" ON \"t\" (orm_json_field(\"fields\", 'f', 'boolean'))" },
        { "sqlite", "DateTimeOffset", "CREATE INDEX IF NOT EXISTS \"ix\" ON \"t\" (orm_json_field(\"fields\", 'f', 'instant'))" },
    };

    [Theory(DisplayName = "ORML-312 AC1 the index statement is exactly this text per provider and kind, the name a quoted literal")]
    [MemberData(nameof(Golden))]
    public void The_statement_is_exactly(string id, string kind, string expected)
    {
        var provider = ProviderOf(id);
        var term = kind switch
        {
            "string" => IndexTerm.CustomFieldOf<string>(Entity, "f"),
            "int" => IndexTerm.CustomFieldOf<int>(Entity, "f"),
            "bool" => IndexTerm.CustomFieldOf<bool>(Entity, "f"),
            _ => IndexTerm.CustomFieldOf<DateTimeOffset>(Entity, "f"),
        };

        Assert.Equal(expected, Built(provider, term));
    }

    [Theory(DisplayName = "ORML-312 AC1 a Descending term writes DESC, a Number term composes with a plain column, the unique form writes UNIQUE")]
    [MemberData(nameof(Providers))]
    public void The_term_composes(string id)
    {
        var provider = ProviderOf(id);

        var descending = Built(provider, IndexTerm.CustomFieldOf<int>(Entity, "f", descending: true), IndexTerm.Asc("id"));
        var unique = Assert.Single(new MigrationBuilder(provider).CreateUniqueIndex("ux", "t", IndexTerm.CustomFieldOf<string>(Entity, "f")).Render(provider));

        Assert.Contains(" DESC", descending, StringComparison.Ordinal);
        Assert.Contains("\"id\"", descending, StringComparison.Ordinal);
        Assert.StartsWith("CREATE UNIQUE INDEX", unique, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "ORML-312 AC1 NULLS LAST is written on PostgreSQL and refused by name on SQLite before any statement (IndexNullsOrdering)")]
    public void Nulls_placement()
    {
        var term = IndexTerm.CustomFieldOf<int>(Entity, "f", descending: true).NullsLast();

        Assert.Contains("DESC NULLS LAST", Built(PostgresProvider.Instance, term), StringComparison.Ordinal);
        var refusal = Assert.Throws<CapabilityNotSupportedException>(() => Built(SqliteProvider.Instance, term));
        Assert.Equal(Capability.IndexNullsOrdering, refusal.Capability);
    }

    [Theory(DisplayName = "ORML-312 AC4 a lowered custom field term is refused by name where the node is built, "
        + "and Collate refuses at the call: the read carries its own comparison")]
    [InlineData(true)]
    [InlineData(false)]
    public void Lower_and_collate_are_refused(bool lower)
    {
        var term = IndexTerm.CustomFieldOf<string>(Entity, "f");
        // ORML-412 S4 (701.1): Collate refuses at the call now (ParamName collation), so the collate row asserts
        // there; the Lower row, and a collation a with-expression sets, stay refused by ToNode.
        var error = lower
            ? Assert.Throws<ArgumentException>((term with { Lower = true }).ToNode)
            : Assert.Throws<ArgumentException>(() => term.Collate("C"));

        Assert.Equal(lower ? "Lower" : "collation", error.ParamName);
        Assert.Contains("'f'", error.Message, StringComparison.Ordinal);
        Assert.Contains("lower or collate", error.Message, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "ORML-312 AC4 a name outside the ORML-310 grammar is an ArgumentException naming the parameter, and a null name an ArgumentNullException")]
    [InlineData("")]
    [InlineData("1a")]
    [InlineData("a-b")]
    [InlineData("a b")]
    [InlineData("x'; DROP TABLE t; --")]
    [InlineData("a\\b")]
    [InlineData("a\nb")]
    [InlineData("café")]
    public void A_bad_name_is_refused(string name)
    {
        var error = Assert.Throws<ArgumentException>(() => IndexTerm.CustomFieldOf<int>(Entity, name));

        Assert.Equal("name", error.ParamName);
        Assert.DoesNotContain("\n", error.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "ORML-312 AC4 a null name, a name of 64 characters, a null entity, an entity without a custom fields column and a type outside the list are each refused before anything is built")]
    public void Each_refusal_is_its_own_exception()
    {
        var noJson = EntityDescriptor.Of("Plain", "unit_cfi_plain", true).Property("Id", "id", ColumnType.Uuid, false, true);
        var otherJson = EntityDescriptor.Of("Other", "unit_cfi_other", true)
            .Property("Id", "id", ColumnType.Uuid, false, true)
            .Property("Doc", "doc", ColumnType.Json, true, false)
            .JsonColumn("Doc", _ => "{}");

        Assert.Equal("name", Assert.Throws<ArgumentNullException>(() => IndexTerm.CustomFieldOf<int>(Entity, null!)).ParamName);
        Assert.Equal("name", Assert.Throws<ArgumentException>(() => IndexTerm.CustomFieldOf<int>(Entity, new string('a', 64))).ParamName);
        Assert.Equal(new string('a', 63), IndexTerm.CustomFieldOf<int>(Entity, new string('a', 63)).CustomFieldName);
        Assert.Equal("entity", Assert.Throws<ArgumentNullException>(() => IndexTerm.CustomFieldOf<int>(null!, "f")).ParamName);
        var noColumn = Assert.Throws<ArgumentException>(() => IndexTerm.CustomFieldOf<int>(noJson, "f"));
        Assert.Equal("entity", noColumn.ParamName);
        Assert.Contains("Plain", noColumn.Message, StringComparison.Ordinal);
        Assert.Equal("entity", Assert.Throws<ArgumentException>(() => IndexTerm.CustomFieldOf<int>(otherJson, "f")).ParamName);
        foreach (var refusal in new[]
                 {
                     Assert.Throws<NotSupportedException>(() => IndexTerm.CustomFieldOf<float>(Entity, "f")),
                     Assert.Throws<NotSupportedException>(() => IndexTerm.CustomFieldOf<object>(Entity, "f")),
                     Assert.Throws<NotSupportedException>(() => IndexTerm.CustomFieldOf<IReadOnlyList<string>>(Entity, "f")),
                     Assert.Throws<NotSupportedException>(() => IndexTerm.CustomFieldOf<DateTime?>(Entity, "f")),
                 })
            Assert.Contains("DateTimeOffset", refusal.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "ORML-312 AC3 the term is not a key and the identity names its kind, the length of its name and the name, escaped; every older identity is unchanged")]
    public void Identity_and_key()
    {
        Assert.False(IndexTerm.CustomFieldOf<int>(Entity, "f").IsKey);
        Assert.Equal("fields:plain:asc:Unspecified::cf:Number:1:f", IndexTerm.CustomFieldOf<long>(Entity, "f").Identity);
        Assert.Equal("fields:plain:desc:Unspecified::cf:Text:3:a_b", IndexTerm.CustomFieldOf<Guid>(Entity, "a_b", descending: true).Identity);
        Assert.Equal("fields:plain:asc:Unspecified::cf:Boolean:1:f", IndexTerm.CustomFieldOf<bool?>(Entity, "f").Identity);
        Assert.Equal("fields:plain:asc:Unspecified::cf:Instant:1:f", IndexTerm.CustomFieldOf<DateTimeOffset>(Entity, "f").Identity);
        Assert.Equal("c:plain:asc:Unspecified:", IndexTerm.Asc("c").Identity);
        Assert.Equal("doc:plain:asc:Unspecified::json:Text:1:k", IndexTerm.JsonKeyOf("doc", "k").Identity);
        Assert.Equal("c:lowered:desc:First:NOCASE", (IndexTerm.LowerOf("c") with { Descending = true }).NullsFirst().Collate("NOCASE").Identity);
    }

    [Fact(DisplayName = "ORML-312 AC3 the kind and the name keep two term lists from sharing an identity, and the length prefix keeps a name from reading as the next term")]
    public void Identity_cannot_be_forged()
    {
        var number = IndexTerm.CustomFieldOf<int>(Entity, "f");

        Assert.NotEqual(number.Identity, IndexTerm.CustomFieldOf<string>(Entity, "f").Identity);
        Assert.NotEqual(number.Identity, IndexTerm.CustomFieldOf<int>(Entity, "g").Identity);
        Assert.NotEqual(number.Identity, IndexTerm.JsonKeyOf("fields", "f", JsonValueOrder.Number).Identity);
        Assert.NotEqual(number.Identity, new IndexTerm("fields").Identity);
        Assert.NotEqual(number, IndexTerm.CustomFieldOf<string>(Entity, "f"));
        Assert.NotEqual(number, IndexTerm.CustomFieldOf<int>(Entity, "g"));
        Assert.Equal(number, IndexTerm.CustomFieldOf<int?>(Entity, "f"));
        // A name cannot hold ':' or ',', so a longer name cannot be written to look like two terms: the length is part of it.
        Assert.NotEqual(
            IndexTerm.CustomFieldOf<int>(Entity, "ab").Identity,
            IndexTerm.CustomFieldOf<int>(Entity, "a").Identity + "b");
    }

    private static OrmSchema Schema(EntityDescriptor entity) => OrmSchema.Of("unit_cfi_hash", entity);

    private static EntityDescriptor Declared(params IndexTerm[] terms) => EntityDescriptor.Of("Item", "unit_cfi_declared", true)
        .Property("Id", "id", ColumnType.Uuid, false, true)
        .Property("Fields", "fields", ColumnType.Json, false, false)
        .JsonColumn("Fields", CustomFields.Writer)
        .Index("ix_cf", false, false, terms);

    [Fact(DisplayName = "ORML-312 AC3 the index-set hash follows the kind and the name of the term, so a changed field is a changed index set")]
    public void The_index_set_hash_follows_the_term()
    {
        var number = Schema(Declared(IndexTerm.CustomFieldOf<int>(Entity, "f"))).IndexSetHash;

        Assert.Equal(number, Schema(Declared(IndexTerm.CustomFieldOf<long>(Entity, "f"))).IndexSetHash);
        Assert.NotEqual(number, Schema(Declared(IndexTerm.CustomFieldOf<string>(Entity, "f"))).IndexSetHash);
        Assert.NotEqual(number, Schema(Declared(IndexTerm.CustomFieldOf<int>(Entity, "g"))).IndexSetHash);
        Assert.NotEqual(number, Schema(Declared(IndexTerm.CustomFieldOf<int>(Entity, "f", descending: true))).IndexSetHash);
    }

    private static CreateIndex Node(params IndexTerm[] terms) =>
        (CreateIndex)Assert.Single(new MigrationBuilder(PostgresProvider.Instance).CreateIndex("ix", "t", terms).Nodes);


    // The rule "a DateTimeOffset custom field needs TypedJsonKeyIndex" is written in three places that cannot share code (the
    // generator's analyzer by display name, CustomFieldKinds by type, the DDL check by kind); the analyzer's rows pin the same
    // nine types, this one pins the runtime side for each of them.
    [Fact(DisplayName = "ORML-312 only the DateTimeOffset term, of the nine comparable types and their nullable forms, requires TypedJsonKeyIndex")]
    public void Only_the_instant_requires_the_typed_key_index()
    {
        var types = new[]
        {
            typeof(string), typeof(Guid), typeof(DateOnly), typeof(int), typeof(long), typeof(decimal), typeof(double), typeof(bool), typeof(DateTimeOffset),
        };
        foreach (var type in types)
        foreach (var nullable in new[] { false, true })
        {
            var t = nullable && type.IsValueType ? typeof(Nullable<>).MakeGenericType(type) : type;
            var term = (IndexTerm)typeof(IndexTerm).GetMethod(nameof(IndexTerm.CustomFieldOf))!.MakeGenericMethod(t)
                .Invoke(null, [Entity, "f", false])!;

            Assert.Equal(type == typeof(DateTimeOffset), Node(term).Requires().Contains(Capability.TypedJsonKeyIndex));
        }
    }

    [Fact(DisplayName = "ORML-312 AC3 the node asks for the expression and the document, and for the typed key index only for an instant")]
    public void Requires_lists()
    {
        Assert.Equal([Capability.IndexExpression], Node(IndexTerm.CustomFieldOf<string>(Entity, "f")).Requires());
        Assert.Equal([Capability.IndexExpression], Node(IndexTerm.CustomFieldOf<int>(Entity, "f", descending: true)).Requires());
        Assert.Equal([Capability.IndexExpression], Node(IndexTerm.CustomFieldOf<bool>(Entity, "f")).Requires());
        Assert.Equal([Capability.IndexExpression], Node(IndexTerm.CustomFieldOf<Guid>(Entity, "f"), "id").Requires());
        Assert.Equal([Capability.IndexExpression], Node("id", IndexTerm.CustomFieldOf<DateOnly>(Entity, "f")).Requires());
        Assert.Equal(
            [Capability.IndexExpression, Capability.TypedJsonKeyIndex],
            Node(IndexTerm.CustomFieldOf<DateTimeOffset>(Entity, "f")).Requires());
        Assert.Equal(
            [Capability.IndexExpression, Capability.TypedJsonKeyIndex],
            Node(IndexTerm.CustomFieldOf<DateTimeOffset?>(Entity, "f", descending: true)).Requires());
        Assert.Equal(
            [Capability.IndexExpression, Capability.TypedJsonKeyIndex],
            Node(IndexTerm.CustomFieldOf<int>(Entity, "f"), IndexTerm.CustomFieldOf<DateTimeOffset>(Entity, "g")).Requires());
        var read = Assert.IsType<CustomFieldRead>(IndexTerm.CustomFieldOf<int>(Entity, "f").ToNode());
        Assert.Equal([Capability.JsonDocument], read.Requires());
    }

    [Fact(DisplayName = "ORML-312 AC4 PostgreSQL refuses an instant term by name before any statement of the unit, SQLite accepts it, and the other kinds are accepted by both")]
    public void An_instant_is_refused_on_postgres_only()
    {
        MigrationContribution Unit(ISqlProvider provider, IndexTerm term)
        {
            var builder = new MigrationBuilder(provider)
                .CreateTable("marker", t => t.Column("id", ColumnType.Int64, false, true).Column("fields", ColumnType.Json, false));
            builder.CreateIndex("ix_marker", "marker", term);
            return MigrationContribution.Of("0001_marker", Reversibility.Reversible, builder.Nodes);
        }

        var instant = IndexTerm.CustomFieldOf<DateTimeOffset>(Entity, "f");
        var refusal = Assert.Throws<CapabilityNotSupportedException>(() => Unit(PostgresProvider.Instance, instant).Render(PostgresProvider.Instance));

        Assert.Equal(Capability.TypedJsonKeyIndex, refusal.Capability);
        Assert.Equal("postgres", refusal.Provider);
        Assert.Contains("ix_marker", refusal.Message, StringComparison.Ordinal);
        Assert.Equal(2, Unit(SqliteProvider.Instance, instant).Render(SqliteProvider.Instance).Count);
        foreach (var term in new[]
                 {
                     IndexTerm.CustomFieldOf<string>(Entity, "f"), IndexTerm.CustomFieldOf<int>(Entity, "f"),
                     IndexTerm.CustomFieldOf<bool>(Entity, "f"),
                 })
        {
            Assert.Equal(2, Unit(PostgresProvider.Instance, term).Render(PostgresProvider.Instance).Count);
            Assert.Equal(2, Unit(SqliteProvider.Instance, term).Render(SqliteProvider.Instance).Count);
        }
    }

    [Fact(DisplayName = "ORML-312 AC3 the index is Reversible and its derived inverse is DropIndex of the same name")]
    public void Classed_reversible_with_a_drop_index_inverse()
    {
        var create = Node(IndexTerm.CustomFieldOf<int>(Entity, "f"));

        Assert.Equal(OpClass.Reversible, MigrationOps.ClassOf(create));
        Assert.Equal(new DropIndex("ix"), MigrationOps.Inverse(create));
        var unique = (CreateIndex)Assert.Single(new MigrationBuilder(PostgresProvider.Instance).CreateUniqueIndex("ux", "t", IndexTerm.CustomFieldOf<string>(Entity, "f")).Nodes);
        Assert.Equal(OpClass.Reversible, MigrationOps.ClassOf(unique));
        Assert.Equal(new DropIndex("ux"), MigrationOps.Inverse(unique));
    }

    [Fact(DisplayName = "ORML-312 AC4 the new members are CustomFieldOf with a name that is checked, and two internal-init properties: no public member takes SQL text and the MigrationBuilder has no new member")]
    public void No_new_member_takes_sql_text()
    {
        var factory = typeof(IndexTerm).GetMethod(nameof(IndexTerm.CustomFieldOf))!;
        var parameters = factory.GetParameters();

        Assert.True(factory.IsGenericMethodDefinition);
        Assert.Equal([typeof(EntityDescriptor), typeof(string), typeof(bool)], parameters.Select(p => p.ParameterType));
        Assert.Equal(["entity", "name", "descending"], parameters.Select(p => p.Name));
        Assert.True(parameters[2].IsOptional);
        Assert.Equal(false, parameters[2].DefaultValue);
        var name = typeof(IndexTerm).GetProperty(nameof(IndexTerm.CustomFieldName))!;
        Assert.True(name.GetMethod!.IsPublic);
        Assert.False(name.SetMethod!.IsPublic);
        var kind = typeof(IndexTerm).GetProperty("CustomFieldKind", BindingFlags.Instance | BindingFlags.NonPublic)!;
        Assert.False(kind.GetMethod!.IsPublic);
        Assert.DoesNotContain(
            typeof(EntityDescriptor).GetMethods(BindingFlags.Instance | BindingFlags.Public),
            m => m.Name.Contains("CustomField", StringComparison.Ordinal));
        Assert.DoesNotContain(
            typeof(MigrationBuilder).GetMethods(BindingFlags.Instance | BindingFlags.Public),
            m => m.Name.Contains("CustomField", StringComparison.Ordinal));
    }

    [Fact(DisplayName = "ORML-312 AC4 the term reaches the entity's custom fields column and not another JSON column")]
    public void The_column_is_the_custom_fields_one()
    {
        var entity = EntityDescriptor.Of("Both", "unit_cfi_both", true)
            .Property("Id", "id", ColumnType.Uuid, false, true)
            .Property("Doc", "doc", ColumnType.Json, true, false)
            .Property("Bag", "bag_json", ColumnType.Json, false, false)
            .JsonColumn("Doc", _ => "{}")
            .JsonColumn("Bag", CustomFields.Writer);

        var read = Assert.IsType<CustomFieldRead>(IndexTerm.CustomFieldOf<int>(entity, "f").ToNode());

        Assert.Equal(new ColumnRef("bag_json"), read.Document);
        Assert.Equal("f", read.Field);
    }
}
