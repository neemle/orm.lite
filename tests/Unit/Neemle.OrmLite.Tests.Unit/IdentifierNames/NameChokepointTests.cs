using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.IdentifierNames;

public sealed class NameChokepointTests
{
    private static readonly string Kept = new('n', 63);

    private static readonly string Long = new('n', 64);

    private static Statement Compile(Node tree, ISqlProvider provider, StatementKind kind = StatementKind.Ddl) =>
        StatementCompiler.Compile(tree, provider, kind);

    private static (string Kind, string Name, int Bytes, int Limit) Refused(Node tree, StatementKind kind)
    {
        var refusal = Assert.Throws<IdentifierTooLongException>(() => Compile(tree, PostgresProvider.Instance, kind));
        return (refusal.Kind, refusal.Name, refusal.Bytes, refusal.Limit);
    }

    public static TheoryData<StatementKind> Kinds => new() { StatementKind.Ddl, StatementKind.Write };

    [Theory(DisplayName = "a runnable root over the limit is refused by the compiler whatever the kind asked for")]
    [MemberData(nameof(Kinds))]
    public void A_runnable_root_is_refused_whatever_its_kind(StatementKind kind)
    {
        Assert.Equal(("table", Long, 64, 63), Refused(new Delete(new TableRef(Long)), kind));
        Assert.Contains(Kept, Compile(new Delete(new TableRef(Kept)), PostgresProvider.Instance, kind).Text,
            StringComparison.Ordinal);
    }

    [Theory(DisplayName = "a root that does not run is walked: its own name and a name under it are refused")]
    [MemberData(nameof(Kinds))]
    public void A_root_that_does_not_run_is_walked(StatementKind kind)
    {
        var script = new Script(NodeList.Of([new DropTable("t"), new DropIndex(Long)]));

        Assert.Equal(("table", Long, 64, 63), Refused(new DropTable(Long), kind));
        Assert.Equal(("index", Long, 64, 63), Refused(script, kind));
        Assert.Contains(Kept, Compile(new DropTable(Kept), PostgresProvider.Instance, kind).Text,
            StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the text rule comes before the length rule on a root that does not run")]
    public void The_text_rule_comes_first()
    {
        var refusal = Assert.Throws<ArgumentException>(
            () => Compile(new DropTable(Long + "\0"), PostgresProvider.Instance));

        Assert.Equal("DropTable.table", refusal.ParamName);
    }

    [Fact(DisplayName = "SQLite states no limit, so no root is refused for the length of a name")]
    public void Sqlite_refuses_no_length()
    {
        Assert.Contains(Long, Compile(new DropTable(Long), SqliteProvider.Instance).Text, StringComparison.Ordinal);
        Assert.Contains(Long, Compile(new Delete(new TableRef(Long)), SqliteProvider.Instance).Text,
            StringComparison.Ordinal);
    }
}
