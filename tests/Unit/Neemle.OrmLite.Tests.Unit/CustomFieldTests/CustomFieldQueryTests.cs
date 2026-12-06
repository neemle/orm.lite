using System.Data.Common;
using System.Linq.Expressions;
using Neemle.JsonLite;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Neemle.OrmLite.Tests.Unit.Doubles;

namespace Neemle.OrmLite.Tests.Unit.CustomFieldTests;

/// <summary>
/// ORML-311 AC4 and AC6 on the rendered statements (Unit tier, provider doubles): Db.CustomField, Db.CustomFieldHas and
/// Db.CustomFieldContains in Where and in the order terms, the marker on either side with its operator mirrored, == null
/// and != null, the value only ever a bound parameter in its canonical text, the field name a checked literal, and every
/// refusal before any statement: a type outside the comparable list, a marker where it cannot be rendered, a bad name.
/// </summary>
public sealed class CustomFieldQueryTests
{
    private sealed class Item
    {
        public Guid Id { get; set; }

        public string Name { get; set; } = "";

        public CustomFields Fields { get; set; } = new();

        public Jsonb? Other { get; set; }
    }

    private sealed class Other
    {
        public Guid Id { get; set; }

        public CustomFields Fields { get; set; } = new();
    }

    static CustomFieldQueryTests()
    {
        OrmMeta.Register<Item>(EntityDescriptor.Of("Item", "unit_cq_items", true)
            .Property("Id", "id", ColumnType.Uuid, false, true)
            .Property("Name", "name", ColumnType.Text, false, false)
            .Property("Fields", "fields", ColumnType.Json, false, false)
            .Property("Other", "other", ColumnType.Json, true, false)
            .JsonColumn("Fields", CustomFields.Writer));
        OrmMeta.Register<Other>(EntityDescriptor.Of("Other", "unit_cq_others", true)
            .Property("Id", "id", ColumnType.Uuid, false, true)
            .Property("Fields", "fields", ColumnType.Json, false, false)
            .JsonColumn("Fields", CustomFields.Writer));
    }

    // PostgreSQL as it renders, with the JSON document taken away.
    private sealed class NoJsonProvider : ISqlProvider
    {
        public string Id => "nojson";

        public CapabilitySet Capabilities => PostgresProvider.Instance.Capabilities.With(Capability.JsonDocument, Support.None);

        public ISerializer CreateSerializer() => PostgresProvider.Instance.CreateSerializer();

        public Node Lower(Node tree) => PostgresProvider.Instance.Lower(tree);

        public Task StampActorAsync(DbConnection connection, DbActorValue actor, CancellationToken ct) => Task.CompletedTask;
    }

    public static TheoryData<string> Providers => new() { { "postgres" }, { "sqlite" } };

    private static ISqlProvider ProviderOf(string id) => id switch
    {
        "postgres" => PostgresProvider.Instance,
        "sqlite" => SqliteProvider.Instance,
        _ => new NoJsonProvider(),
    };

    private static Query<Item> Query(string provider, FakeDatabase? store = null) =>
        new(new OrmContext((store ?? new FakeDatabase()).Source(), ProviderOf(provider)), _ => new Item());

    private static Statement Select(string provider, Expression<Func<Item, bool>> where) =>
        Query(provider).Where(where).CompileSelect();

    private static string Quoted(Statement statement) => string.Join("|", statement.Parameters.Select(p => p.Value));

    private const string PgRead = "(CASE WHEN jsonb_typeof((\"fields\" -> 'age')) = 'number' THEN (\"fields\" -> 'age')::numeric END)";

    private const string LiteRead = "orm_json_field(\"fields\", 'age', 'number')";

    public static TheoryData<string, string> Operators() => new()
    {
        { "==", "=" }, { "!=", "<>" }, { "<", "<" }, { "<=", "<=" }, { ">", ">" }, { ">=", ">=" },
    };

    private static Expression<Func<Item, bool>> Compared(string op, bool markerLeft)
    {
        var d = Expression.Parameter(typeof(Item), "d");
        var marker = Expression.Call(
            typeof(Db).GetMethod(nameof(Db.CustomField))!.MakeGenericMethod(typeof(int)),
            Expression.Property(d, nameof(Item.Fields)), Expression.Constant("age"));
        var value = Expression.Constant(21);
        var type = op switch
        {
            "==" => ExpressionType.Equal, "!=" => ExpressionType.NotEqual, "<" => ExpressionType.LessThan,
            "<=" => ExpressionType.LessThanOrEqual, ">" => ExpressionType.GreaterThan, _ => ExpressionType.GreaterThanOrEqual,
        };
        return Expression.Lambda<Func<Item, bool>>(
            Expression.MakeBinary(type, markerLeft ? marker : value, markerLeft ? value : marker), d);
    }

    private static string Mirror(string op) => op switch { "<" => ">", "<=" => ">=", ">" => "<", ">=" => "<=", _ => op };

    [Theory(DisplayName = "ORML-311 AC1 AC6 the marker on the left renders `read op value`, on the right the operator is mirrored, the value one bound parameter; both providers")]
    [MemberData(nameof(Operators))]
    public void An_operator_with_the_marker_on_either_side(string op, string sql)
    {
        foreach (var markerLeft in new[] { true, false })
        {
            var sqlOp = markerLeft ? sql : sql switch { "<" => ">", "<=" => ">=", ">" => "<", ">=" => "<=", _ => sql };
            var postgres = Query("postgres").Where(Compared(op, markerLeft)).CompileSelect();
            var sqlite = Query("sqlite").Where(Compared(op, markerLeft)).CompileSelect();

            Assert.Equal($"SELECT * FROM \"unit_cq_items\" WHERE {PgRead} {sqlOp} @p0::numeric", postgres.Text);
            Assert.Equal($"SELECT * FROM \"unit_cq_items\" WHERE {LiteRead} {sqlOp} orm_json_number(@p0)", sqlite.Text);
            Assert.Equal("21", Quoted(postgres));
            Assert.Equal("21", Quoted(sqlite));
            Assert.Equal(Mirror(Mirror(op)), op);
        }
    }

    [Theory(DisplayName = "ORML-311 AC2 AC6 == null and != null are IS NULL and IS NOT NULL on the read, with no parameter")]
    [MemberData(nameof(Providers))]
    public void Null_tests_are_is_null(string provider)
    {
        var none = Select(provider, d => Db.CustomField<int?>(d.Fields, "age") == null);
        var some = Select(provider, d => null != Db.CustomField<int?>(d.Fields, "age"));
        var read = provider == "postgres" ? PgRead : LiteRead;

        Assert.Equal($"SELECT * FROM \"unit_cq_items\" WHERE {read} IS NULL", none.Text);
        Assert.Equal($"SELECT * FROM \"unit_cq_items\" WHERE {read} IS NOT NULL", some.Text);
        Assert.Empty(none.Parameters);
        Assert.Empty(some.Parameters);
    }

    [Theory(DisplayName = "ORML-311 AC1 AC6 a relational operator against a null value is refused, naming the marker, before any statement")]
    [MemberData(nameof(Providers))]
    public void A_relational_operator_against_null_is_refused(string provider)
    {
        string? none = null;
        var store = new FakeDatabase();

        var error = Assert.Throws<NotSupportedException>(() =>
            Query(provider, store).Where(d => string.CompareOrdinal(Db.CustomField<string>(d.Fields, "name"), none) < 0).CompileSelect());

        Assert.Contains("Db.CustomField", error.Message, StringComparison.Ordinal);
        Assert.Contains("relational", error.Message, StringComparison.Ordinal);
        Assert.Empty(store.Executed);
    }

    [Theory(DisplayName = "ORML-311 AC1 the value of each comparable type is bound as its canonical text: Guid in lower case, DateOnly, bool, a number in invariant text, a moment in UTC")]
    [MemberData(nameof(Providers))]
    public void Each_type_binds_its_canonical_text(string provider)
    {
        var id = Guid.Parse("0F8FAD5B-D9CB-469F-A165-70867728950E");
        var at = new DateTimeOffset(2026, 12, 3, 10, 30, 15, 250, TimeSpan.FromMinutes(330));
        var day = new DateOnly(2026, 2, 28);
        var statement = Select(provider, d =>
            Db.CustomField<string>(d.Fields, "a") == "it's"
            && Db.CustomField<Guid>(d.Fields, "b") == id
            && Db.CustomField<DateOnly>(d.Fields, "c") == day
            && Db.CustomField<bool>(d.Fields, "d") == false
            && Db.CustomField<long>(d.Fields, "e") == 9_000_000_000L
            && Db.CustomField<decimal>(d.Fields, "f") == 1.50m
            && Db.CustomField<double>(d.Fields, "g") == 0.1d
            && Db.CustomField<DateTimeOffset>(d.Fields, "h") == at);

        Assert.Equal(
            "it's|0f8fad5b-d9cb-469f-a165-70867728950e|2026-02-28|false|9000000000|1.50|0.1|2026-12-03T05:00:15.2500000+00:00",
            Quoted(statement));
        Assert.DoesNotContain("it's", statement.Text, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "ORML-311 AC1 a nullable T is the same read as T, and a captured value is read when the query is built")]
    [MemberData(nameof(Providers))]
    public void A_nullable_type_and_a_captured_value(string provider)
    {
        var limit = 5;
        var plain = Select(provider, d => Db.CustomField<int>(d.Fields, "age") > limit);
        limit = 7;
        var nullable = Select(provider, d => Db.CustomField<int?>(d.Fields, "age") > limit);

        Assert.Equal(plain.Text, nullable.Text);
        Assert.Equal("5", Quoted(plain));
        Assert.Equal("7", Quoted(nullable));
    }

    [Theory(DisplayName = "ORML-311 AC1 a range over a string, a Guid or a bool is written with the three-way compare against zero, on either side, and means the operator")]
    [MemberData(nameof(Providers))]
    public void A_range_through_a_three_way_compare(string provider)
    {
        var id = Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e");
        var read = provider == "postgres"
            ? "(CASE WHEN jsonb_typeof((\"fields\" -> 'k')) = 'string' THEN (\"fields\" ->> 'k') END COLLATE \"C\")"
            : "orm_json_field(\"fields\", 'k', 'text')";
        var text = provider == "postgres" ? "@p0" : "@p0";
        var cases = new (Expression<Func<Item, bool>> Where, string Op, string Value)[]
        {
            (d => string.CompareOrdinal(Db.CustomField<string>(d.Fields, "k"), "m") < 0, "<", "m"),
            (d => string.CompareOrdinal("m", Db.CustomField<string>(d.Fields, "k")) < 0, ">", "m"),
            (d => 0 >= string.CompareOrdinal(Db.CustomField<string>(d.Fields, "k"), "m"), "<=", "m"),
            (d => Db.CustomField<Guid>(d.Fields, "k").CompareTo(id) > 0, ">", id.ToString()),
            (d => id.CompareTo(Db.CustomField<Guid>(d.Fields, "k")) >= 0, "<=", id.ToString()),
            (d => Db.CustomField<Guid>(d.Fields, "k").CompareTo(id) != 0, "<>", id.ToString()),
        };

        foreach (var (where, op, value) in cases)
        {
            var statement = Select(provider, where);

            Assert.Equal($"SELECT * FROM \"unit_cq_items\" WHERE {read} {op} {text}", statement.Text);
            Assert.Equal(value, Quoted(statement));
        }
        var flag = Select(provider, d => Db.CustomField<bool>(d.Fields, "k").CompareTo(true) < 0);
        Assert.Equal("true", Quoted(flag));
        Assert.Contains(provider == "postgres" ? "< @p0::boolean" : "< orm_json_boolean(@p0)", flag.Text, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "ORML-311 AC1 Db.CustomField<bool> alone is a predicate as a bool column is")]
    [MemberData(nameof(Providers))]
    public void A_flag_alone_is_a_predicate(string provider)
    {
        var statement = Select(provider, d => Db.CustomField<bool>(d.Fields, "vip"));

        Assert.Equal("true", Quoted(statement));
        Assert.Contains(provider == "postgres" ? "= @p0::boolean" : "= orm_json_boolean(@p0)", statement.Text, StringComparison.Ordinal);

        var d = Expression.Parameter(typeof(Item), "d");
        var number = Expression.Call(
            typeof(Db).GetMethod(nameof(Db.CustomField))!.MakeGenericMethod(typeof(int)),
            Expression.Property(d, nameof(Item.Fields)), Expression.Constant("vip"));
        var asBool = Expression.Lambda<Func<Item, bool>>(
            Expression.Convert(Expression.Convert(number, typeof(object)), typeof(bool)), d);

        Assert.Contains("unless T is bool", Assert.Throws<NotSupportedException>(() => Query(provider).Where(asBool)).Message, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "ORML-311 AC1 OrderBy, OrderByDescending, ThenBy and ThenByDescending take the read as the key, NULLS LAST in both directions")]
    [MemberData(nameof(Providers))]
    public void The_order_keys(string provider)
    {
        var statement = Query(provider)
            .OrderBy(d => Db.CustomField<int>(d.Fields, "age"))
            .ThenByDescending(d => Db.CustomField<int?>(d.Fields, "age"))
            .ThenBy(d => d.Name)
            .CompileSelect();
        var down = Query(provider).OrderByDescending(d => Db.CustomField<int>(d.Fields, "age")).ThenBy(d => Db.CustomField<int>(d.Fields, "age"))
            .CompileSelect();
        var read = provider == "postgres" ? PgRead : LiteRead;

        Assert.Equal($"SELECT * FROM \"unit_cq_items\" ORDER BY {read} ASC NULLS LAST, {read} DESC NULLS LAST, \"name\" ASC NULLS LAST", statement.Text);
        Assert.Equal($"SELECT * FROM \"unit_cq_items\" ORDER BY {read} DESC NULLS LAST, {read} ASC NULLS LAST", down.Text);
        Assert.Empty(statement.Parameters);
    }

    [Theory(DisplayName = "ORML-311 AC3 CustomFieldHas is IS NOT NULL over the Present read and CustomFieldContains is the existing array test made total by COALESCE, the value a parameter")]
    [MemberData(nameof(Providers))]
    public void Has_and_contains(string provider)
    {
        var has = Select(provider, d => Db.CustomFieldHas(d.Fields, "age"));
        var contains = Select(provider, d => !Db.CustomFieldContains(d.Fields, "tags", "it's"));

        if (provider == "postgres")
        {
            Assert.Equal("SELECT * FROM \"unit_cq_items\" WHERE (CASE WHEN jsonb_typeof((\"fields\" -> 'age')) <> 'null' THEN true END) IS NOT NULL", has.Text);
            Assert.Equal("SELECT * FROM \"unit_cq_items\" WHERE NOT (COALESCE((jsonb_typeof((\"fields\" -> 'tags')) = 'array' AND jsonb_exists((\"fields\" -> 'tags'), @p0)), false))", contains.Text);
        }
        else
        {
            Assert.Equal("SELECT * FROM \"unit_cq_items\" WHERE orm_json_field(\"fields\", 'age', 'present') IS NOT NULL", has.Text);
            // ORML-353 (D2): SQLite writes the flag as 0.
            Assert.Equal(
                "SELECT * FROM \"unit_cq_items\" WHERE NOT (COALESCE(orm_json_array_has(\"fields\", 'tags', @p0), 0))",
                contains.Text);
        }
        Assert.Empty(has.Parameters);
        Assert.Equal("it's", Quoted(contains));
    }

    private const string Hostile = "x'; DROP TABLE unit_cq_items; --";

    [Theory(DisplayName = "ORML-311 AC6 a hostile value is a parameter and never SQL text, in every comparison and in Contains")]
    [MemberData(nameof(Providers))]
    public void A_hostile_value_is_only_a_parameter(string provider)
    {
        var hostile = " ' OR 1=1 -- ";
        var statements = new[]
        {
            Select(provider, d => Db.CustomField<string>(d.Fields, "a") == hostile),
            Select(provider, d => Db.CustomField<string>(d.Fields, "a") != hostile && Db.CustomFieldContains(d.Fields, "b", hostile)),
        };

        foreach (var statement in statements)
        {
            Assert.DoesNotContain("OR 1=1", statement.Text, StringComparison.Ordinal);
            Assert.DoesNotContain("--", statement.Text, StringComparison.Ordinal);
            Assert.Contains(hostile, statement.Parameters.Select(p => p.Value as string));
        }
    }

    [Theory(DisplayName = "ORML-311 AC4 AC6 a name outside the grammar is an ArgumentException before any statement, in every marker, in Where and in an order")]
    [MemberData(nameof(Providers))]
    public void A_bad_name_is_refused_everywhere(string provider)
    {
        var store = new FakeDatabase();
        foreach (var name in new[] { "", "1a", "a-b", "café", new string('a', 64), Hostile, "a\"b", "a\nb" })
        {
            var q = Query(provider, store);
            Assert.Throws<ArgumentException>(() => q.Where(d => Db.CustomField<int>(d.Fields, name) > 1));
            Assert.Throws<ArgumentException>(() => q.Where(d => Db.CustomFieldHas(d.Fields, name)));
            Assert.Throws<ArgumentException>(() => q.Where(d => Db.CustomFieldContains(d.Fields, name, "v")));
            Assert.Throws<ArgumentException>(() => q.OrderBy(d => Db.CustomField<int>(d.Fields, name)));
            Assert.Throws<ArgumentException>(() => q.ThenByDescending(d => Db.CustomField<string>(d.Fields, name)));
        }
        string? missing = null;
        Assert.Throws<ArgumentNullException>(() => Query(provider, store).Where(d => Db.CustomFieldHas(d.Fields, missing!)));
        Assert.Throws<ArgumentNullException>(() => Query(provider, store).OrderBy(d => Db.CustomField<int>(d.Fields, missing!)));
        Assert.Empty(store.Executed);
    }

    [Theory(DisplayName = "ORML-311 AC4 a name that failed leaves the query usable: the next marker renders and runs")]
    [MemberData(nameof(Providers))]
    public async Task A_refused_name_leaves_the_query_usable(string provider)
    {
        var store = new FakeDatabase().Answer(FakeDatabase.Rows([("id", Guid.NewGuid())]));
        var q = Query(provider, store);
        Assert.Throws<ArgumentException>(() => q.Where(d => Db.CustomField<int>(d.Fields, "bad name") > 1));

        var rows = await q.Where(d => Db.CustomField<int>(d.Fields, "age") > 1).ToListAsync();

        Assert.NotNull(rows);
        Assert.Single(store.Executed);
    }

    [Fact(DisplayName = "ORML-311 AC1 AC6 every name the grammar allows renders, upper case and 63 characters included, as one literal")]
    public void Every_legal_name_renders()
    {
        foreach (var name in new[] { "a", "_", "Colour", "UPPER_9", "_9", "A" + new string('z', 62) })
        {
            Assert.Contains($"'{name}'", Select("postgres", d => Db.CustomField<int>(d.Fields, name) > 1).Text, StringComparison.Ordinal);
            Assert.Contains($"'{name}'", Select("sqlite", d => Db.CustomFieldHas(d.Fields, name)).Text, StringComparison.Ordinal);
        }
    }

    public static TheoryData<string, string> NotComparable() => new()
    {
        { "postgres", "IReadOnlyList`1" }, { "sqlite", "IReadOnlyList`1" },
        { "postgres", "JsonLiteValue" }, { "sqlite", "JsonLiteValue" },
        { "postgres", "DateTime" }, { "sqlite", "DateTime" },
        { "postgres", "TimeSpan?" }, { "sqlite", "TimeSpan?" },
        { "postgres", "Int16" }, { "sqlite", "Int16" },
        { "postgres", "Object" }, { "sqlite", "Object" },
    };

    private static readonly Dictionary<string, Type> Types = new()
    {
        ["IReadOnlyList`1"] = typeof(IReadOnlyList<string>), ["JsonLiteValue"] = typeof(JsonLiteValue),
        ["DateTime"] = typeof(DateTime?), ["TimeSpan?"] = typeof(TimeSpan?), ["Int16"] = typeof(short?), ["Object"] = typeof(object),
    };

    [Theory(DisplayName = "ORML-311 AC4 a T outside the comparable set is a NotSupportedException naming the marker, the type and the comparable list, in Where and in an order, before any statement")]
    [MemberData(nameof(NotComparable))]
    public void A_type_outside_the_list_is_refused(string provider, string shown)
    {
        var type = Types[shown];
        var marker = typeof(Db).GetMethod(nameof(Db.CustomField))!.MakeGenericMethod(type);
        var d = Expression.Parameter(typeof(Item), "d");
        var call = Expression.Call(marker, Expression.Property(d, nameof(Item.Fields)), Expression.Constant("k"));
        var where = Expression.Lambda<Func<Item, bool>>(
            Expression.Equal(call, Expression.Constant(null, type)), d);
        var key = Expression.Lambda<Func<Item, object?>>(Expression.Convert(call, typeof(object)), d);
        var store = new FakeDatabase();

        var inWhere = Assert.Throws<NotSupportedException>(() => Query(provider, store).Where(where));
        var inOrder = Assert.Throws<NotSupportedException>(() => Query(provider, store).OrderBy(key));

        foreach (var error in new[] { inWhere, inOrder })
        {
            Assert.Contains("Db.CustomField<", error.Message, StringComparison.Ordinal);
            Assert.Contains("string, bool, int, long, decimal, double, Guid, DateOnly, DateTimeOffset", error.Message, StringComparison.Ordinal);
            Assert.Contains("Nothing was executed", error.Message, StringComparison.Ordinal);
        }
        Assert.Empty(store.Executed);
    }

    [Theory(DisplayName = "ORML-311 AC4 a marker against another marker, or against a column, is refused naming the marker")]
    [MemberData(nameof(Providers))]
    public void A_marker_needs_a_value_on_the_other_side(string provider)
    {
        var both = Assert.Throws<NotSupportedException>(() =>
            Select(provider, d => Db.CustomField<int>(d.Fields, "a") == Db.CustomField<int>(d.Fields, "b")));
        var column = Assert.Throws<NotSupportedException>(() =>
            Select(provider, d => Db.CustomField<string>(d.Fields, "a") == d.Name));
        var columnLeft = Assert.Throws<NotSupportedException>(() =>
            Select(provider, d => d.Name == Db.CustomField<string>(d.Fields, "a")));
        var zero = Assert.Throws<NotSupportedException>(() =>
            Select(provider, d => string.CompareOrdinal(Db.CustomField<string>(d.Fields, "a"), Db.CustomField<string>(d.Fields, "b")) < 0));

        Assert.Contains("another custom field", both.Message, StringComparison.Ordinal);
        Assert.Contains("a column", column.Message, StringComparison.Ordinal);
        Assert.Contains("a column", columnLeft.Message, StringComparison.Ordinal);
        Assert.Contains("another custom field", zero.Message, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "ORML-311 AC4 NaN and an infinity are an ArgumentException naming the marker, before any statement")]
    [MemberData(nameof(Providers))]
    public void A_double_that_is_not_a_number_is_refused(string provider)
    {
        var nan = double.NaN;
        var infinity = double.PositiveInfinity;

        Assert.Contains("NaN or an infinity", Assert.Throws<ArgumentException>(() => Select(provider, d => Db.CustomField<double>(d.Fields, "a") == nan)).Message, StringComparison.Ordinal);
        Assert.Throws<ArgumentException>(() => Select(provider, d => Db.CustomField<double>(d.Fields, "a") < infinity));
    }

    [Theory(DisplayName = "ORML-311 AC4 a marker on anything but a CustomFields property of the queried entity is refused naming the marker")]
    [MemberData(nameof(Providers))]
    public void A_marker_needs_a_custom_fields_property(string provider)
    {
        var bag = new CustomFields();

        Assert.Contains("a CustomFields property", Assert.Throws<NotSupportedException>(
            () => Select(provider, d => Db.CustomField<int>(bag, "a") > 1)).Message, StringComparison.Ordinal);
        Assert.Throws<NotSupportedException>(() => Select(provider, d => Db.CustomFieldHas(bag, "a")));
        Assert.Throws<NotSupportedException>(() => Query(provider).OrderBy(d => Db.CustomField<int>(bag, "a")));
    }

    [Theory(DisplayName = "ORML-311 AC4 CustomFieldContains refuses a null value, and a marker standing in an equality with a bool is refused by name")]
    [MemberData(nameof(Providers))]
    public void Contains_refuses_a_null_value(string provider)
    {
        string? none = null;

        Assert.Throws<ArgumentNullException>(() => Select(provider, d => Db.CustomFieldContains(d.Fields, "a", none!)));
        Assert.Contains("CustomFieldHas", Assert.Throws<NotSupportedException>(
            () => Select(provider, d => Db.CustomFieldHas(d.Fields, "a") == true)).Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "ORML-311 AC4 a provider with no JSON document refuses a marker by capability, before any statement, in Where and in an order")]
    public void No_json_provider_refuses_by_capability()
    {
        var store = new FakeDatabase();

        Assert.Throws<CapabilityNotSupportedException>(() => Query("nojson", store).Where(d => Db.CustomField<int>(d.Fields, "a") > 1));
        Assert.Throws<CapabilityNotSupportedException>(() => Query("nojson", store).Where(d => Db.CustomFieldHas(d.Fields, "a")));
        Assert.Throws<CapabilityNotSupportedException>(() => Query("nojson", store).Where(d => Db.CustomFieldContains(d.Fields, "a", "v")));
        Assert.Throws<CapabilityNotSupportedException>(() => Query("nojson", store).OrderBy(d => Db.CustomField<int>(d.Fields, "a")));
        Assert.Empty(store.Executed);
    }

    [Theory(DisplayName = "ORML-311 AC4 a marker where it cannot be rendered is refused naming the marker: in an Exists, a projection, an aggregate, a grouping, and as a bare value")]
    [MemberData(nameof(Providers))]
    public void A_marker_outside_where_and_order_is_refused(string provider)
    {
        var store = new FakeDatabase();
        var q = () => Query(provider, store);

        var exists = Assert.Throws<NotSupportedException>(
            () => q().Where(d => Db.Exists<Other>(o => Db.CustomField<int>(o.Fields, "a") > 1)));
        var correlated = Assert.Throws<NotSupportedException>(
            () => q().WhereExists<Other>((d, o) => o.Id == d.Id && Db.CustomFieldHas(o.Fields, "a")));
        var project = Assert.Throws<NotSupportedException>(
            () => q().CompileProject([d => Db.CustomField<int>(d.Fields, "a")]));
        var scalar = Assert.Throws<NotSupportedException>(
            () => q().CompileScalar(d => Db.CustomField<int>(d.Fields, "a")));
        var hasKey = Assert.Throws<NotSupportedException>(
            () => q().OrderBy(d => Db.CustomFieldHas(d.Fields, "a")));
        var container = Assert.Throws<NotSupportedException>(
            () => q().OrderBy(d => Db.CustomFieldContains(d.Fields, "a", "v")));
        var redact = Assert.Throws<NotSupportedException>(
            () => q().RedactWhen(d => d.Name, d => Db.CustomField<int>(d.Fields, "a") > 1));

        foreach (var error in new[] { exists, correlated, project, scalar, hasKey, container, redact })
        {
            Assert.Contains("Db.CustomField", error.Message, StringComparison.Ordinal);
            Assert.Contains("Nothing was executed", error.Message, StringComparison.Ordinal);
        }
        Assert.Empty(store.Executed);
    }

    [Theory(DisplayName = "ORML-311 AC4 a marker in a SET value or a filtered count is refused naming the marker")]
    [MemberData(nameof(Providers))]
    public void A_marker_in_a_set_or_a_count_filter_is_refused(string provider)
    {
        var q = () => Query(provider);

        Assert.Contains("Db.CustomField", Assert.Throws<NotSupportedException>(
            () => q().SetPredicate(d => d.Name, d => Db.CustomFieldHas(d.Fields, "a"))).Message, StringComparison.Ordinal);
        Assert.Contains("Db.CustomField", Assert.Throws<NotSupportedException>(
            () => q().AggregateCountWhere(d => Db.CustomFieldHas(d.Fields, "a"))).Message, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "ORML-311 AC4 a refusal runs before any statement: the query that holds one never reaches the driver")]
    [MemberData(nameof(Providers))]
    public async Task A_refusal_never_reaches_the_driver(string provider)
    {
        var store = new FakeDatabase();
        var q = Query(provider, store);

        await Assert.ThrowsAsync<NotSupportedException>(async () =>
        {
            await q.Where(d => Db.CustomField<DateTime?>(d.Fields, "a") == null).ToListAsync();
        });
        Assert.Empty(store.Executed);
    }

    [Fact(DisplayName = "ORML-311 the markers are query markers: executed directly they throw, and each requires the JSON document capability")]
    public void The_markers_are_markers()
    {
        var bag = new CustomFields();

        Assert.Contains("Db.CustomField is a query marker", Assert.Throws<InvalidOperationException>(() => Db.CustomField<int>(bag, "a")).Message, StringComparison.Ordinal);
        Assert.Contains("Db.CustomFieldHas", Assert.Throws<InvalidOperationException>(() => Db.CustomFieldHas(bag, "a")).Message, StringComparison.Ordinal);
        Assert.Contains("Db.CustomFieldContains", Assert.Throws<InvalidOperationException>(() => Db.CustomFieldContains(bag, "a", "v")).Message, StringComparison.Ordinal);
        foreach (var method in typeof(Db).GetMethods().Where(m => m.Name.StartsWith("CustomField", StringComparison.Ordinal)))
            Assert.Equal(Capability.JsonDocument, Assert.Single(method.GetCustomAttributes(typeof(RequiresCapabilityAttribute), false).Cast<RequiresCapabilityAttribute>()).Capability);
    }
}
