using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.RunStatement;

/// <summary>A node of another assembly whose Children() hides what its Accept writes: the walk never sees the RawSql.</summary>
public sealed record HiddenTextNode : Node
{
    public override IReadOnlyList<Node> Children() => [];

    public override void Accept(INodeVisitor visitor) => visitor.Visit(new RawSql(null, "1; DROP TABLE statement_items"));
}

/// <summary>The same through the public Leaf base, whose Children() is sealed to nothing.</summary>
public sealed record HiddenTextLeaf : Neemle.OrmLite.Nodes.Leaf
{
    public override void Accept(INodeVisitor visitor) => visitor.Visit(new RawSql(null, "1; DROP TABLE statement_items"));
}

/// <summary>
/// ORML-290 AC2 and CX4, the text a tree would carry into the statement: what the serializer writes without quoting
/// is a plain name or is refused, a node from outside the Runtime is refused wherever it stands (so it cannot hide a
/// child), a node that is not a data node is refused anywhere in the tree and not only at the root, and
/// StatementCompiler.Compile vouches by the same rule, so a Statement it compiled from such a tree is not runnable.
/// Every refusal is made by the call, with no connection and no command, on a context and in a unit, in both forms.
/// </summary>
public sealed class RunStatementGuardTests
{
    private static readonly string[] Places = ["context", "unit"];

    // The unit of work of the SQLite provider needs the driver's own connection type, which a double cannot be: on SQLite
    // the refusals are shown on a context (the Integration tier shows them on the real engine), on PostgreSQL on both.
    private static readonly (string Where, ISqlProvider Provider)[] Sites =
    [
        ("context", PostgresProvider.Instance), ("unit", PostgresProvider.Instance), ("context", SqliteProvider.Instance),
    ];

    private static Node Deleting(Node right) => new Delete(
        new TableRef(StatementItem.Table), new Where([new Compare(CompareOp.Equal, new ColumnRef("name"), right)]));

    private static Node Selecting(Node column) => new Select([column], new TableRef(StatementItem.Table));

    /// <summary>Every refused tree must be refused by the call through the three members, as a node.</summary>
    private static async Task AssertRefusedAsync(Node tree, string expected, string where, ISqlProvider provider)
    {
        await using var open = await OpenTarget.OpenAsync(where, provider);
        var opened = open.Store.Opened;
        var target = open.Target;

        var errors = new[]
        {
            Sync.Throws<ArgumentException>(() => target.ExecuteAsync(tree)),
            Sync.Throws<ArgumentException>(() => target.ScalarAsync<int>(tree)),
            Sync.Throws<ArgumentException>(() => target.RowsAsync(tree, _ => 1)),
        };

        Assert.All(errors, e => Assert.Equal("statement", e.ParamName));
        // ExecuteAsync takes a write only, and says so first for a tree that reads.
        Assert.All(tree is Delete or Insert or Update or InsertData or DeleteData ? errors : errors[1..],
            e => Assert.Contains(expected, e.Message, StringComparison.Ordinal));
        Assert.Empty(open.Store.Commands);
        Assert.Equal(opened, open.Store.Opened);
    }

    /// <summary>The Compile route: the compiler writes the text, does not vouch for it, and the Statement members refuse it.</summary>
    private static async Task AssertNotVouchedAsync(Node tree, StatementKind kind, string where, ISqlProvider provider, string? written = null)
    {
        await using var open = await OpenTarget.OpenAsync(where, provider);
        var opened = open.Store.Opened;
        var target = open.Target;
        var compiled = StatementCompiler.Compile(tree, provider, kind);

        var errors = new[]
        {
            Sync.Throws<ArgumentException>(() => target.ExecuteAsync(compiled)),
            Sync.Throws<ArgumentException>(() => target.ScalarAsync<int>(compiled)),
            Sync.Throws<ArgumentException>(() => target.RowsAsync(compiled, _ => 1)),
        };

        if (written is not null) Assert.Contains(written, compiled.Text, StringComparison.Ordinal);
        Assert.All(errors, e => Assert.Equal("statement", e.ParamName));
        Assert.All(errors, e => Assert.Contains("not compiled by the library", e.Message, StringComparison.Ordinal));
        Assert.Empty(open.Store.Commands);
        Assert.Equal(opened, open.Store.Opened);
    }

    private static readonly string[] Hostile = ["x; DROP TABLE t", "a b", "1a", "", "a'b", "a\"b", "a\nb", "a--b", "a$$b", "a\0b"];

    private static readonly (string Member, Func<string, Node> Build)[] Unquoted =
    [
        ("Param.Alias", name => Deleting(new Param(0, 1, name))),
        ("NamedParam.Parameter", name => Deleting(new NamedParam(name, 1))),
    ];

    public static IEnumerable<object[]> UnquotedCases()
    {
        foreach (var (member, _) in Unquoted)
            foreach (var name in Hostile)
                yield return [member, name];
    }

    [Theory(DisplayName = "ORML-290 AC2 a parameter name that is not a plain name is refused by name in a Node, whatever the member, on both providers, a context and a unit, with no connection")]
    [MemberData(nameof(UnquotedCases))]
    public async Task A_parameter_name_that_is_not_plain_is_refused(string member, string name)
    {
        var tree = Unquoted.Single(u => u.Member == member).Build(name);

        foreach (var (where, provider) in Sites)
            await AssertRefusedAsync(tree, member + " is not a plain name", where, provider);
    }

    [Theory(DisplayName = "ORML-290 AC2 the Statement the compiler writes from such a tree is not vouched for, so the Statement members refuse it too")]
    [MemberData(nameof(UnquotedCases))]
    public async Task The_statement_of_such_a_tree_is_not_runnable(string member, string name)
    {
        var tree = Unquoted.Single(u => u.Member == member).Build(name);

        foreach (var (where, provider) in Sites)
            await AssertNotVouchedAsync(tree, StatementKind.Write, where, provider);
    }

    public static TheoryData<string, string> PlainNames => new()
    {
        { "ins0", "Param" }, { "p1", "Param" }, { "_k", "Param" }, { "Key_9", "Param" },
        { "ins0", "NamedParam" }, { "p1", "NamedParam" }, { "k", "NamedParam" }, { "Key_9", "NamedParam" },
    };

    [Theory(DisplayName = "ORML-290 AC2 a plain parameter name still runs and is written as it is (positive control)")]
    [MemberData(nameof(PlainNames))]
    public async Task A_plain_parameter_name_runs(string name, string carrier)
    {
        foreach (var (where, provider) in Sites)
        {
            await using var open = await OpenTarget.OpenAsync(where, provider);
            var tree = Deleting(carrier == "Param" ? new Param(0, "gone", name) : new NamedParam(name, "gone"));
            var compiled = StatementCompiler.Compile(tree, provider, StatementKind.Write);

            await open.Target.ExecuteAsync(tree);
            await open.Target.ExecuteAsync(compiled);

            Assert.Equal(2, open.Store.Commands.Count);
            Assert.All(open.Store.Commands, c => Assert.Contains("@" + name, c.Text, StringComparison.Ordinal));
            Assert.All(open.Store.Commands, c => Assert.Equal("gone", c.Values[name]));
        }
    }

    private static readonly (string Label, Func<Node> Build)[] Foreign =
    [
        ("a node whose Children() hides its text, in a where", () => Deleting(new HiddenTextNode())),
        ("a leaf whose Accept writes text, in a where", () => Deleting(new HiddenTextLeaf())),
        ("a hidden node as a column", () => Selecting(new HiddenTextNode())),
        ("a hidden leaf in a group in a column", () => Selecting(new Group(new HiddenTextLeaf()))),
        ("a hidden node in a common table", () => new Select(
            [new ColumnRef("id")], new TableRef(StatementItem.Table),
            With: new With([new CommonTable("c", new Select([new HiddenTextNode()]))]))),
        ("a hidden node as the root", () => new HiddenTextNode()),
        ("a hidden leaf as the root", () => new HiddenTextLeaf()),
    ];

    public static TheoryData<int> ForeignRows => [0, 1, 2, 3, 4, 5, 6];

    [Theory(DisplayName = "ORML-290 AC2 a node defined outside the Runtime is refused by name wherever it stands, even when its Children() hides the text it writes")]
    [MemberData(nameof(ForeignRows))]
    public async Task A_foreign_node_is_refused_where_it_stands(int row)
    {
        var tree = Foreign[row].Build();

        foreach (var (where, provider) in Sites)
            await AssertRefusedAsync(tree, "is defined outside the OrmLite runtime; a typed statement runs library nodes only", where, provider);
    }

    [Theory(DisplayName = "ORML-290 AC2 the compiler writes the hidden text of a foreign node and does not vouch for it")]
    [MemberData(nameof(ForeignRows))]
    public async Task The_statement_of_a_foreign_node_is_not_runnable(int row)
    {
        var tree = Foreign[row].Build();
        var kind = tree is Delete ? StatementKind.Write : StatementKind.Read;

        foreach (var (where, provider) in Sites)
            await AssertNotVouchedAsync(tree, kind, where, provider, written: "DROP TABLE statement_items");
    }

    [Fact(DisplayName = "ORML-290 AC2 the refusal of a foreign node names the node and its assembly")]
    public async Task A_foreign_refusal_names_node_and_assembly()
    {
        await using var open = await OpenTarget.OpenAsync("context");

        var message = Sync.Throws<ArgumentException>(() => open.Target.ExecuteAsync(Deleting(new HiddenTextNode()))).Message;

        Assert.Contains("HiddenTextNode", message, StringComparison.Ordinal);
        Assert.Contains(typeof(HiddenTextNode).Assembly.GetName().Name!, message, StringComparison.Ordinal);
    }

    private static readonly (string Label, Func<Node> Build, ISqlProvider Provider)[] OfProvider =
    [
        ("PgDataLiteral", () => Selecting(new PgDataLiteral("1; CREATE TABLE made (i int)")), PostgresProvider.Instance),
        ("PgName", () => Selecting(new PgName("a; DROP TABLE made")), PostgresProvider.Instance),
        ("PgCast", () => Selecting(new PgCast(new IntLit(1), "int; DROP TABLE made")), PostgresProvider.Instance),
        ("PgCall", () => Selecting(new PgCall("f(); DROP TABLE made; --", [new IntLit(1)])), PostgresProvider.Instance),
        ("PgRelation", () => Selecting(new PgRelation("made; DROP TABLE made")), PostgresProvider.Instance),
        ("PgDataLiteral in a where", () => Deleting(new PgDataLiteral("1; CREATE TABLE made (i int)")), PostgresProvider.Instance),
        ("SqliteStored", () => Selecting(new SqliteStored("1; DROP TABLE made")), SqliteProvider.Instance),
        ("SqlitePragma", () => Selecting(new SqlitePragma("writable_schema", Value: "1; DROP TABLE made")), SqliteProvider.Instance),
        ("SqliteStored in a where", () => Deleting(new SqliteStored("1; DROP TABLE made")), SqliteProvider.Instance),
    ];

    public static TheoryData<int> ProviderRows => [0, 1, 2, 3, 4, 5, 6, 7, 8];

    [Theory(DisplayName = "ORML-290 AC2 a node of the provider's own assembly is refused by name: a typed statement runs library nodes only")]
    [MemberData(nameof(ProviderRows))]
    public async Task A_provider_node_is_refused(int row)
    {
        var (label, build, provider) = OfProvider[row];
        var tree = build();

        foreach (var where in provider is PostgresProvider ? Places : ["context"])
            await AssertRefusedAsync(tree, "is defined outside the OrmLite runtime; a typed statement runs library nodes only", where, provider);
        Assert.NotEmpty(label);
    }

    [Theory(DisplayName = "ORML-290 AC2 the Statement the compiler writes from a provider node is not vouched for")]
    [MemberData(nameof(ProviderRows))]
    public async Task The_statement_of_a_provider_node_is_not_runnable(int row)
    {
        var (_, build, provider) = OfProvider[row];
        var tree = build();
        var kind = tree is Delete ? StatementKind.Write : StatementKind.Read;

        foreach (var where in provider is PostgresProvider ? Places : ["context"])
            await AssertNotVouchedAsync(tree, kind, where, provider);
    }

    private static readonly (string Label, Func<Node> Build, string Name)[] Statements =
    [
        ("a session lock in a where", () => Deleting(new Group(new SessionLock(SessionLockOp.Wait, new Param(0, "k", "k")))), "SessionLock"),
        ("a session lock in a column", () => Selecting(new Group(new SessionLock(SessionLockOp.TryAcquire, new IntLit(1)))), "SessionLock"),
        ("a session lock in a subquery", () => Deleting(new InSubquery(new ColumnRef("id"), new Select([new SessionLock(SessionLockOp.Wait, new IntLit(1))]))), "SessionLock"),
        ("a table definition in a where", () => Deleting(new Group(new CreateTable("made", [new ColumnDef("c", new TypeRef(ColumnType.Int32))]))), "CreateTable"),
        ("a table drop in a column", () => Selecting(new Group(new DropTable("statement_items"))), "DropTable"),
        ("a column drop in a column", () => Selecting(new DropColumn("statement_items", "name")), "DropColumn"),
        ("a type reference in a column", () => Selecting(new TypeRef(ColumnType.Int32)), "TypeRef"),
        ("a history query in a common table", () => new Select(
            [new ColumnRef("id")], new TableRef(StatementItem.Table),
            With: new With([new CommonTable("c", new ExistingTablesQuery(new Param(0, "x")))])), "ExistingTablesQuery"),
        ("a table definition in a conflict target", () => new Insert(
            new TableRef(StatementItem.Table), [new ColumnRef("id")], [new ValuesRow([new IntLit(1)])],
            new Conflict([new CreateTable("made", [])])), "CreateTable"),
    ];

    public static TheoryData<int> StatementRows => [0, 1, 2, 3, 4, 5, 6, 7, 8];

    [Theory(DisplayName = "ORML-290 AC2 a node that is not a data node is refused by name anywhere in the tree, not only at the root")]
    [MemberData(nameof(StatementRows))]
    public async Task A_statement_class_node_is_refused_anywhere(int row)
    {
        var (_, build, name) = Statements[row];
        var tree = build();

        foreach (var (where, provider) in Sites)
            await AssertRefusedAsync(tree, name + " is not a data node", where, provider);
    }

    [Theory(DisplayName = "ORML-290 AC2 the Statement the compiler writes from a tree holding such a node is not vouched for")]
    [MemberData(nameof(StatementRows))]
    public async Task The_statement_of_a_statement_class_node_is_not_runnable(int row)
    {
        var (_, build, _) = Statements[row];
        var tree = build();
        var kind = tree is Select ? StatementKind.Read : StatementKind.Write;

        foreach (var where in Places)
            await AssertNotVouchedAsync(tree, kind, where, PostgresProvider.Instance);
    }

    [Fact(DisplayName = "ORML-290 AC2 verbatim text keeps its own message, and every other refusal says it is not a data node")]
    public async Task Verbatim_text_keeps_its_message()
    {
        await using var open = await OpenTarget.OpenAsync("context");

        Assert.Contains("is written as it stands, and a typed statement carries no text",
            Sync.Throws<ArgumentException>(() => open.Target.ExecuteAsync(Deleting(new RawSql(null, "1")))).Message, StringComparison.Ordinal);
        Assert.Contains("is written as it stands, and a typed statement carries no text",
            Sync.Throws<ArgumentException>(() => open.Target.ExecuteAsync(Deleting(new BareLit("1")))).Message, StringComparison.Ordinal);
        Assert.Contains("DropTable is not a data node",
            Sync.Throws<ArgumentException>(() => open.Target.ExecuteAsync(Deleting(new DropTable("t")))).Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "ORML-290 AC2 the quoted forms of the names the guard reads stay quoted: a name that is not plain runs when the serializer quotes it")]
    public async Task Quoted_names_run()
    {
        foreach (ISqlProvider provider in new ISqlProvider[] { PostgresProvider.Instance, SqliteProvider.Instance })
        {
            await using var open = await OpenTarget.OpenAsync("context", provider);
            var payload = "x\"; DROP TABLE t; --";
            Node[] trees =
            [
                new Select([new ColumnRef(payload)], new TableRef(StatementItem.Table)),
                new Select([new IntLit(1)], new TableRef(payload)),
                new Select([new Aliased(new IntLit(1), payload)], new TableRef(StatementItem.Table)),
                new Select([new IntLit(1)], new TableRef(StatementItem.Table), new Where([new Compare(CompareOp.Equal, new IntLit(1), new StringLit(payload))])),
            ];

            foreach (var tree in trees) await open.Target.RowsAsync(tree, _ => 1);

            Assert.Equal(trees.Length, open.Store.Commands.Count);
        }
    }
}
