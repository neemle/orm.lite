using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Xunit.Abstractions;

namespace Neemle.OrmLite.Tests.Integration.RunStatement;

public sealed class PostgresStatementLimitTests(ITestOutputHelper output) : StatementLimitSuite("postgres", output)
{
    [SkippableFact(DisplayName = "ORML-377 an execute statement inside another is refused, and execute statements beside each other run")]
    public async Task A_nested_execute_is_refused_and_sibling_executes_run()
    {
        await using var run = await RunDatabase.OpenAsync("postgres");

        Refused(new PgExecuteStatement(Drop("t")));
        Refused(new PgBlock("t", NodeList.Empty, [Drop("t")]));

        var siblings = new PgBlock("t", NodeList.Empty, [Drop("a"), Drop("b")]);
        var text = Compile(new PgBlock("t", NodeList.Empty, [siblings, Drop(RunItem.Table)]));
        Assert.Equal(0, await run.CountAsync());
        await using (var connection = run.Raw())
        {
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = text;
            await command.ExecuteNonQueryAsync();
        }
        await Assert.ThrowsAsync<Npgsql.PostgresException>(() => run.CountAsync());
    }

    private static PgExecuteStatement Drop(string table) => new(new DropTable(table));

    private static string Compile(Node tree) =>
        StatementCompiler.Compile(tree, PostgresProvider.Instance, StatementKind.Ddl).Text;

    private static void Refused(Node inner)
    {
        var error = Assert.Throws<NotSupportedException>(() => Compile(new PgExecuteStatement(inner)));
        Assert.Equal("PgExecuteStatement cannot stand inside another PgExecuteStatement", error.Message);
    }
}
