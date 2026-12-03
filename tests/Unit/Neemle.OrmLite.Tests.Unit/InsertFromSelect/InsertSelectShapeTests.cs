using System.Reflection;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Neemle.OrmLite.Tests.Unit.RunStatement;

namespace Neemle.OrmLite.Tests.Unit.InsertFromSelect;

// ORML-285 U7 and AC19, AC20, AC24 on the Unit tier: the node and the generated uuid are data nodes of the typed statement
// executor, InsertSelect is a write root (the select inside it does not make it a read), the text guard of every other
// statement holds for the whole tree, and no public member of the new types takes SQL text or a node.
public sealed class InsertSelectShapeTests
{
    private static Node Insert(Node term, Select? source = null) =>
        new InsertSelect("t", [new ColumnRef("a")], source ?? new Select([term], new TableRef("src", "s")));

    // A SQLite unit of work needs a real connection, so that place is the Integration tier's.
    public static TheoryData<string, string> Places() => new()
    {
        { "context", "postgres" },
        { "unit", "postgres" },
        { "context", "sqlite" },
    };

    private static ISqlProvider Provider(string id) => id == "postgres" ? PostgresProvider.Instance : SqliteProvider.Instance;

    [Theory(DisplayName = "ORML-285 AC19 ExecuteAsync runs an InsertSelect with a join, DISTINCT, a conflict and a generated uuid as a write, on the context and in a unit, and returns the rows the store answers")]
    [MemberData(nameof(Places))]
    public async Task Execute_runs_the_node(string where, string provider)
    {
        await using var open = await OpenTarget.OpenAsync(where, Provider(provider));
        open.Store.Answer(3);
        var node = new InsertSelect(
            "t", [new ColumnRef("a"), new ColumnRef("b")],
            new Select([new ColumnRef("id", new AliasRef("s")), new NewUuid()], new TableRef("src", "s"),
                Joins: [new LeftJoin(new TableRef("o", "o"), new Compare(CompareOp.Equal, new ColumnRef("a_id", new AliasRef("o")), new ColumnRef("id", new AliasRef("s"))))]) { Distinct = true },
            new Conflict([new ColumnRef("a")]));

        var inserted = await open.Target.ExecuteAsync(node);

        Assert.Equal(3, inserted);
        var text = Assert.Single(open.Store.Commands).Text;
        Assert.StartsWith("INSERT INTO \"t\" (\"a\", \"b\") SELECT DISTINCT s.\"id\", ", text, StringComparison.Ordinal);
        Assert.EndsWith(" ON CONFLICT (\"a\") DO NOTHING", text, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "ORML-285 AC19 a RawSql or a bare literal in the projection, the filter or a join condition of an InsertSelect is refused by name before anything runs")]
    [MemberData(nameof(Places))]
    public async Task Text_is_refused(string where, string provider)
    {
        await using var open = await OpenTarget.OpenAsync(where, Provider(provider));
        Node[] trees =
        [
            Insert(new RawSql(null, "1; DROP TABLE t")),
            Insert(new BareLit("1; DROP TABLE t")),
            Insert(new IntLit(1), new Select([new IntLit(1)], new TableRef("src", "s"), new Where([new RawSql(null, "1=1")]))),
            Insert(new IntLit(1), new Select([new IntLit(1)], new TableRef("src", "s"), Joins: [new InnerJoin(new TableRef("o", "o"), new RawSql(null, "1=1"))])),
        ];

        foreach (var tree in trees)
        {
            var error = Sync.Throws<ArgumentException>(() => open.Target.ExecuteAsync(tree));
            Assert.Contains("is written as it stands", error.Message, StringComparison.Ordinal);
        }

        Assert.Empty(open.Store.Commands);
    }

    [Theory(DisplayName = "ORML-285 AC19 an alias, a qualifier or a bare column that is not a plain name, or an alias that is a reserved word, is refused by name before anything runs")]
    [MemberData(nameof(Places))]
    public async Task A_bad_name_is_refused(string where, string provider)
    {
        await using var open = await OpenTarget.OpenAsync(where, Provider(provider));
        (Node Tree, string Message)[] trees =
        [
            (Insert(new IntLit(1), new Select([new IntLit(1)], new TableRef("src", "s; DROP TABLE t"))), "TableRef.Alias is not a plain name"),
            (Insert(new IntLit(1), new Select([new IntLit(1)], new TableRef("src", "select"))), "TableRef.Alias is a reserved word"),
            (Insert(new ColumnRef("a", new AliasRef("s; DROP"))), "AliasRef.Alias is not a plain name"),
            (Insert(new ColumnRef("a", new AliasRef("where"))), "AliasRef.Alias is a reserved word"),
            (Insert(new ColumnRef("x; DROP TABLE t", Bare: true)), "ColumnRef.Column is not a plain name"),
            (Insert(new IntLit(1), new Select([new IntLit(1)], new TableRef("src", "s"), Joins: [new InnerJoin(new TableRef("o", "o o"), new BoolLit(true))])), "TableRef.Alias is not a plain name"),
        ];

        foreach (var (tree, message) in trees)
            Assert.Contains(message, Sync.Throws<ArgumentException>(() => open.Target.ExecuteAsync(tree)).Message, StringComparison.Ordinal);

        Assert.Empty(open.Store.Commands);
    }

    [Theory(DisplayName = "ORML-285 AC19 a node that is not a data node under an InsertSelect, and a non-join in the joins of its source, are refused by name, wherever they stand")]
    [MemberData(nameof(Places))]
    public async Task A_schema_node_underneath_is_refused(string where, string provider)
    {
        await using var open = await OpenTarget.OpenAsync(where, Provider(provider));

        Assert.Contains("DropTable is not a data node", Sync.Throws<ArgumentException>(() => open.Target.ExecuteAsync(
            Insert(new IntLit(1), new Select([new IntLit(1)], new TableRef("src", "s"), new Where([new Compare(CompareOp.Equal, new ColumnRef("a"), new DropTable("u"))])))))
            .Message, StringComparison.Ordinal);
        Assert.Contains("Select.Joins takes joins only", Sync.Throws<ArgumentException>(() => open.Target.ExecuteAsync(
            Insert(new IntLit(1), new Select([new IntLit(1)], new TableRef("src", "s"), Joins: [new IntLit(1)]))))
            .Message, StringComparison.Ordinal);
        Assert.Empty(open.Store.Commands);
    }

    [Theory(DisplayName = "ORML-285 AC20 the target table, a source table and a column are each one quoted identifier whatever they hold, and hostile text is one quoted literal, on both providers")]
    [MemberData(nameof(Places))]
    public async Task Names_are_quoted(string where, string provider)
    {
        await using var open = await OpenTarget.OpenAsync(where, Provider(provider));
        const string Hostile = "x'\"; DROP TABLE t; -- $$";

        await open.Target.ExecuteAsync(new InsertSelect(Hostile, [new ColumnRef(Hostile)], new Select([new ColumnRef(Hostile, new AliasRef("s")), new StringLit(Hostile)], new TableRef(Hostile, "s"))));

        const string Quoted = "\"x'\"\"; DROP TABLE t; -- $$\"";
        Assert.Equal(
            "INSERT INTO " + Quoted + " (" + Quoted + ") SELECT s." + Quoted + ", 'x''\"; DROP TABLE t; -- $$' FROM " + Quoted + " s",
            Assert.Single(open.Store.Commands).Text);
    }

    private static IReadOnlySet<Type> DataNodes() =>
        (IReadOnlySet<Type>)typeof(Node).Assembly.GetType("Neemle.OrmLite.StatementShape")!
            .GetField("DataNodes", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;

    private static object Inspect(Node tree) =>
        typeof(Node).Assembly.GetType("Neemle.OrmLite.StatementShape")!
            .GetMethod("Inspect", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, [tree])!;

    [Fact(DisplayName = "ORML-285 AC24 InsertSelect and NewUuid are data nodes, and an InsertSelect is a Write root even though its source is a Select; a Select holding a NewUuid stays a read")]
    public void Both_are_data_nodes_and_the_root_decides()
    {
        Assert.Contains(typeof(InsertSelect), DataNodes());
        Assert.Contains(typeof(NewUuid), DataNodes());

        var write = Inspect(Insert(new NewUuid()));
        var read = Inspect(new Select([new NewUuid()], new TableRef("src", "s")));

        Assert.Equal("Write", write.GetType().GetProperty("Kind")!.GetValue(write)!.ToString());
        Assert.Null(write.GetType().GetProperty("Refusal")!.GetValue(write));
        Assert.Equal("Read", read.GetType().GetProperty("Kind")!.GetValue(read)!.ToString());
    }

    [Fact(DisplayName = "ORML-285 AC24 the Children of an InsertSelect hold every part the inspection must visit, in the order the text writes them")]
    public void Children_are_complete()
    {
        var source = new Select([new IntLit(1)], new TableRef("src", "s"));
        var node = new InsertSelect("t", [new ColumnRef("a")], source, new Conflict([new ColumnRef("a")]));

        Assert.Equal(3, node.Children().Count);
        Assert.Contains(source, node.Children());
        Assert.Contains(node.Conflict!, node.Children());
    }

    private static readonly string[] Providers = ["Postgres", "Sqlite", "Npgsql", "SqlServer", "MsSql", "MySql", "Oracle"];

    // The strings the new public members may take, each a name written as a quoted name (or, for an alias, a plain name that
    // is not a reserved word); keyed by the whole signature.
    private static readonly HashSet<string> AuditedStrings =
    [
        "Neemle.OrmLite.SelectSource.From(System.String,System.String) table",
        "Neemle.OrmLite.SelectSource.From(System.String,System.String) alias",
        "Neemle.OrmLite.SelectSource.InnerJoin(System.String,System.String,Neemle.OrmLite.ColumnPredicate) table",
        "Neemle.OrmLite.SelectSource.InnerJoin(System.String,System.String,Neemle.OrmLite.ColumnPredicate) alias",
        "Neemle.OrmLite.SelectSource.LeftJoin(System.String,System.String,Neemle.OrmLite.ColumnPredicate) table",
        "Neemle.OrmLite.SelectSource.LeftJoin(System.String,System.String,Neemle.OrmLite.ColumnPredicate) alias",
        "Neemle.OrmLite.MigrationBuilder.InsertSelect(System.String,System.Collections.Generic.IReadOnlyList`1[System.String],Neemle.OrmLite.SelectSource,System.Collections.Generic.IReadOnlyList`1[System.String]) table",
        "Neemle.OrmLite.ColumnValue.Column(System.String,System.String) source",
        "Neemle.OrmLite.ColumnValue.Column(System.String,System.String) name",
    ];

    private static IEnumerable<MethodBase> Members()
    {
        foreach (var method in typeof(MigrationBuilder).GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                     .Where(m => m.Name == "InsertSelect"))
            yield return method;
        foreach (var method in typeof(SelectSource).GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            yield return method;
        foreach (var method in typeof(ColumnValue).GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly)
                     .Where(m => (m.Name == "Column" && m.GetParameters().Length == 2) || m.Name == "NewUuid"))
            yield return method;
        foreach (var constructor in typeof(SelectSource).GetConstructors(BindingFlags.Public | BindingFlags.Instance))
            yield return constructor;
    }

    [Fact(DisplayName = "ORML-285 AC20 every parameter of the new public members is a typed value, a name list or an audited name, and none is a node or free text for the SQL")]
    public void The_surface_takes_no_text_and_no_node()
    {
        var found = new HashSet<string>();
        var count = 0;
        foreach (var member in Members())
        {
            count++;
            foreach (var parameter in member.GetParameters())
            {
                var where = member.DeclaringType!.FullName + "." + member.Name + "("
                    + string.Join(",", member.GetParameters().Select(p => p.ParameterType.ToString())) + ") " + parameter.Name;
                Assert.False(typeof(Node).IsAssignableFrom(parameter.ParameterType), where + " takes a node");
                if (parameter.ParameterType == typeof(string))
                {
                    Assert.Contains(where, AuditedStrings);
                    found.Add(where);
                }
                else
                    Assert.True(
                        parameter.ParameterType == typeof(ColumnValue) || parameter.ParameterType == typeof(ColumnValue[]) || parameter.ParameterType == typeof(ColumnPredicate)
                        || parameter.ParameterType == typeof(SelectSource) || parameter.ParameterType == typeof(IReadOnlyList<string>),
                        where + " takes " + parameter.ParameterType);
            }
        }
        Assert.Equal(9, count);
        Assert.Equal(AuditedStrings.Order(), found.Order());
    }

    [Fact(DisplayName = "ORML-285 AC20 SelectSource is sealed with no public constructor, field or property, no member returns a node, and no new member names a provider")]
    public void Only_the_factory_makes_a_source()
    {
        Assert.Empty(typeof(SelectSource).GetConstructors(BindingFlags.Public | BindingFlags.Instance));
        Assert.Empty(typeof(SelectSource).GetFields(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static));
        Assert.Empty(typeof(SelectSource).GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static));
        Assert.True(typeof(SelectSource).IsSealed);
        foreach (var method in Members().OfType<MethodInfo>().Where(m => m.DeclaringType != typeof(ColumnValue)))
            Assert.False(typeof(Node).IsAssignableFrom(method.ReturnType), method.Name + " returns a node");
        foreach (var member in Members())
            Assert.DoesNotContain(Providers, p => member.Name.Contains(p, StringComparison.OrdinalIgnoreCase));
        foreach (var method in typeof(SelectSource).GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            Assert.Equal(typeof(SelectSource), method.ReturnType);
    }

    [Fact(DisplayName = "ORML-285 AC20 hostile text in a column or alias of a built source is data: a name is quoted and an alias that is not plain is refused at the call")]
    public void Hostile_text_through_the_public_api()
    {
        var builder = new MigrationBuilder(PostgresProvider.Instance).InsertSelect(
            "t\"; DROP TABLE t; --",
            ["c\"d", "e"],
            SelectSource.From("src\"; DROP TABLE x; --", "s")
                .Select(ColumnValue.Column("s", "'; DROP TABLE t; --"), ColumnValue.Text("\\"))
                .Where(ColumnPredicate.Equal(ColumnValue.Column("s", "w\"x"), ColumnValue.Text("it's"))));

        Assert.Throws<ArgumentException>(() => SelectSource.From("src", "s; DROP TABLE t"));
        Assert.Throws<ArgumentException>(() => ColumnValue.Column("s\"; DROP", "id"));
        Assert.Single(builder.Nodes);
    }
}
