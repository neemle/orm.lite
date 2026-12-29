using System.Text;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.RunStatement;

// ORML-376 AC1: a typed data statement that names an identifier over the byte limit of the provider is refused before
// any command, in the Node form of the context and of the unit of work and in StatementCompiler.Compile. The check
// rides the one walk of StatementShape.Inspect (NameRules.Written names what each node writes quoted).
public sealed class TypedStatementIdentifierLimitTests
{
    private static readonly string[] Members =
    [
        "TableRef.Table", "TableRef.Alias", "ColumnRef.Column", "AliasRef.Alias", "Aliased.Alias", "CommonTable.Table",
        "Star.Qualifier", "OrderTerm.Collation", "InsertData.Table", "DeleteData.Table", "DeleteData.Column",
    ];

    // A bare name (an alias written beside the table or a column) must be a plain ASCII name; the others are quoted.
    private static readonly HashSet<string> Plain = ["TableRef.Alias", "AliasRef.Alias"];

    private static readonly Dictionary<string, string> Kinds = new()
    {
        ["TableRef.Table"] = "table", ["TableRef.Alias"] = "alias", ["ColumnRef.Column"] = "column",
        ["AliasRef.Alias"] = "alias", ["Aliased.Alias"] = "alias", ["CommonTable.Table"] = "common table expression",
        ["Star.Qualifier"] = "alias", ["OrderTerm.Collation"] = "collation", ["InsertData.Table"] = "table",
        ["DeleteData.Table"] = "table", ["DeleteData.Column"] = "column",
    };

    private static readonly ColumnRef A = new("a");

    private static Select Read(Node column, TableRef? from = null, OrderBy? order = null, With? with = null) =>
        new([column], from ?? new TableRef("t"), OrderBy: order, With: with);

    public static TheoryData<string> All() => [.. Members];

    public static TheoryData<string> Quoted() => [.. Members.Where(m => !Plain.Contains(m))];

    private static Node Tree(string member, string name) => member switch
    {
        "TableRef.Table" => new Delete(new TableRef(name)),
        "TableRef.Alias" => Read(A, new TableRef("t", name)),
        "ColumnRef.Column" => Read(new ColumnRef(name)),
        "AliasRef.Alias" => Read(new AliasRef(name)),
        "Aliased.Alias" => Read(new Aliased(A, name)),
        "CommonTable.Table" => Read(A, with: new With([new CommonTable(name, Read(A))])),
        "Star.Qualifier" => Read(new Star(name)),
        "OrderTerm.Collation" => Read(A, order: new OrderBy([new OrderTerm(A, false, Collation: name)])),
        "InsertData.Table" => new InsertData(name, [A], [new DataRow([new IntLit(1)])]),
        "DeleteData.Table" => new DeleteData(name, "a", [new IntLit(1)]),
        "DeleteData.Column" => new DeleteData("t", name, [new IntLit(1)]),
        _ => throw new ArgumentOutOfRangeException(nameof(member)),
    };

    private static StatementKind KindOf(Node tree) => tree is Select ? StatementKind.Read : StatementKind.Write;

    private static string Bytes(int count) => new('n', count);

    private static string Wide(int bytes) => new string('é', bytes / 2) + (bytes % 2 == 1 ? "x" : string.Empty);

    private static void AssertRefused(IdentifierTooLongException refusal, string member, string name, int bytes)
    {
        Assert.Equal(("postgres", Kinds[member], name, bytes, 63),
            (refusal.Provider, refusal.Kind, refusal.Name, refusal.Bytes, refusal.Limit));
    }

    [Theory(DisplayName = "ORML-376 StatementCompiler.Compile refuses a name of 64 bytes in every member, and keeps "
        + "63 bytes")]
    [MemberData(nameof(All))]
    public void Compile_holds_every_member_to_the_limit(string member)
    {
        var long64 = Bytes(64);
        var tree = Tree(member, long64);

        var refusal = Assert.Throws<IdentifierTooLongException>(
            () => StatementCompiler.Compile(tree, PostgresProvider.Instance, KindOf(tree)));
        var kept = Tree(member, Bytes(63));

        AssertRefused(refusal, member, long64, 64);
        Assert.Contains(Bytes(63), StatementCompiler.Compile(kept, PostgresProvider.Instance, KindOf(kept)).Text,
            StringComparison.Ordinal);
    }

    [Theory(DisplayName = "ORML-376 the limit counts UTF-8 bytes: 32 two-byte letters are refused, 31 and one more "
        + "byte are kept")]
    [MemberData(nameof(Quoted))]
    public void Compile_counts_bytes_not_characters(string member)
    {
        var wide = Wide(64);
        var fits = Wide(63);
        Assert.Equal(64, Encoding.UTF8.GetByteCount(wide));
        Assert.Equal(63, Encoding.UTF8.GetByteCount(fits));
        var tree = Tree(member, wide);

        var refusal = Assert.Throws<IdentifierTooLongException>(
            () => StatementCompiler.Compile(tree, PostgresProvider.Instance, KindOf(tree)));

        AssertRefused(refusal, member, wide, 64);
        var kept = Tree(member, fits);
        Assert.NotEmpty(StatementCompiler.Compile(kept, PostgresProvider.Instance, KindOf(kept)).Text);
    }

    [Theory(DisplayName = "ORML-376 the Node form of the context and of the unit of work refuses it before any "
        + "command")]
    [MemberData(nameof(All))]
    public async Task The_node_form_refuses_before_a_command(string member)
    {
        var long64 = Bytes(64);
        var tree = Tree(member, long64);
        foreach (var where in new[] { "context", "unit" })
        {
            await using var open = await OpenTarget.OpenAsync(where, PostgresProvider.Instance);
            open.Store.Answer(1);

            var refusal = Sync.Throws<IdentifierTooLongException>(() =>
                tree is Select ? open.Target.ScalarAsync<int>(tree) : open.Target.ExecuteAsync(tree));

            AssertRefused(refusal, member, long64, 64);
            Assert.Empty(open.Store.Commands);
        }
    }

    [Theory(DisplayName = "ORML-376 SQLite states no limit: a name of 200 bytes compiles in every member")]
    [MemberData(nameof(All))]
    public void Sqlite_states_no_limit(string member)
    {
        var tree = Tree(member, Bytes(200));

        var statement = StatementCompiler.Compile(tree, SqliteProvider.Instance, KindOf(tree));

        Assert.Contains(Bytes(200), statement.Text, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "ORML-376 the longest name of the tree is the one refused, wherever it stands")]
    public void The_longest_name_is_the_one_named()
    {
        var tree = new Delete(new TableRef(Bytes(64)), new Where([new IsNull(new ColumnRef(Bytes(70)))]));

        var refusal = Assert.Throws<IdentifierTooLongException>(
            () => StatementCompiler.Compile(tree, PostgresProvider.Instance, StatementKind.Write));

        Assert.Equal(("column", Bytes(70), 70), (refusal.Kind, refusal.Name, refusal.Bytes));
    }

    [Fact(DisplayName = "ORML-376 the longest name is the one with the most bytes, not the most characters")]
    public void The_longest_name_is_longest_in_bytes()
    {
        var wide = Wide(64);
        var tree = new Delete(new TableRef(Bytes(40)), new Where([new IsNull(new ColumnRef(wide))]));

        var refusal = Assert.Throws<IdentifierTooLongException>(
            () => StatementCompiler.Compile(tree, PostgresProvider.Instance, StatementKind.Write));

        Assert.Equal(("column", wide, 64), (refusal.Kind, refusal.Name, refusal.Bytes));
    }

    [Fact(DisplayName = "ORML-407 a compile of the Ddl kind is held to the limit as any other: 64 bytes are refused and "
        + "63 are written")]
    public void A_ddl_compile_is_checked_here()
    {
        var refusal = Assert.Throws<IdentifierTooLongException>(() => StatementCompiler.Compile(
            new Delete(new TableRef(Bytes(64))), PostgresProvider.Instance, StatementKind.Ddl));

        var statement = StatementCompiler.Compile(
            new Delete(new TableRef(Bytes(63))), PostgresProvider.Instance, StatementKind.Ddl);

        Assert.Equal(("table", Bytes(64), 64), (refusal.Kind, refusal.Name, refusal.Bytes));
        Assert.Contains(Bytes(63), statement.Text, StringComparison.Ordinal);
    }
}
