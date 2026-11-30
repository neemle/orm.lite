using Neemle.OrmLite.Nodes;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration;

// ORML-181 on a real database: the qualifier of a Star names the table the FROM clause quotes, so a mixed-case table, a
// table whose name holds a double quote and a plain lowercase alias all read their rows (PostgreSQL folds an unquoted
// Mixed to mixed and answers 42P01 for the first).
public abstract class StarQualifierSuite<TDatabase>(TDatabase database) where TDatabase : Database
{
    private OrmContext Db => database.Context;

    private async Task<List<long>> IdsAsync(Node tree)
    {
        var statement = StatementCompiler.Compile(tree, Db.Provider, StatementKind.Read);
        await using var connection = await Db.DataSource.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = statement.Text;
        await using var reader = await command.ExecuteReaderAsync();
        var ids = new List<long>();
        while (await reader.ReadAsync()) ids.Add(Convert.ToInt64(reader.GetValue(reader.GetOrdinal("id"))));
        ids.Sort();
        return ids;
    }

    private async Task CreateAsync(string quotedTable)
    {
        await database.ExecuteAsync($"CREATE TABLE IF NOT EXISTS {quotedTable} (id bigint PRIMARY KEY, name text NOT NULL)");
        await database.ExecuteAsync($"INSERT INTO {quotedTable} (id, name) SELECT 1, 'one' WHERE NOT EXISTS (SELECT 1 FROM {quotedTable})");
        await database.ExecuteAsync($"INSERT INTO {quotedTable} (id, name) SELECT 2, 'two' WHERE (SELECT count(*) FROM {quotedTable}) < 2");
    }

    [SkippableFact]
    public async Task A_star_qualified_by_a_mixed_case_table_reads_its_rows()
    {
        database.RequireAvailable();
        await CreateAsync("\"Mixed\"");

        var ids = await IdsAsync(new Select([new Star("Mixed")], new TableRef("Mixed")));

        Assert.Equal(new long[] { 1, 2 }, ids);
    }

    [SkippableFact]
    public async Task A_double_quote_in_the_qualifier_reaches_the_server_as_one_identifier()
    {
        database.RequireAvailable();
        await CreateAsync("\"a\"\"b\"");

        var ids = await IdsAsync(new Select([new Star("a\"b")], new TableRef("a\"b")));

        Assert.Equal(new long[] { 1, 2 }, ids);
    }

    [SkippableFact]
    public async Task A_plain_lowercase_alias_star_still_reads_through_its_alias()
    {
        database.RequireAvailable();
        await CreateAsync("\"Mixed\"");

        var ids = await IdsAsync(new Select([new Star("o")], new TableRef("Mixed", "o")));

        Assert.Equal(new long[] { 1, 2 }, ids);
    }
}

public sealed class SqliteStarQualifierTests(SqliteDatabase database)
    : StarQualifierSuite<SqliteDatabase>(database), IClassFixture<SqliteDatabase>;

public sealed class PostgresStarQualifierTests(PostgresDatabase database)
    : StarQualifierSuite<PostgresDatabase>(database), IClassFixture<PostgresDatabase>;
