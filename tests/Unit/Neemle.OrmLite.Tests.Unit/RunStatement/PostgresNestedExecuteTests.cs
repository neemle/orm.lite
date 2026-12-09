using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;

namespace Neemle.OrmLite.Tests.Unit.RunStatement;

public sealed class PostgresNestedExecuteTests
{
    private const string Refusal = "PgExecuteStatement cannot stand inside another PgExecuteStatement";

    [Fact(DisplayName = "ORML-377 an execute statement directly inside another is refused")]
    public void An_execute_inside_an_execute_is_refused()
    {
        Refused(new PgExecuteStatement(Drop("t")));
    }

    [Fact(DisplayName = "ORML-377 an execute statement inside another through a block is refused")]
    public void An_execute_inside_an_execute_through_a_block_is_refused()
    {
        Refused(new PgBlock("t", NodeList.Empty, [Drop("t")]));
    }

    [Fact(DisplayName = "ORML-377 execute statements beside each other compile")]
    public void Sibling_executes_compile()
    {
        var text = Compile(new PgIf(
            new BoolLit(true), [new PgBlock("t", NodeList.Empty, [Drop("a"), Drop("b")]), Drop("c")], NodeList.Empty));

        Assert.Contains("EXECUTE 'DROP TABLE IF EXISTS \"a\"'", text, StringComparison.Ordinal);
        Assert.Contains("EXECUTE 'DROP TABLE IF EXISTS \"b\"'", text, StringComparison.Ordinal);
        Assert.Contains("EXECUTE 'DROP TABLE IF EXISTS \"c\"'", text, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "ORML-377 one execute statement is written as before")]
    public void One_execute_is_written_as_before()
    {
        Assert.Equal("EXECUTE 'DROP TABLE IF EXISTS \"t\"'", Compile(Drop("t")));
    }

    private static PgExecuteStatement Drop(string table) => new(new DropTable(table));

    private static string Compile(Node tree) =>
        StatementCompiler.Compile(tree, PostgresProvider.Instance, StatementKind.Ddl).Text;

    private static void Refused(Node inner)
    {
        var error = Assert.Throws<NotSupportedException>(() => Compile(new PgExecuteStatement(inner)));
        Assert.Equal(Refusal, error.Message);
    }
}
