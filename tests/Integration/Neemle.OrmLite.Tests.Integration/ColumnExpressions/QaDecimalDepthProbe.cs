using System.Globalization;
using System.Numerics;
using System.Text;
using Microsoft.Data.Sqlite;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Npgsql;
using Xunit.Abstractions;

namespace Neemle.OrmLite.Tests.Integration.ColumnExpressions;

// QA probe for ORML-280 F-16 (not part of the product): every term of coalesce layers to depth 4 around JSON number reads,
// against decimal literals, in five predicate forms, on a real engine, judged by an independent exact-number oracle.
public sealed class QaDecimalDepthProbe(ITestOutputHelper output)
{
    private readonly record struct Num(BigInteger Mantissa, int Exponent)
    {
        public static Num Parse(string text)
        {
            var s = text.Trim().Replace("_", "", StringComparison.Ordinal);
            if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) return new Num(BigInteger.Parse("0" + s[2..], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture), 0);
            var exponent = 0;
            var e = s.IndexOfAny(['e', 'E']);
            if (e >= 0)
            {
                exponent = int.Parse(s[(e + 1)..], CultureInfo.InvariantCulture);
                s = s[..e];
            }
            var point = s.IndexOf('.', StringComparison.Ordinal);
            if (point >= 0)
            {
                exponent -= s.Length - point - 1;
                s = s.Remove(point, 1);
            }
            return new Num(BigInteger.Parse(s, CultureInfo.InvariantCulture), exponent);
        }

        public int CompareTo(Num other)
        {
            var low = Math.Min(Exponent, other.Exponent);
            var a = Mantissa * BigInteger.Pow(10, Exponent - low);
            var b = other.Mantissa * BigInteger.Pow(10, other.Exponent - low);
            return a.CompareTo(b);
        }
    }

    // json fragment of the member, and the number PostgreSQL reads it as (null: no number)
    private static readonly (string Json, string? Number)[] Members =
    [
        ("9007199254740993", "9007199254740993"),
        ("9007199254740992", "9007199254740992"),
        ("-9007199254740993", "-9007199254740993"),
        ("12345678901234567890", "12345678901234567890"),
        ("79228162514264337593543950335", "79228162514264337593543950335"),
        ("5.00000000000000000000000000000000001", "5.00000000000000000000000000000000001"),
        ("123456789012345678901234567890.5", "123456789012345678901234567890.5"),
        ("1e3", "1000"),
        ("\"x\"", null),
        ("\" 12 \"", "12"),
        ("\"0x10\"", "16"),
        ("\"1_000\"", "1000"),
        ("5", "5"),
        ("0.00001", "0.00001"),
        ("true", null),
        ("null", null),
        ("[1]", null),
        ("-0.00000000000000000000000000001", "-0.00000000000000000000000000001"),
        ("7", "7"),
        ("0", "0"),
    ];

    private static readonly decimal[] Literals =
    [
        9007199254740993m, 9007199254740992m, -9007199254740993m, 12345678901234567890m, decimal.MaxValue,
        5m, 1000m, 16m, 12m, 0m, 7m, 0.00001m, -0.0000000000000000000000000001m,
    ];

    private sealed record Row(long Id, Num? N, Num? M);

    private sealed class Probe : Migration
    {
        public override void Up(MigrationBuilder b)
        {
            var rows = new List<object?[]>();
            for (var i = 0; i < Members.Length; i++)
            {
                var m = Members[(i * 7 + 3) % Members.Length];
                rows.Add([(long)i + 1, "{\"n\": " + Members[i].Json + ", \"m\": " + m.Json + "}"]);
            }
            rows.Add([(long)Members.Length + 1, "{\"m\": " + Members[0].Json + "}"]);
            rows.Add([(long)Members.Length + 2, "{\"n\": " + Members[1].Json + "}"]);
            rows.Add([(long)Members.Length + 3, null]);
            b.CreateTable("qa_depth", t => t.Column("id", ColumnType.Int64, false, true).JsonbColumn("doc"))
                .InsertData("qa_depth", ["id", "doc"], [.. rows]);
        }
    }

    private static readonly MigrationContribution Table = MigrationContribution.For<Probe>("0001_qa_depth", Reversibility.Reversible, overridesDown: false);

    private static List<Row> Oracle()
    {
        var rows = new List<Row>();
        for (var i = 0; i < Members.Length; i++)
        {
            var m = Members[(i * 7 + 3) % Members.Length];
            rows.Add(new Row(i + 1, Members[i].Number is { } n ? Num.Parse(n) : null, m.Number is { } mm ? Num.Parse(mm) : null));
        }
        rows.Add(new Row(Members.Length + 1, null, Num.Parse(Members[0].Number!)));
        rows.Add(new Row(Members.Length + 2, Num.Parse(Members[1].Number!), null));
        rows.Add(new Row(Members.Length + 3, null, null));
        return rows;
    }

    private static ColumnValue Read(string key) => ColumnValue.JsonKeyValue("doc", new JsonKey(key), JsonValueOrder.Number);

    private sealed record Term(ColumnValue Value, Func<Row, Num?> Eval, string Name);

    private static IEnumerable<Term> Terms()
    {
        var level = new List<Term> { new(Read("n"), r => r.N, "n") };
        foreach (var t in level) yield return t;
        for (var depth = 1; depth <= 4; depth++)
        {
            var next = new List<Term>();
            foreach (var t in level)
            {
                var inner = t;
                next.Add(new Term(ColumnValue.Coalesce(inner.Value, ColumnValue.Integer(0)), r => inner.Eval(r) ?? Num.Parse("0"), "ci(" + inner.Name + ")"));
                next.Add(new Term(ColumnValue.Coalesce(inner.Value, ColumnValue.Decimal(7m)), r => inner.Eval(r) ?? Num.Parse("7"), "cd(" + inner.Name + ")"));
                next.Add(new Term(ColumnValue.Coalesce(inner.Value, Read("m")), r => inner.Eval(r) ?? r.M, "cj(" + inner.Name + ")"));
                next.Add(new Term(ColumnValue.Coalesce(Read("m"), inner.Value), r => r.M ?? inner.Eval(r), "cf(" + inner.Name + ")"));
            }
            foreach (var t in next) yield return t;
            level = next;
        }
    }

    private static Num Lit(decimal value) => Num.Parse(value.ToString(CultureInfo.InvariantCulture));

    private async Task<bool> RunAsync(OrmContext db, string engine)
    {
        await MigrationRunner.RunAsync(db.DataSource, db.Provider, [Table]);
        var oracle = Oracle();
        var failures = new StringBuilder();
        var failureCount = 0;
        var queries = 0;
        var perDepth = new Dictionary<int, int>();

        async Task Check(string form, string name, ColumnPredicate predicate, Func<Row, bool> expect)
        {
            queries++;
            var select = new Select(
                [new ColumnRef("id")],
                new TableRef("qa_depth"),
                new Where(NodeList.Of([predicate.ToNode()])),
                new OrderBy([new OrderTerm(new ColumnRef("id"), false)]));
            var actual = (await db.RowsAsync(select, r => r.GetInt64(0))).ToArray();
            var expected = oracle.Where(expect).Select(r => r.Id).ToArray();
            if (actual.SequenceEqual(expected)) return;
            failureCount++;
            var depth = name.Count(c => c == '(');
            perDepth[depth] = perDepth.GetValueOrDefault(depth) + 1;
            if (failureCount <= 60)
                failures.AppendLine($"{engine} {form} {name}: expected [{string.Join(",", expected)}] actual [{string.Join(",", actual)}]");
        }

        foreach (var term in Terms())
        {
            for (var l = 0; l < Literals.Length; l++)
            {
                var lit = Literals[l];
                var other = Literals[(l + 1) % Literals.Length];
                var literal = ColumnValue.Decimal(lit);
                var n = Lit(lit);
                var o = Lit(other);
                await Check($"eq {lit}", term.Name, ColumnPredicate.Equal(term.Value, literal), r => term.Eval(r) is { } v && v.CompareTo(n) == 0);
                await Check($"lit<term {lit}", term.Name, ColumnPredicate.Less(literal, term.Value), r => term.Eval(r) is { } v && n.CompareTo(v) < 0);
                await Check($"term>lit {lit}", term.Name, ColumnPredicate.Greater(term.Value, literal), r => term.Eval(r) is { } v && v.CompareTo(n) > 0);
                await Check($"in(term,{lit},{other})", term.Name, ColumnPredicate.In(term.Value, literal, ColumnValue.Decimal(other)), r => term.Eval(r) is { } v && (v.CompareTo(n) == 0 || v.CompareTo(o) == 0));
                await Check($"in({lit},term,3)", term.Name, ColumnPredicate.In(literal, term.Value, ColumnValue.Integer(3)), r => term.Eval(r) is { } v && v.CompareTo(n) == 0);
            }
        }

        output.WriteLine($"QAPROBE {engine}: {queries} predicates, {failureCount} disagreements with the exact oracle; by depth: {string.Join(", ", perDepth.OrderBy(p => p.Key).Select(p => p.Key + "=" + p.Value))}");
        if (failureCount > 0) output.WriteLine(failures.ToString());
        return failureCount == 0;
    }

    [Fact(DisplayName = "QA ORML-280 F-16 probe SQLite")]
    public async Task Sqlite()
    {
        SqliteProviderFactory.Register();
        using var files = new SqliteFiles();
        await using var db = await OrmLite.OpenAsync(new OrmLiteOptions { Provider = "sqlite", Path = files.Path("qa.db") });
        Assert.True(await RunAsync(db, "sqlite"), "disagreements on sqlite, see the output of this test");
    }

    [SkippableFact(DisplayName = "QA ORML-280 F-16 probe PostgreSQL")]
    public async Task Postgres()
    {
        PostgresProviderFactory.Register();
        var server = PostgresServer.Require();
        var database = await server.CreateDatabaseAsync();
        await using (server)
        await using (var db = await OrmLite.OpenAsync(new OrmLiteOptions { Provider = "postgres", ConnectionString = database, Pooling = false }))
            Assert.True(await RunAsync(db, "postgres"), "disagreements on postgres, see the output of this test");
        NpgsqlConnection.ClearAllPools();
    }
}
