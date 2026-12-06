using System.Reflection;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.InsertFromSelect;

// ORML-285 U2 and U3 on the Unit tier: the InsertSelect node over the existing Select node, Select.Distinct, the generated
// uuid leaf, and the text each provider writes for them. Everything is typed, so a name is one quoted identifier, an alias is
// the one bare name, and hostile text is one quoted literal. No engine runs here; the Integration tier runs the same shapes.
public sealed class InsertSelectNodeTests
{
    private static ColumnRef Col(string name) => new(name);

    private static ColumnRef Of(string alias, string name) => new(name, new AliasRef(alias));

    private static Select Source(params Node[] terms) => new(NodeList.Of(terms), new TableRef("src", "s"));

    private static string Pg(Node node) => Compile(node, PostgresProvider.Instance);

    private static string Lite(Node node) => Compile(node, SqliteProvider.Instance);

    private static string Compile(Node node, ISqlProvider provider) => Assert.Single(DdlCompiler.Compile(node, provider)).Text;

    [Fact(DisplayName = "ORML-285 U2 an InsertSelect holds its target columns, its source select and its conflict, in that order, as children")]
    public void Children_in_order()
    {
        var columns = new Node[] { Col("a"), Col("b") };
        var source = Source(Of("s", "a"), Of("s", "b"));
        var conflict = new Conflict([Col("a")]);

        var node = new InsertSelect("t", [.. columns], source, conflict);

        Assert.Equal<Node>([.. columns, source, conflict], node.Children().ToList());
        Assert.Equal<Node>([.. columns, source], new InsertSelect("t", [.. columns], source).Children().ToList());
        Assert.Null(new InsertSelect("t", [.. columns], source).Conflict);
    }

    [Fact(DisplayName = "ORML-285 U2 two InsertSelect nodes are equal when table, columns, source and conflict are, and each part decides")]
    public void Equality_by_parts()
    {
        var source = Source(Of("s", "a"));
        var node = new InsertSelect("t", [Col("a")], source, new Conflict([Col("a")]));

        Assert.Equal(node, new InsertSelect("t", [Col("a")], Source(Of("s", "a")), new Conflict([Col("a")])));
        Assert.NotEqual(node, node with { Table = "u" });
        Assert.NotEqual(node, node with { Columns = [Col("b")] });
        Assert.NotEqual(node, node with { Source = Source(Of("s", "b")) });
        Assert.NotEqual(node, node with { Conflict = null });
        Assert.NotEqual(node, node with { Conflict = new Conflict([Col("b")]) });
    }

    [Fact(DisplayName = "ORML-285 U2 Select.Distinct is an init property that defaults to false, takes part in equality and survives a with")]
    public void Distinct_is_a_flag()
    {
        var plain = Source(Of("s", "a"));
        var distinct = plain with { Distinct = true };

        Assert.False(plain.Distinct);
        Assert.True(distinct.Distinct);
        Assert.NotEqual(plain, distinct);
        Assert.Equal(distinct, Source(Of("s", "a")) with { Distinct = true });
        Assert.True((distinct with { Limit = new Limit(1) }).Distinct);
        Assert.DoesNotContain(typeof(Select).GetConstructors().Single().GetParameters(), p => p.Name == "Distinct");
        Assert.True(typeof(Select).GetProperty("Distinct")!.SetMethod!.ReturnParameter.GetRequiredCustomModifiers().Contains(typeof(System.Runtime.CompilerServices.IsExternalInit)));
    }

    [Fact(DisplayName = "ORML-285 U2 the generated uuid is a leaf that asks for the GeneratedUuid capability and nothing else")]
    public void NewUuid_is_a_capability_leaf()
    {
        var node = new NewUuid();

        Assert.Empty(node.Children());
        Assert.Equal([Capability.GeneratedUuid], node.Requires());
        Assert.Equal(new NewUuid(), node);
        Assert.Empty(new InsertSelect("t", [Col("a")], Source(new IntLit(1))).Requires());
        Assert.Equal([Capability.Upsert], new InsertSelect("t", [Col("a")], Source(new IntLit(1)), new Conflict([Col("a")])).Requires().Concat(new Conflict([Col("a")]).Requires()).Distinct().ToList());
    }

    [Fact(DisplayName = "ORML-285 U2 the node and the new leaf accept the visitor through the member of their own type")]
    public void Accept_dispatches_by_type()
    {
        var visitor = DispatchProxy.Create<INodeVisitor, Recorder>();
        new InsertSelect("t", [Col("a")], Source(new IntLit(1))).Accept(visitor);
        new NewUuid().Accept(visitor);

        Assert.Equal(["InsertSelect", "NewUuid"], ((Recorder)(object)visitor).Seen);
    }

    public class Recorder : DispatchProxy
    {
        internal List<string> Seen { get; } = [];

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            Seen.Add(targetMethod!.GetParameters()[0].ParameterType.Name);
            return null;
        }
    }

    [Fact(DisplayName = "ORML-285 U3 a plain insert from a select is INSERT INTO with the quoted column list and the source select with its bare alias, the same on both providers")]
    public void Plain_text()
    {
        var node = new InsertSelect("t", [Col("a"), Col("b")], Source(Of("s", "x"), new StringLit("it's")));
        const string Expected = "INSERT INTO \"t\" (\"a\", \"b\") SELECT s.\"x\", 'it''s' FROM \"src\" s";

        Assert.Equal(Expected, Pg(node));
        Assert.Equal(Expected, Lite(node));
    }

    [Fact(DisplayName = "ORML-285 U3 DISTINCT is written after SELECT, a where after the joins, an inner join as JOIN and a left join as LEFT JOIN, on both providers")]
    public void Distinct_joins_and_where()
    {
        var source = new Select(
            [Of("s", "id"), Of("o", "kind")],
            new TableRef("src", "s"),
            new Where([new Compare(CompareOp.Greater, Of("s", "id"), new IntLit(3))]),
            Joins: [new InnerJoin(new TableRef("o", "o"), new Compare(CompareOp.Equal, Of("o", "a_id"), Of("s", "id"))), new LeftJoin(new TableRef("p", "p"), new Compare(CompareOp.Equal, Of("p", "a_id"), Of("s", "id")))])
        { Distinct = true };
        var node = new InsertSelect("t", [Col("a"), Col("b")], source);
        const string Expected = "INSERT INTO \"t\" (\"a\", \"b\") SELECT DISTINCT s.\"id\", o.\"kind\" FROM \"src\" s "
            + "JOIN \"o\" o ON o.\"a_id\" = s.\"id\" LEFT JOIN \"p\" p ON p.\"a_id\" = s.\"id\" WHERE s.\"id\" > 3";

        Assert.Equal(Expected, Pg(node));
        Assert.Equal(Expected, Lite(node));
    }

    [Fact(DisplayName = "ORML-285 U3 a do-nothing conflict is ON CONFLICT with the quoted key and DO NOTHING; PostgreSQL adds nothing, SQLite writes WHERE true when the select has no where")]
    public void Conflict_text_per_provider()
    {
        var node = new InsertSelect("t", [Col("a")], Source(Of("s", "a")), new Conflict([Col("a"), Col("b")]));

        Assert.Equal("INSERT INTO \"t\" (\"a\") SELECT s.\"a\" FROM \"src\" s ON CONFLICT (\"a\", \"b\") DO NOTHING", Pg(node));
        // ORML-353 (D2): SQLite writes the always-true filter as 1.
        Assert.Equal(
            "INSERT INTO \"t\" (\"a\") SELECT s.\"a\" FROM \"src\" s WHERE 1 ON CONFLICT (\"a\", \"b\") DO NOTHING",
            Lite(node));
    }

    [Fact(DisplayName = "ORML-285 U3 SQLite writes the always-true filter after a join and a left join too, and not when the select already has a where or when there is no conflict")]
    public void The_sqlite_filter_only_when_needed()
    {
        var joined = new Select([Of("s", "a")], new TableRef("src", "s"), Joins: [new LeftJoin(new TableRef("o", "o"), new Compare(CompareOp.Equal, Of("o", "a_id"), Of("s", "a")))]);
        var filtered = joined with { Where = new Where([new IsNull(Of("o", "a_id"))]) };

        // ORML-353 (D2): SQLite writes the always-true filter as 1.
        Assert.Equal(
            "INSERT INTO \"t\" (\"a\") SELECT s.\"a\" FROM \"src\" s LEFT JOIN \"o\" o ON o.\"a_id\" = s.\"a\" "
            + "WHERE 1 ON CONFLICT (\"a\") DO NOTHING",
            Lite(new InsertSelect("t", [Col("a")], joined, new Conflict([Col("a")]))));
        Assert.Equal(
            "INSERT INTO \"t\" (\"a\") SELECT s.\"a\" FROM \"src\" s LEFT JOIN \"o\" o ON o.\"a_id\" = s.\"a\" WHERE o.\"a_id\" IS NULL ON CONFLICT (\"a\") DO NOTHING",
            Lite(new InsertSelect("t", [Col("a")], filtered, new Conflict([Col("a")]))));
        Assert.DoesNotContain("WHERE", Lite(new InsertSelect("t", [Col("a")], joined)), StringComparison.Ordinal);
        Assert.DoesNotContain("WHERE true", Pg(new InsertSelect("t", [Col("a")], joined, new Conflict([Col("a")]))), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "ORML-285 U3 the filter is added to a copy: the node the caller holds is not changed by writing it")]
    public void The_node_is_not_rewritten()
    {
        var node = new InsertSelect("t", [Col("a")], Source(Of("s", "a")), new Conflict([Col("a")]));

        Lite(node);

        Assert.Null(node.Source.Where);
    }

    [Fact(DisplayName = "ORML-285 U3 the generated uuid is gen_random_uuid() on PostgreSQL and a version-4 expression over core functions on SQLite, and neither provider writes a cast")]
    public void NewUuid_text()
    {
        var node = new InsertSelect("t", [Col("id")], Source(new NewUuid()));

        Assert.Equal("INSERT INTO \"t\" (\"id\") SELECT gen_random_uuid() FROM \"src\" s", Pg(node));
        const string Version4 = "lower(hex(randomblob(4)) || '-' || hex(randomblob(2)) || '-4' || substr(hex(randomblob(2)), 2) || '-' || substr('89ab', 1 + (random() & 3), 1) || substr(hex(randomblob(2)), 2) || '-' || hex(randomblob(6)))";
        var lite = Lite(node);
        Assert.Equal("INSERT INTO \"t\" (\"id\") SELECT " + Version4 + " FROM \"src\" s", lite);
        Assert.DoesNotContain("CAST", lite + Pg(node), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("::", lite + Pg(node), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "ORML-285 U3 a table, column or alias with a quote or hostile text is one quoted identifier, hostile text is one quoted literal, and the same text stays inert on both providers")]
    public void Hostile_text_is_data()
    {
        var node = new InsertSelect(
            "t\"; DROP TABLE t; --",
            [Col("c\"d"), Col("e\\f")],
            new Select([Of("s", "x\"y"), new StringLit("'; DROP TABLE t; --")], new TableRef("src\"; DROP", "s"),
                new Where([new Compare(CompareOp.Equal, Of("s", "w\"x"), new StringLit("it's"))])));
        const string Expected = "INSERT INTO \"t\"\"; DROP TABLE t; --\" (\"c\"\"d\", \"e\\f\") SELECT s.\"x\"\"y\", '''; DROP TABLE t; --' "
            + "FROM \"src\"\"; DROP\" s WHERE s.\"w\"\"x\" = 'it''s'";

        Assert.Equal(Expected, Pg(node));
        Assert.Equal(Expected, Lite(node));
    }
}
