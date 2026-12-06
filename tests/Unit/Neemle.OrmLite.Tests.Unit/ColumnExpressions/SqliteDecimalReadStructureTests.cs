using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.ColumnExpressions;

// ORML-280 F-16 on the Unit tier, structurally: under ANY node that carries a decimal literal (a comparison, a list, or a
// function with a decimal among its arguments) every JSON member read in Number order that SQLite writes below it is the
// exact text of the number, at any depth through any of the functions; and where no decimal is carried the read is the
// double it has always been. The shapes are every combination of the function set to depth 4, with the decimal literal on
// every side and at every place a comparison can hold one.
public sealed class SqliteDecimalReadStructureTests
{
    private const string Double = "orm_json_number(";
    private const string Exact = "orm_json_number_text(";

    // One layer around a term: a function of it, with the other arguments of coalesce that the layer carries.
    private enum Layer
    {
        Lower,
        Length,
        CoalesceInteger,
        CoalesceDecimal,
        CoalesceJson,
        CoalesceJsonFirst,
    }

    private static readonly Layer[] Layers = Enum.GetValues<Layer>();

    private static ColumnValue Read(string key = "n") => ColumnValue.JsonKeyValue("doc", new JsonKey(key), JsonValueOrder.Number);

    private static ColumnValue Wrap(Layer layer, ColumnValue inner) => layer switch
    {
        Layer.Lower => ColumnValue.Lower(inner),
        Layer.Length => ColumnValue.Length(inner),
        Layer.CoalesceInteger => ColumnValue.Coalesce(inner, ColumnValue.Integer(0)),
        Layer.CoalesceDecimal => ColumnValue.Coalesce(inner, ColumnValue.Decimal(0m)),
        Layer.CoalesceJson => ColumnValue.Coalesce(inner, Read("m")),
        _ => ColumnValue.Coalesce(Read("m"), inner),
    };

    // Whether the layer puts a decimal literal into the term.
    private static bool Adds(Layer layer) => layer == Layer.CoalesceDecimal;

    private static IEnumerable<(ColumnValue Term, bool Carries, int Reads)> Terms()
    {
        var level = new List<(ColumnValue Term, bool Carries, int Reads)> { (Read(), false, 1) };
        foreach (var item in level) yield return item;
        for (var depth = 1; depth <= 4; depth++)
        {
            var next = new List<(ColumnValue Term, bool Carries, int Reads)>();
            foreach (var (term, carries, reads) in level)
                foreach (var layer in Layers)
                    next.Add((Wrap(layer, term), carries || Adds(layer), reads + (layer is Layer.CoalesceJson or Layer.CoalesceJsonFirst ? 1 : 0)));
            foreach (var item in next) yield return item;
            level = next;
        }
    }

    // Each shape with how many JSON reads must be written exactly and how many as the double read: a read is exact when a node
    // that carries a decimal literal stands above it (the comparison, the list or a function), and only then.
    private static IEnumerable<(string Form, ColumnPredicate Predicate, int Exact, int Double)> Predicates()
    {
        var literal = ColumnValue.Decimal(9007199254740993m);
        var whole = ColumnValue.Integer(5);
        foreach (var (term, carries, reads) in Terms())
        {
            yield return ("term against a decimal", ColumnPredicate.Equal(term, literal), reads, 0);
            yield return ("a decimal against the term", ColumnPredicate.Less(literal, term), reads, 0);
            yield return ("term against an integer", ColumnPredicate.Greater(term, whole), carries ? reads : 0, carries ? 0 : reads);
            yield return ("an integer against the term", ColumnPredicate.GreaterOrEqual(whole, term), carries ? reads : 0, carries ? 0 : reads);
            yield return ("term in decimals", ColumnPredicate.In(term, literal, ColumnValue.Decimal(1m)), reads, 0);
            yield return ("term in integers", ColumnPredicate.In(term, whole, ColumnValue.Integer(7)), carries ? reads : 0, carries ? 0 : reads);
            yield return ("a decimal in terms", ColumnPredicate.In(literal, term, whole), reads, 0);
            yield return ("an integer in terms", ColumnPredicate.In(whole, term, ColumnValue.Integer(2)), carries ? reads : 0, carries ? 0 : reads);
            yield return ("term is null", ColumnPredicate.IsNull(term), carries ? reads : 0, carries ? 0 : reads);
            // The second operand of the and is no comparison with a decimal: its reads follow the term alone.
            yield return (
                "not and or",
                ColumnPredicate.Not(ColumnPredicate.And(ColumnPredicate.Equal(term, literal), ColumnPredicate.IsNull(term))),
                carries ? 2 * reads : reads,
                carries ? 0 : reads);
        }
    }

    private static int Count(string text, string part)
    {
        var count = 0;
        for (var at = text.IndexOf(part, StringComparison.Ordinal); at >= 0; at = text.IndexOf(part, at + part.Length, StringComparison.Ordinal)) count++;
        return count;
    }

    [Fact(DisplayName = "ORML-280 F-16 under a node that carries a decimal literal every JSON number read, at any depth through any function, is the exact member text on SQLite; elsewhere it is the double read")]
    public void Every_read_below_a_decimal_is_exact()
    {
        var shapes = 0;
        foreach (var (form, predicate, exact, plain) in Predicates())
        {
            var text = SqliteProvider.Instance.CreateSerializer().Fragment(predicate.ToNode());
            var where = form + ": " + text;
            shapes++;

            Assert.True(Count(text, Exact) == exact, "reads written exactly, expected " + exact + ": " + where);
            Assert.True(Count(text, Double) == plain, "reads written as the double read, expected " + plain + ": " + where);
        }

        Assert.True(shapes > 5000, "the combinations were generated: " + shapes);
    }

    [Fact(DisplayName = "ORML-280 F-16 PostgreSQL writes the same read whether or not a decimal is carried")]
    public void PostgreSQL_does_not_change()
    {
        foreach (var (_, predicate, exact, plain) in Predicates().Take(400))
        {
            var text = PostgresProvider.Instance.CreateSerializer().Fragment(predicate.ToNode());
            Assert.DoesNotContain("orm_json", text, StringComparison.Ordinal);
            Assert.True(Count(text, "pg_input_is_valid(") >= exact + plain);
        }
    }

    [Fact(DisplayName = "ORML-280 F-16 the exact read does not leak out of the node that carries the decimal: the next comparison, and the next statement, read the double again")]
    public void The_context_does_not_leak()
    {
        var decimalRead = ColumnPredicate.Equal(Read(), ColumnValue.Decimal(1m));
        var plainRead = ColumnPredicate.Greater(Read("m"), ColumnValue.Integer(1));
        var coalesced = ColumnPredicate.IsNull(ColumnValue.Coalesce(Read("k"), ColumnValue.Decimal(1m)));

        var oneTree = SqliteProvider.Instance.CreateSerializer().Fragment(ColumnPredicate.And(decimalRead, plainRead, coalesced, plainRead).ToNode());

        Assert.Equal(2, Count(oneTree, Exact));
        Assert.Equal(2, Count(oneTree, Double));
        Assert.True(oneTree.IndexOf(Double, StringComparison.Ordinal) > oneTree.IndexOf(Exact, StringComparison.Ordinal));
        Assert.Equal(1, Count(SqliteProvider.Instance.CreateSerializer().Fragment(plainRead.ToNode()), Double));
        Assert.DoesNotContain(Exact, SqliteProvider.Instance.CreateSerializer().Fragment(plainRead.ToNode()), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "ORML-513 F-20 an In list that carries a decimal does not leak the exact read onward")]
    public void An_in_list_does_not_leak()
    {
        var plainRead = ColumnPredicate.Greater(Read("b"), ColumnValue.Integer(1));
        var shapes = new[]
        {
            ColumnPredicate.And(
                ColumnPredicate.In(Read("a"), ColumnValue.Decimal(1m), ColumnValue.Decimal(2m)),
                plainRead),
            ColumnPredicate.And(
                ColumnPredicate.In(
                    ColumnValue.Coalesce(Read("a"), ColumnValue.Decimal(0m)),
                    ColumnValue.Integer(1),
                    ColumnValue.Integer(2)),
                plainRead),
        };

        foreach (var shape in shapes)
        {
            var text = SqliteProvider.Instance.CreateSerializer().Fragment(shape.ToNode());
            Assert.True(Count(text, Exact) == 1, "one read written exactly: " + text);
            Assert.True(Count(text, Double) == 1, "one read written as the double read: " + text);
            var exactAt = text.IndexOf(Exact, StringComparison.Ordinal);
            var doubleAt = text.IndexOf(Double, StringComparison.Ordinal);
            Assert.True(doubleAt > exactAt, "the plain read stands after the exact one: " + text);
        }

        var alone = SqliteProvider.Instance.CreateSerializer().Fragment(plainRead.ToNode());
        Assert.Equal(1, Count(alone, Double));
        Assert.DoesNotContain(Exact, alone, StringComparison.Ordinal);
    }
}
