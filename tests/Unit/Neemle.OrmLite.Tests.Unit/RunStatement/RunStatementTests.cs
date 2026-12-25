using System.Data;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Sqlite;
using Neemle.OrmLite.Tests.Unit.Doubles;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.RunStatement;

/// <summary>
/// ORML-290 AC1 and AC3 on doubles: each of the six members, on a context and in a unit of work, over a Node and over a
/// Statement the library compiled, runs what it was given as written, on the right connection, and returns what the
/// database answered.
/// </summary>
public sealed class RunStatementTests
{
    public static TheoryData<string> Places => ["context", "unit"];

    private static Query<StatementItem> Items(OrmContext context) => StatementItem.Query(context);

    [Theory(DisplayName = "ORML-290 AC1 ExecuteAsync of a delete node runs its text with its values and returns the affected rows")]
    [MemberData(nameof(Places))]
    public async Task Execute_of_a_node_returns_the_affected_rows(string where)
    {
        await using var open = await OpenTarget.OpenAsync(where);
        open.Store.Answer(3);

        var affected = await open.Target.ExecuteAsync(StatementTrees.Delete());

        Assert.Equal(3, affected);
        var seen = Assert.Single(open.Store.Commands);
        Assert.Equal("DELETE FROM \"statement_items\" WHERE \"name\" = @p0", seen.Text);
        Assert.Equal("gone", seen.Values["p0"]);
    }

    [Theory(DisplayName = "ORML-290 AC1 ExecuteAsync of an update node runs the update")]
    [MemberData(nameof(Places))]
    public async Task Execute_of_an_update_node(string where)
    {
        await using var open = await OpenTarget.OpenAsync(where);
        open.Store.Answer(2);

        Assert.Equal(2, await open.Target.ExecuteAsync(StatementTrees.Update()));

        var seen = Assert.Single(open.Store.Commands);
        Assert.Equal("UPDATE \"statement_items\" SET \"rank\" = @p1 WHERE \"name\" = @p0", seen.Text);
        Assert.Equal(7, seen.Values["p1"]);
        Assert.Equal("a", seen.Values["p0"]);
    }

    [Theory(DisplayName = "ORML-290 AC1 ExecuteAsync of an insert node runs the insert")]
    [MemberData(nameof(Places))]
    public async Task Execute_of_an_insert_node(string where)
    {
        await using var open = await OpenTarget.OpenAsync(where);

        Assert.Equal(1, await open.Target.ExecuteAsync(StatementTrees.Insert()));

        var seen = Assert.Single(open.Store.Commands);
        Assert.Equal("INSERT INTO \"statement_items\" (\"id\", \"name\") VALUES (@p0, @p1)", seen.Text);
        Assert.Equal(StatementTrees.Id, seen.Values["p0"]);
    }

    [Theory(DisplayName = "ORML-290 AC1 ExecuteAsync of a data insert and a data delete node runs them")]
    [MemberData(nameof(Places))]
    public async Task Execute_of_the_data_nodes(string where)
    {
        await using var open = await OpenTarget.OpenAsync(where);

        await open.Target.ExecuteAsync(new InsertData("seed_rows", [new StringLit("k")], [new global::Neemle.OrmLite.Nodes.DataRow([new IntLit(1)])]));
        await open.Target.ExecuteAsync(new DeleteData("seed_rows", "k", [new IntLit(1)]));

        Assert.Equal(2, open.Store.Commands.Count);
        Assert.StartsWith("INSERT INTO \"seed_rows\"", open.Store.Commands[0].Text, StringComparison.Ordinal);
        Assert.StartsWith("DELETE FROM \"seed_rows\"", open.Store.Commands[1].Text, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "ORML-290 AC1 ExecuteAsync of the statement of Query.CompileDelete, CompileUpdate and CompilePurge runs it")]
    [MemberData(nameof(Places))]
    public async Task Execute_of_a_compiled_statement(string where)
    {
        await using var open = await OpenTarget.OpenAsync(where);
        var query = Items(open.Context);
        var delete = Items(open.Context).Where(i => i.Name == "x").CompileDelete();
        var update = Items(open.Context).Where(i => i.Name == "x").Set(i => i.Rank, 5).CompileUpdate();
        var purge = Items(open.Context).Where(i => i.Name == "x").CompilePurge();
        var purgeByKey = query.CompilePurge([StatementTrees.Id], null);
        open.Store.Answer(4).Answer(5).Answer(6).Answer(7);

        Assert.Equal(4, await open.Target.ExecuteAsync(delete));
        Assert.Equal(5, await open.Target.ExecuteAsync(update));
        Assert.Equal(6, await open.Target.ExecuteAsync(purge));
        Assert.Equal(7, await open.Target.ExecuteAsync(purgeByKey));

        Assert.Equal([delete.Text, update.Text, purge.Text, purgeByKey.Text], open.Store.Commands.Select(c => c.Text));
        Assert.StartsWith("UPDATE \"statement_items\" SET \"deleted_at\"", delete.Text, StringComparison.Ordinal);
        Assert.StartsWith("DELETE FROM \"statement_items\"", purge.Text, StringComparison.Ordinal);
        Assert.Equal(delete.Parameters.Select(p => p.Value), open.Store.Commands[0].Values.Values);
    }

    [Theory(DisplayName = "ORML-290 AC1 ScalarAsync converts the first value as Query.ScalarAsync does, and a NULL or no row is default")]
    [MemberData(nameof(Places))]
    public async Task Scalar_converts_the_first_value(string where)
    {
        await using var open = await OpenTarget.OpenAsync(where);
        open.Store.Answer(12L).Answer(12L).Answer("0b3f0000-0000-4000-8000-00000000000a").Answer("n").Answer("Ready")
            .Answer(DBNull.Value).Answer(null);
        var statement = StatementCompiler.Compile((Node)StatementTrees.Count(), open.Provider, StatementKind.Read);

        Assert.Equal(12L, await open.Target.ScalarAsync<long>(StatementTrees.Count()));
        Assert.Equal(12, await open.Target.ScalarAsync<int>(statement));
        Assert.Equal(Guid.Parse("0b3f0000-0000-4000-8000-00000000000a"), await open.Target.ScalarAsync<Guid>(StatementTrees.Count()));
        Assert.Equal("n", await open.Target.ScalarAsync<string>(statement));
        Assert.Equal(Phase.Ready, await open.Target.ScalarAsync<Phase>(StatementTrees.Count()));
        Assert.Null(await open.Target.ScalarAsync<string?>(StatementTrees.Count()));
        Assert.Equal(0, await open.Target.ScalarAsync<int>(statement));
        Assert.Equal(7, open.Store.Commands.Count);
        Assert.Equal("SELECT count(*) FROM \"statement_items\"", open.Store.Commands[0].Text);
    }

    [Theory(DisplayName = "ORML-290 AC1 ScalarAsync of a delete that returns a value gives the first returned value")]
    [MemberData(nameof(Places))]
    public async Task Scalar_of_a_write_that_returns(string where)
    {
        await using var open = await OpenTarget.OpenAsync(where);
        open.Store.Answer(StatementTrees.Id);

        var id = await open.Target.ScalarAsync<Guid>(StatementTrees.DeleteReturning());

        Assert.Equal(StatementTrees.Id, id);
        Assert.Equal("DELETE FROM \"statement_items\" WHERE \"name\" = @p0 RETURNING \"id\"", Assert.Single(open.Store.Commands).Text);
    }

    [Theory(DisplayName = "ORML-290 AC1 RowsAsync maps every row of a select, of a compiled select and of a write that returns")]
    [MemberData(nameof(Places))]
    public async Task Rows_map_every_row(string where)
    {
        await using var open = await OpenTarget.OpenAsync(where);
        var a = (Guid.Parse("00000000-0000-4000-8000-0000000000a1"), "a", 1);
        var b = (Guid.Parse("00000000-0000-4000-8000-0000000000b2"), "b", 2);
        Func<DataTable> table = () => FakeDatabase.Rows(
            [("id", a.Item1), ("name", a.Item2), ("rank", a.Item3), ("deleted_at", null)],
            [("id", b.Item1), ("name", b.Item2), ("rank", b.Item3), ("deleted_at", null)]);
        open.Store.Answer(table()).Answer(table()).Answer(FakeDatabase.Rows([("id", a.Item1)]));
        var compiled = Items(open.Context).Where(i => i.Name == "a").CompileSelect();

        var raw = await open.Target.RowsAsync(StatementTrees.Select(), StatementItem.Map);
        var viaStatement = await open.Target.RowsAsync(compiled, StatementItem.Map);
        var returned = await open.Target.RowsAsync(StatementTrees.DeleteReturning(), r => r.GetGuid(0));

        Assert.Equal(["a", "b"], raw.Select(r => r.Name));
        Assert.Equal([1, 2], viaStatement.Select(r => r.Rank));
        Assert.Equal([a.Item1], returned);
        Assert.Equal(compiled.Text, open.Store.Commands[1].Text);
    }

    [Fact(DisplayName = "ORML-290 AC1 a statement compiled for SQLite renders as SQLite and runs on a SQLite context")]
    public async Task Another_provider_renders_its_own_text()
    {
        await using var open = await OpenTarget.OpenAsync("context", SqliteProvider.Instance);
        var compiled = Items(open.Context).Where(i => i.Name == "x").CompilePurge();

        await open.Target.ExecuteAsync(compiled);
        await open.Target.ExecuteAsync(StatementTrees.Delete());

        Assert.Equal(compiled.Text, open.Store.Commands[0].Text);
        Assert.Equal("DELETE FROM \"statement_items\" WHERE \"name\" = @p0", open.Store.Commands[1].Text);
    }

    public enum Phase
    {
        Ready,
        Done,
    }
}
