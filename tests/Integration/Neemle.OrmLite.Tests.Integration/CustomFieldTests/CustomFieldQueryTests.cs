using Markers = Neemle.OrmLite.Db;
using System.Globalization;
using System.Linq.Expressions;
using System.Text;
using Neemle.OrmLite.Generated;
using Neemle.OrmLite.Tests.Integration.Model;
using Neemle.OrmLite.Tests.Integration.WriteModel;

namespace Neemle.OrmLite.Tests.Integration.CustomFieldTests;

/// <summary>
/// ORML-311 AC1 to AC3 on a real engine, ONE suite for SQLite and PostgreSQL: Markers.CustomField, Markers.CustomFieldHas and
/// Markers.CustomFieldContains over a table seeded, per type, with the stored kinds of a custom field (the right kind, another
/// kind, JSON null, an absent key, a text that is no date, a number past the range of the type). The expected rows come from
/// an oracle in the test, not from either provider, so the two engines are held to the same answer: every comparable type
/// against every operator, the marker on either side, a literal and a captured value, and every ordering direction, with
/// NULLs last and no row raising an error.
/// </summary>
public abstract class CustomFieldQueryTests<TEngine>(TEngine engine) : EngineTests<TEngine>(engine) where TEngine : Engine
{
    private static readonly ExpressionType[] Operators =
    [
        ExpressionType.Equal, ExpressionType.NotEqual, ExpressionType.LessThan, ExpressionType.LessThanOrEqual,
        ExpressionType.GreaterThan, ExpressionType.GreaterThanOrEqual,
    ];

    private const string IdentLow = "7c9e6679-7425-40de-944b-e07fc1f90ae7";

    private sealed class Box<T>
    {
        public T? Value;
    }

    /// <summary>A stored value as the JSON text of the field (null: the key is absent) and what it reads as (null: SQL NULL).</summary>
    private sealed record Seed(string? Raw, object? Read);

    // The oracle: how two values of one read domain order. Text is UTF-8 byte order (PostgreSQL COLLATE "C", SQLite BINARY).
    private static int Compare(object a, object b) => a switch
    {
        double x => x.CompareTo((double)b),
        string s => Encoding.UTF8.GetBytes(s).AsSpan().SequenceCompareTo(Encoding.UTF8.GetBytes((string)b)),
        bool f => f.CompareTo((bool)b),
        DateTimeOffset t => t.UtcTicks.CompareTo(((DateTimeOffset)b).UtcTicks),
        _ => throw new InvalidOperationException("no order for " + a.GetType().Name),
    };

    private static bool Holds(ExpressionType op, int cmp) => op switch
    {
        ExpressionType.Equal => cmp == 0,
        ExpressionType.NotEqual => cmp != 0,
        ExpressionType.LessThan => cmp < 0,
        ExpressionType.LessThanOrEqual => cmp <= 0,
        ExpressionType.GreaterThan => cmp > 0,
        _ => cmp >= 0,
    };

    private static Seed S(string? raw, object? read = null) => new(raw, read);

    private static readonly Seed[] Others =
    [
        S("null"), S(null), S("[1]"), S("{\"v\":1}"),
    ];

    private static Seed[] With(params Seed[] kind) => [.. kind, .. Others];

    private static readonly Seed[] Numbers = With(
        S("5", 5d), S("-3", -3d), S("5.0", 5d), S("0", 0d), S("7.25", 7.25d), S("3000000000", 3e9),
        S("1e400", double.PositiveInfinity), S("123456789012345678901234", 1.2345678901234568e23),
        S("\"5\""), S("true"), S("\"\""), S("\"abc\""));

    private static readonly Seed[] Texts = With(
        S("\"apple\"", "apple"), S("\"Banana\"", "Banana"), S("\"apple pie\"", "apple pie"), S("\"\u00e9\"", "\u00e9"),
        S("\"Z\"", "Z"), S("\"\"", ""), S("\"\\ud83d\\ude00\"", "\U0001F600"), S("\"\\uff5e\"", "\uff5e"),
        S("\"it's\"", "it's"), S("5"), S("true"), S("1.5"));

    private static readonly Seed[] Guids = With(
        S("\"0f8fad5b-d9cb-469f-a165-70867728950e\"", "0f8fad5b-d9cb-469f-a165-70867728950e"),
        S("\"" + IdentLow + "\"", IdentLow),
        S("\"f47ac10b-58cc-4372-a567-0e02b2c3d479\"", "f47ac10b-58cc-4372-a567-0e02b2c3d479"),
        S("\"" + IdentLow.ToUpperInvariant() + "\"", IdentLow.ToUpperInvariant()),
        S("\"not-a-guid\"", "not-a-guid"), S("\"\"", ""), S("5"), S("true"));

    private static readonly Seed[] Dates = With(
        S("\"2026-01-31\"", "2026-01-31"), S("\"2025-12-31\"", "2025-12-31"), S("\"2026-02-28\"", "2026-02-28"),
        S("\"2026-13-45\"", "2026-13-45"), S("\"garbage\"", "garbage"), S("\"\"", ""), S("20260131"), S("false"));

    private static readonly Seed[] Flags = With(
        S("true", true), S("false", false), S("\"true\""), S("1"), S("0"), S("\"\""), S("\"false\""));

    private static Seed At(string text) => new("\"" + text + "\"", DateTimeOffset.Parse(text, CultureInfo.InvariantCulture));

    private static readonly Seed[] Instants = With(
        At("2026-01-02T03:04:05.0000000+02:00"), At("2026-01-02T01:04:05.0000000+00:00"), At("2026-01-02T01:04:05Z"),
        At("2026-01-02T01:04:05.1234567Z"), At("2025-12-31T23:59:59.9999999-05:30"), At("2027-06-30T12:00:00+14:00"),
        S("\"not a date\""), S("\"2026-01-02\""), S("\"2026-01-02T01:04:05\""), S("\"2026-13-45T00:00:00+00:00\""),
        S("\"2026-02-30T00:00:00Z\""), S("\"2026-01-02T24:00:00+00:00\""), S("\"2026-01-02T01:04:05+15:00\""),
        S("\"2026-01-02T01:04:05.Z\""), S("\" 2026-01-02T01:04:05Z\""), S("\"\""), S("5"), S("true"));

    private abstract class Kind(string name, Seed[] seeds)
    {
        public string Name => name;

        public Seed[] Seeds => seeds;

        public abstract IEnumerable<(string Label, Expression<Func<CustomDoc, bool>> Predicate, Func<object, bool> Expect)> Probes();

        public abstract Expression<Func<CustomDoc, object?>> Key();

        public abstract (Expression<Func<CustomDoc, bool>> IsNull, Expression<Func<CustomDoc, bool>> NotNull) Nulls();

        public override string ToString() => name;
    }

    private sealed class Kind<T>(string name, Seed[] seeds, T[] probes, Func<T, object> toRead) : Kind(name, seeds)
    {
        private static readonly bool Struct = typeof(T).IsValueType && Nullable.GetUnderlyingType(typeof(T)) is null;

        private static readonly bool HasOperators = typeof(T) != typeof(string) && typeof(T) != typeof(Guid) && typeof(T) != typeof(bool);

        private static readonly Type Underlying = Nullable.GetUnderlyingType(typeof(T)) ?? typeof(T);

        private static Expression Marker(ParameterExpression d, Type type) =>
            Expression.Call(
                typeof(Markers).GetMethod(nameof(Markers.CustomField))!.MakeGenericMethod(type),
                Expression.Property(d, nameof(CustomDoc.Fields)), Expression.Constant("v"));

        private static Expression Ranged(ExpressionType op, Expression marker, Expression value, bool markerLeft)
        {
            if (HasOperators)
                return Expression.MakeBinary(op, markerLeft ? marker : value, markerLeft ? value : marker);
            Expression three;
            if (typeof(T) == typeof(string))
                three = Expression.Call(
                    typeof(string).GetMethod(nameof(string.CompareOrdinal), [typeof(string), typeof(string)])!,
                    markerLeft ? marker : value, markerLeft ? value : marker);
            else
            {
                var compare = Underlying.GetMethod("CompareTo", [Underlying])!;
                three = markerLeft ? Expression.Call(marker, compare, value) : Expression.Call(value, compare, marker);
            }
            return Expression.MakeBinary(op, three, Expression.Constant(0));
        }

        public override IEnumerable<(string, Expression<Func<CustomDoc, bool>>, Func<object, bool>)> Probes()
        {
            foreach (var probe in probes)
            foreach (var op in Operators)
            foreach (var markerLeft in new[] { true, false })
            foreach (var captured in new[] { false, true })
            {
                var d = Expression.Parameter(typeof(CustomDoc), "d");
                Expression value = captured
                    ? Expression.Field(Expression.Constant(new Box<T> { Value = probe }), nameof(Box<T>.Value))
                    : Expression.Constant(probe, typeof(T));
                var marker = Marker(d, typeof(T));
                var body = op is ExpressionType.Equal or ExpressionType.NotEqual
                    ? Expression.MakeBinary(op, markerLeft ? marker : value, markerLeft ? value : marker)
                    : Ranged(op, marker, value, markerLeft);
                var expected = toRead(probe);
                var side = markerLeft ? "field " + op + " " : op + " field, probe ";
                yield return (
                    side + probe + (captured ? " (captured)" : ""),
                    Expression.Lambda<Func<CustomDoc, bool>>(body, d),
                    read => Holds(markerLeft ? op : Mirror(op), Compare(read, expected)));
            }
        }

        private static ExpressionType Mirror(ExpressionType op) => op switch
        {
            ExpressionType.LessThan => ExpressionType.GreaterThan,
            ExpressionType.LessThanOrEqual => ExpressionType.GreaterThanOrEqual,
            ExpressionType.GreaterThan => ExpressionType.LessThan,
            ExpressionType.GreaterThanOrEqual => ExpressionType.LessThanOrEqual,
            _ => op,
        };

        public override Expression<Func<CustomDoc, object?>> Key()
        {
            var d = Expression.Parameter(typeof(CustomDoc), "d");
            return Expression.Lambda<Func<CustomDoc, object?>>(Expression.Convert(Marker(d, typeof(T)), typeof(object)), d);
        }

        public override (Expression<Func<CustomDoc, bool>>, Expression<Func<CustomDoc, bool>>) Nulls()
        {
            var d = Expression.Parameter(typeof(CustomDoc), "d");
            var type = Struct ? typeof(Nullable<>).MakeGenericType(typeof(T)) : typeof(T);
            var marker = Marker(d, type);
            var none = Expression.Constant(null, type);
            return (
                Expression.Lambda<Func<CustomDoc, bool>>(Expression.Equal(marker, none), d),
                Expression.Lambda<Func<CustomDoc, bool>>(Expression.NotEqual(marker, none), d));
        }
    }

    private static readonly Kind[] Kinds =
    [
        new Kind<int>("int", Numbers, [5, 0, -3], v => (double)v),
        new Kind<int?>("int?", Numbers, [5, 0], v => (double)v!.Value),
        new Kind<long>("long", Numbers, [5L, 3_000_000_000L], v => (double)v),
        new Kind<decimal>("decimal", Numbers, [5m, 7.25m], v => (double)v),
        new Kind<double>("double", Numbers, [5d, 7.25d, 1e300], v => v),
        new Kind<string>("string", Texts, ["apple", "B", "\u00e9", "", "\uff5e", "' OR 1=1 --", "x\" OR \"a\"=\"a"], v => v),
        new Kind<Guid>("Guid", Guids, [Guid.Parse(IdentLow), Guid.Empty], v => v.ToString("D", CultureInfo.InvariantCulture)),
        new Kind<DateOnly>("DateOnly", Dates, [new DateOnly(2026, 1, 31), new DateOnly(2025, 12, 31)], v => v.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
        new Kind<bool>("bool", Flags, [true, false], v => v),
        new Kind<DateTimeOffset>(
            "DateTimeOffset", Instants,
            [
                new DateTimeOffset(2026, 1, 2, 1, 4, 5, TimeSpan.Zero),
                new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.FromHours(2)),
                new DateTimeOffset(2025, 12, 31, 23, 59, 59, TimeSpan.FromMinutes(-330)).AddTicks(9999999),
            ],
            v => v),
        new Kind<DateTimeOffset?>("DateTimeOffset?", Instants, [new DateTimeOffset(2026, 1, 2, 1, 4, 5, TimeSpan.Zero)], v => v!.Value),
    ];

    public static TheoryData<string> KindNames() => new(Kinds.Select(k => k.Name));

    private static Kind KindOf(string name) => Kinds.Single(k => k.Name == name);

    private async Task<string> SeedAsync(Seed[] seeds, string field = "v")
    {
        var db = Db;
        var label = "q" + Guid.NewGuid().ToString("N");
        for (var i = 0; i < seeds.Length; i++)
        {
            var json = seeds[i].Raw is null
                ? "{\"i\":" + i + "}"
                : "{\"i\":" + i + ",\"" + field + "\":" + seeds[i].Raw + "}";
            await Engine.ScalarAsync(
                "INSERT INTO it_custom_docs (id, name, fields) VALUES ('" + Guid.NewGuid() + "', '" + label + "', '"
                + json.Replace("'", "''") + "')");
        }
        _ = db;
        return label;
    }

    private static Query<CustomDoc> Rows(OrmContext db, string label) => CustomDocOrm.Query(db).Where(d => d.Name == label);

    private static List<int> Ids(IEnumerable<CustomDoc> rows) => rows.Select(r => r.Fields.Get<int>("i")).ToList();

    [SkippableTheory(DisplayName = "AC1 every comparable type works in Where with each operator, the marker on either side, a literal or a captured value: the rows of the oracle, on this engine")]
    [MemberData(nameof(KindNames))]
    public async Task A_comparison_selects_the_rows_of_the_oracle(string kindName)
    {
        var kind = KindOf(kindName);
        var label = await SeedAsync(kind.Seeds);
        var count = 0;

        foreach (var (what, predicate, expect) in kind.Probes())
        {
            var expected = Enumerable.Range(0, kind.Seeds.Length)
                .Where(i => kind.Seeds[i].Read is { } read && expect(read)).ToList();

            var found = Ids(await Rows(Db, label).Where(predicate).ToListAsync());

            Assert.True(
                expected.Order().SequenceEqual(found.Order()),
                $"{kindName} {what}: expected [{string.Join(",", expected)}] found [{string.Join(",", found)}]");
            count++;
        }

        Assert.True(count > 0);
    }

    [SkippableTheory(DisplayName = "AC1 OrderBy and ThenBy on a custom field, both directions: the order of the oracle with NULLs last, on this engine")]
    [MemberData(nameof(KindNames))]
    public async Task An_order_is_the_order_of_the_oracle_with_nulls_last(string kindName)
    {
        var kind = KindOf(kindName);
        var label = await SeedAsync(kind.Seeds);
        var key = kind.Key();

        foreach (var (descending, thenDescending) in new[] { (false, false), (false, true), (true, false), (true, true) })
        {
            var expected = Enumerable.Range(0, kind.Seeds.Length).ToList();
            expected.Sort((a, b) =>
            {
                var x = kind.Seeds[a].Read;
                var y = kind.Seeds[b].Read;
                if (x is null != y is null) return x is null ? 1 : -1;
                var byValue = x is null ? 0 : Compare(x, y!) * (descending ? -1 : 1);
                return byValue != 0 ? byValue : a.CompareTo(b) * (thenDescending ? -1 : 1);
            });

            var query = Rows(Db, label);
            query = descending ? query.OrderByDescending(key) : query.OrderBy(key);
            query = thenDescending
                ? query.ThenByDescending(d => Markers.CustomField<int>(d.Fields, "i"))
                : query.ThenBy(d => Markers.CustomField<int>(d.Fields, "i"));
            var found = Ids(await query.ToListAsync());

            Assert.True(
                expected.SequenceEqual(found),
                $"{kindName} desc={descending} then-desc={thenDescending}: expected [{string.Join(",", expected)}] found [{string.Join(",", found)}]");
        }
    }

    [SkippableTheory(DisplayName = "AC2 an absent key, a JSON null and a value of another JSON kind are NULL: == null and != null match as SQL NULL does, and nothing raises")]
    [MemberData(nameof(KindNames))]
    public async Task Absent_null_and_another_kind_are_sql_null(string kindName)
    {
        var kind = KindOf(kindName);
        var label = await SeedAsync(kind.Seeds);
        var (isNull, notNull) = kind.Nulls();

        var nulls = Ids(await Rows(Db, label).Where(isNull).ToListAsync());
        var present = Ids(await Rows(Db, label).Where(notNull).ToListAsync());

        var expected = Enumerable.Range(0, kind.Seeds.Length).Where(i => kind.Seeds[i].Read is null).ToList();
        Assert.Equal(expected, nulls.Order());
        Assert.Equal(Enumerable.Range(0, kind.Seeds.Length).Except(expected), present.Order());
        Assert.NotEmpty(expected);
    }

    [SkippableFact(DisplayName = "AC1 the longest field name and an upper-case one are the same literal in the query on both engines")]
    public async Task The_longest_and_an_upper_case_name_work()
    {
        var longest = "Q" + new string('x', 62);
        var label = await SeedAsync(Numbers, longest);

        var found = Ids(await Rows(Db, label)
            .Where(d => Markers.CustomField<int>(d.Fields, longest) >= 5).OrderBy(d => Markers.CustomField<int>(d.Fields, "i")).ToListAsync());

        Assert.Equal(
            Enumerable.Range(0, Numbers.Length).Where(i => Numbers[i].Read is double v && v >= 5), found);
        Assert.Equal(63, longest.Length);
    }

    private static readonly Seed[] Presence = With(
        S("0", 0d), S("false"), S("\"\""), S("[]"), S("{}"), S("\"x\""), S("[\"a\"]"));

    [SkippableFact(DisplayName = "AC3 CustomFieldHas is true for a field that is present and not JSON null, whatever its kind, and false otherwise, also under NOT")]
    public async Task Has_is_present_and_not_null()
    {
        var label = await SeedAsync(Presence);
        var present = Enumerable.Range(0, Presence.Length).Where(i => Presence[i].Raw is not (null or "null")).ToList();

        var has = Ids(await Rows(Db, label).Where(d => Markers.CustomFieldHas(d.Fields, "v")).ToListAsync());
        var hasNot = Ids(await Rows(Db, label).Where(d => !Markers.CustomFieldHas(d.Fields, "v")).ToListAsync());

        Assert.Equal(present, has.Order());
        Assert.Equal(Enumerable.Range(0, Presence.Length).Except(present), hasNot.Order());
    }

    private static readonly Seed[] Lists = With(
        S("[\"a\",\"b\"]"), S("[]"), S("[\"a\"]"), S("\"a\""), S("[\"A\"]"), S("[1,\"a\"]"), S("[\"ab\"]"), S("{\"a\":1}"),
        S("[[\"a\"]]"), S("true"), S("[\"it's\"]"));

    [SkippableFact(DisplayName = "AC3 CustomFieldContains is true only for a list holding the string, false for a non-list, a JSON null and an absent field, also under NOT")]
    public async Task Contains_is_total()
    {
        var label = await SeedAsync(Lists);
        var holding = Enumerable.Range(0, Lists.Length)
            .Where(i => Lists[i].Raw is "[\"a\",\"b\"]" or "[\"a\"]" or "[1,\"a\"]").ToList();

        var found = Ids(await Rows(Db, label).Where(d => Markers.CustomFieldContains(d.Fields, "v", "a")).ToListAsync());
        var notFound = Ids(await Rows(Db, label).Where(d => !Markers.CustomFieldContains(d.Fields, "v", "a")).ToListAsync());
        var quoted = Ids(await Rows(Db, label).Where(d => Markers.CustomFieldContains(d.Fields, "v", "it's")).ToListAsync());

        Assert.Equal(holding, found.Order());
        Assert.Equal(Enumerable.Range(0, Lists.Length).Except(holding), notFound.Order());
        Assert.Equal([Array.FindIndex(Lists, s => s.Raw == "[\"it's\"]")], quoted);
    }
}

public sealed class SqliteCustomFieldQueryTests(SqliteEngine engine) : CustomFieldQueryTests<SqliteEngine>(engine);

public sealed class PostgresCustomFieldQueryTests(PostgresEngine engine) : CustomFieldQueryTests<PostgresEngine>(engine);
