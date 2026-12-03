using System.Reflection;
using System.Text;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.RunStatement;

/// <summary>
/// ORML-290 CX4 as drift guards. Which node a typed statement may hold is a fail-closed classification, and which text
/// each node of the Runtime, Postgres and Sqlite assemblies carries into the statement is an audited table: a node or a
/// string member added later fails here until somebody has classified it and said how the serializer writes it.
/// </summary>
public sealed class RunStatementAuditTests
{
    private static readonly Assembly[] NodeAssemblies =
        [typeof(Node).Assembly, typeof(PostgresProvider).Assembly, typeof(SqliteProvider).Assembly];

    private static IEnumerable<Type> Concrete(Assembly assembly) =>
        assembly.GetTypes().Where(t => typeof(Node).IsAssignableFrom(t) && !t.IsAbstract);

    private static IReadOnlySet<Type> Set(string field) => (IReadOnlySet<Type>)typeof(Node).Assembly
        .GetType("Neemle.OrmLite.StatementShape")!
        .GetField(field, BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;

    [Fact(DisplayName = "ORML-290 CX4 every concrete node of the Runtime is classified as a data node or as refused, exactly once")]
    public void Every_runtime_node_is_classified_once()
    {
        var data = Set("DataNodes");
        var refused = Set("NotDataNodes");
        var runtime = Concrete(typeof(Node).Assembly).ToList();

        Assert.True(runtime.Count > 100, "the scan found " + runtime.Count + " nodes of the Runtime");
        Assert.Empty(runtime.Where(t => !data.Contains(t) && !refused.Contains(t)).Select(t => t.Name + " is unclassified"));
        Assert.Empty(data.Intersect(refused).Select(t => t.Name + " is classified twice"));
        Assert.Empty(data.Concat(refused).Where(t => !runtime.Contains(t)).Select(t => t.Name + " is not a concrete node of the Runtime"));
    }

    [Fact(DisplayName = "ORML-290 CX4 the nodes that are written as they stand, or are not data, are in the refused classification")]
    public void The_verbatim_and_schema_nodes_are_refused()
    {
        var refused = Set("NotDataNodes");
        var data = Set("DataNodes");

        Assert.All([typeof(RawSql), typeof(BareLit), typeof(SessionLock), typeof(Script), typeof(CreateTable), typeof(TypeRef)],
            t => Assert.Contains(t, refused));
        Assert.All([typeof(Select), typeof(Insert), typeof(Update), typeof(Delete), typeof(InsertData), typeof(DeleteData),
                typeof(Param), typeof(NamedParam), typeof(ColumnRef), typeof(TableRef), typeof(DataRow)],
            t => Assert.Contains(t, data));
    }

    // One audited disposition per public string or char member of a node the typed statement can hold. Every node that
    // is refused as a whole (the schema, history and maintenance nodes of the Runtime, and each node of the Postgres and
    // Sqlite assemblies, whatever its members) needs no line: it never reaches a serializer, which the last test proves
    // by running one of each.
    private enum Written
    {
        // Written through an identifier quote that doubles its own quote: the text stays one name.
        Quoted,
        // Written as a string literal that doubles its quote and, on PostgreSQL, its backslash.
        Escaped,
        // Written without quotes in at least one form, so StatementShape refuses what is not a plain name.
        Guarded,
        // Written as a quoted literal after the node's own grammar check (ORML-311): no instance, built by the constructor or
        // by a with-expression, can hold a character that closes the literal.
        Validated,
    }

    private static readonly Dictionary<string, Written> Audited = new()
    {
        ["Aliased.Alias"] = Written.Quoted,
        ["AliasRef.Alias"] = Written.Guarded,
        ["ColumnRef.Column"] = Written.Guarded,
        ["CommonTable.Table"] = Written.Quoted,
        ["CustomFieldRead.Field"] = Written.Validated,
        ["DeleteData.Column"] = Written.Quoted,
        ["DeleteData.Table"] = Written.Quoted,
        ["DeleteDataWhere.Table"] = Written.Quoted,
        ["ILike.Escape"] = Written.Escaped,
        ["InsertData.Table"] = Written.Quoted,
        ["InsertSelect.Table"] = Written.Quoted,
        ["Like.Escape"] = Written.Escaped,
        ["NamedParam.Parameter"] = Written.Guarded,
        ["OrderTerm.Collation"] = Written.Quoted,
        ["Param.Alias"] = Written.Guarded,
        ["Star.Qualifier"] = Written.Quoted,
        ["StringLit.Value"] = Written.Escaped,
        ["TableRef.Alias"] = Written.Guarded,
        ["TableRef.Table"] = Written.Guarded,
        ["UpdateData.Table"] = Written.Quoted,
    };

    private static IEnumerable<string> StringMembers(Type type) => type
        .GetProperties(BindingFlags.Public | BindingFlags.Instance)
        .Where(p => p.GetIndexParameters().Length == 0 && p.DeclaringType != typeof(Node)
            && (p.PropertyType == typeof(string) || p.PropertyType == typeof(char)))
        .Select(p => type.Name + "." + p.Name);

    [Fact(DisplayName = "ORML-290 CX4 every string or char member of every node a typed statement can hold is in the audited table, and the table lists nothing else")]
    public void Every_string_member_of_a_data_node_is_audited()
    {
        var found = Set("DataNodes").SelectMany(StringMembers).Order(StringComparer.Ordinal).ToList();

        Assert.Equal(Audited.Keys.Order(StringComparer.Ordinal), found);
    }

    // Each audited member in a tree that runs, with the member set to what the test names.
    private static readonly Dictionary<string, Func<string, char, Node>> Builds = new()
    {
        ["Aliased.Alias"] = (p, _) => new Select([new Aliased(new IntLit(1), p)]),
        ["AliasRef.Alias"] = (p, _) => new Select([new AliasRef(p)]),
        ["ColumnRef.Column"] = (p, _) => new Select([new ColumnRef(p, Bare: true)]),
        ["CommonTable.Table"] = (p, _) => new Select([new IntLit(1)], With: new With([new CommonTable(p, new Select([new IntLit(1)]))])),
        ["CustomFieldRead.Field"] = (p, _) => new Select(
            [new CustomFieldRead(new ColumnRef("a"), p, CustomFieldKind.Text)], new TableRef("t")),
        ["DeleteData.Column"] = (p, _) => new DeleteData("t", p, [new IntLit(1)]),
        ["DeleteData.Table"] = (p, _) => new DeleteData(p, "c", [new IntLit(1)]),
        ["DeleteDataWhere.Table"] = (p, _) => new DeleteDataWhere(p, new BoolLit(true)),
        ["ILike.Escape"] = (_, c) => new Select([new ILike(new ColumnRef("a"), new StringLit("b"), c)]),
        ["InsertData.Table"] = (p, _) => new InsertData(p, [new StringLit("c")], [new DataRow([new IntLit(1)])]),
        ["InsertSelect.Table"] = (p, _) => new InsertSelect(p, [new ColumnRef("c")], new Select([new IntLit(1)], new TableRef("o", "s"))),
        ["Like.Escape"] = (_, c) => new Select([new Like(new ColumnRef("a"), new StringLit("b"), c)]),
        ["NamedParam.Parameter"] = (p, _) => new Select([new NamedParam(p, 1)]),
        ["OrderTerm.Collation"] = (p, _) => new Select(
            [new ColumnRef("a")], new TableRef("t"), OrderBy: new OrderBy([new OrderTerm(new ColumnRef("a"), false, NullsPlacement.Unspecified, p)])),
        ["Param.Alias"] = (p, _) => new Select([new Param(0, 1, p)]),
        ["Star.Qualifier"] = (p, _) => new Select([new Star(p)], new TableRef("t")),
        ["StringLit.Value"] = (p, _) => new Select([new StringLit(p)]),
        ["TableRef.Alias"] = (p, _) => new Select([new IntLit(1)], new TableRef("t", p)),
        ["TableRef.Table"] = (p, _) => new Select([new IntLit(1)], new TableRef(p, Bare: true)),
        ["UpdateData.Table"] = (p, _) => new UpdateData(p, [new Assignment(new ColumnRef("c"), new IntLit(1))], new BoolLit(true)),
    };

    [Fact(DisplayName = "ORML-290 CX4 the audited table and the trees that exercise it list the same members")]
    public void The_table_and_the_builds_agree() =>
        Assert.Equal(Audited.Keys.Order(StringComparer.Ordinal), Builds.Keys.Order(StringComparer.Ordinal));

    private const string Payload = "x'\"\\; DROP TABLE t; -- \n$$";

    [Theory(DisplayName = "ORML-290 CX4 a Guarded member refuses a name that is not plain, by name, and a Quoted or Escaped member renders as one quoted token on both providers")]
    [InlineData("Aliased.Alias")]
    [InlineData("AliasRef.Alias")]
    [InlineData("ColumnRef.Column")]
    [InlineData("CommonTable.Table")]
    [InlineData("CustomFieldRead.Field")]
    [InlineData("DeleteData.Column")]
    [InlineData("DeleteData.Table")]
    [InlineData("ILike.Escape")]
    [InlineData("InsertData.Table")]
    [InlineData("Like.Escape")]
    [InlineData("NamedParam.Parameter")]
    [InlineData("OrderTerm.Collation")]
    [InlineData("Param.Alias")]
    [InlineData("Star.Qualifier")]
    [InlineData("StringLit.Value")]
    [InlineData("TableRef.Alias")]
    [InlineData("TableRef.Table")]
    public async Task An_audited_member_is_guarded_or_rendered_as_one_token(string member)
    {
        var build = Builds[member];
        foreach (var provider in new ISqlProvider[] { PostgresProvider.Instance, SqliteProvider.Instance })
        {
            await using var open = await OpenTarget.OpenAsync("context", provider);
            if (Audited[member] == Written.Validated)
            {
                var error = Assert.Throws<ArgumentException>(() => build(Payload, '\''));
                Assert.Contains("is not valid", error.Message, StringComparison.Ordinal);
                Assert.Empty(open.Store.Commands);
                continue;
            }
            if (Audited[member] == Written.Guarded)
            {
                var error = Sync.Throws<ArgumentException>(() => RunAsync(open, build("x; DROP TABLE t", '\'')));
                Assert.Contains(member + " is not a plain name", error.Message, StringComparison.Ordinal);
                Assert.Empty(open.Store.Commands);
                continue;
            }

            var tree = build(Payload, '\'');
            await RunAsync(open, tree);

            AssertOnlyQuoted(Assert.Single(open.Store.Commands).Text);
        }
    }

    private static Task RunAsync(OpenTarget open, Node tree) => tree is InsertData or DeleteData
        ? open.Target.ExecuteAsync(tree)
        : open.Target.RowsAsync(tree, _ => 1);

    // What is left of the text once every quoted identifier and every string literal is taken out. An injection is a
    // quote that ends early, so the rest would hold the payload; the text must hold none of it and must not end inside a quote.
    private static void AssertOnlyQuoted(string text)
    {
        var rest = new StringBuilder();
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c is '"' or '\'')
            {
                var escapes = c == '\'' && i > 0 && (text[i - 1] is 'E' or 'e') && (i < 2 || !char.IsLetterOrDigit(text[i - 2]));
                var closed = false;
                for (i++; i < text.Length; i++)
                {
                    if (escapes && text[i] == '\\') { i++; continue; }
                    if (text[i] != c) continue;
                    if (i + 1 < text.Length && text[i + 1] == c) { i++; continue; }
                    closed = true;
                    break;
                }
                Assert.True(closed, "the text ends inside a quote: " + text);
                continue;
            }
            rest.Append(c);
        }
        var outside = rest.ToString();
        foreach (var fragment in new[] { ";", "--", "DROP", "$$", "\n" })
            Assert.DoesNotContain(fragment, outside, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "ORML-290 CX4 the lexer of this audit sees a breakout: a payload written without its quote doubled is caught")]
    public void The_lexer_catches_a_breakout()
    {
        Assert.Throws<Xunit.Sdk.DoesNotContainException>(() => AssertOnlyQuoted("SELECT 'a'; DROP TABLE t; --"));
        Assert.Throws<Xunit.Sdk.TrueException>(() => AssertOnlyQuoted("SELECT 'a"));
        AssertOnlyQuoted("SELECT E'a\\\\''; DROP' FROM \"t\"\"; --\"");
    }

    private static IEnumerable<Type> Refused()
    {
        var data = Set("DataNodes");
        return NodeAssemblies.SelectMany(Concrete).Where(t => !data.Contains(t));
    }

    public static TheoryData<string> RefusedNames
    {
        get
        {
            var data = new TheoryData<string>();
            foreach (var type in Refused().OrderBy(t => t.FullName, StringComparer.Ordinal)) data.Add(type.FullName!);
            return data;
        }
    }

    [Theory(DisplayName = "ORML-290 CX4 each node that is not a data node, of the Runtime, Postgres and Sqlite, is refused by name where it stands in a typed statement")]
    [MemberData(nameof(RefusedNames))]
    public async Task A_node_that_is_not_data_is_refused(string name)
    {
        var type = Refused().Single(t => t.FullName == name);
        var node = (Node)NodeSamples.Make(type, 0);
        var provider = type.Assembly == typeof(SqliteProvider).Assembly ? (ISqlProvider)SqliteProvider.Instance : PostgresProvider.Instance;
        await using var open = await OpenTarget.OpenAsync("context", provider);

        var error = Sync.Throws<ArgumentException>(() => open.Target.RowsAsync(new Select([node]), _ => 1));

        Assert.Contains(type.Name, error.Message, StringComparison.Ordinal);
        Assert.True(
            error.Message.Contains("is not a data node", StringComparison.Ordinal)
            || error.Message.Contains("is written as it stands", StringComparison.Ordinal)
            || error.Message.Contains("is defined outside the OrmLite runtime", StringComparison.Ordinal),
            error.Message);
        Assert.Empty(open.Store.Commands);
    }
}
