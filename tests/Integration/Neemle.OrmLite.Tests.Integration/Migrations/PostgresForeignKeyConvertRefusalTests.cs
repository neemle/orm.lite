using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Npgsql;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

// ORML-433, ORML-426 and ORML-425 on a real PostgreSQL (design: F9 ADR 7d7cc616): converting a key's delete action
// rewrites the key from its columns and actions, so a key made outside the library that carries what that cannot write
// (MATCH FULL, DEFERRABLE, NOT VALID, ON UPDATE SET DEFAULT) is refused by name and left as it was, a plain key still
// converts, a conversion that changes nothing refuses nothing, and the update action the conversion carries is ignored.
public sealed class PostgresForeignKeyConvertRefusalTests
{
    private const string Setup =
        "CREATE TABLE parent(id bigint PRIMARY KEY, id2 bigint, UNIQUE(id, id2));"
        + "CREATE TABLE child(a bigint, b bigint);";

    private static MigrationContribution Converting(string version, Node node) =>
        MigrationContribution.Of(version, Reversibility.Reversible, []) with
        {
            Nodes = target => new MigrationBuilder(target).Add(node).Nodes,
        };

    private static Node Convert(string target = "CASCADE", string onUpdate = "NO ACTION") =>
        ForeignKeyActionDdl.Up("child", "fk", ["a", "b"], "parent", ["id", "id2"], target, "NO ACTION", onUpdate);

    private static async Task<(string Delete, string Update, string Match, bool Deferrable, bool Validated)> KeyAsync(
        string database)
    {
        await using var connection = new NpgsqlConnection(database);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            "SELECT confdeltype::text, confupdtype::text, confmatchtype::text, condeferrable, convalidated "
            + "FROM pg_constraint WHERE conname = 'fk'", connection);
        await using var reader = await command.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        return (
            reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetBoolean(3), reader.GetBoolean(4));
    }

    private static async Task<string> CreateAsync(PostgresServer server, string key)
    {
        var database = await server.CreateDatabaseAsync();
        await PostgresServer.ExecAsync(database, Setup);
        await PostgresServer.ExecAsync(
            database, "ALTER TABLE child ADD CONSTRAINT fk FOREIGN KEY (a, b) REFERENCES parent(id, id2) " + key);
        return database;
    }

    private static async Task<PostgresException> RefusedAsync(string database, Node convert)
    {
        await using var source = NpgsqlDataSource.Create(database);
        var error = await Assert.ThrowsAnyAsync<Exception>(
            () => MigrationRunner.RunAsync(source, PostgresProvider.Instance, [Converting("0001_convert", convert)]));
        for (var inner = error; inner is not null; inner = inner.InnerException)
            if (inner is PostgresException refusal) return refusal;
        throw error;
    }

    private static async Task ConvertAsync(string database, Node convert)
    {
        await using var source = NpgsqlDataSource.Create(database);
        await MigrationRunner.RunAsync(source, PostgresProvider.Instance, [Converting("0001_convert", convert)]);
    }

    [SkippableTheory(DisplayName = "a key made outside the library with something a rewrite cannot write "
        + "is refused by name and unchanged")]
    [InlineData("MATCH FULL ON UPDATE CASCADE DEFERRABLE INITIALLY DEFERRED", "f")]
    [InlineData("MATCH FULL", "f")]
    [InlineData("DEFERRABLE", "s")]
    [InlineData("DEFERRABLE INITIALLY DEFERRED", "s")]
    public async Task A_key_with_match_or_deferrable_is_refused_and_unchanged(string key, string match)
    {
        await using var server = PostgresServer.Require();
        var database = await CreateAsync(server, key);
        var before = await KeyAsync(database);

        var refusal = await RefusedAsync(database, Convert());

        Assert.Equal("P0001", refusal.SqlState);
        Assert.Contains("foreign key fk of table child", refusal.MessageText, StringComparison.Ordinal);
        Assert.Contains("MATCH FULL, DEFERRABLE or NOT VALID", refusal.MessageText, StringComparison.Ordinal);
        Assert.Equal(match, before.Match);
        Assert.Equal(before, await KeyAsync(database));
    }

    [SkippableFact(DisplayName = "a NOT VALID key made outside the library is refused by name and unchanged")]
    public async Task A_not_valid_key_is_refused_and_unchanged()
    {
        await using var server = PostgresServer.Require();
        var database = await server.CreateDatabaseAsync();
        await PostgresServer.ExecAsync(
            database, Setup + "INSERT INTO parent VALUES (1, 1); INSERT INTO child VALUES (1, 1);");
        await PostgresServer.ExecAsync(
            database, "ALTER TABLE child ADD CONSTRAINT fk FOREIGN KEY (a, b) REFERENCES parent(id, id2) NOT VALID");
        var before = await KeyAsync(database);

        var refusal = await RefusedAsync(database, Convert());

        Assert.False(before.Validated);
        Assert.Equal("P0001", refusal.SqlState);
        Assert.Contains("foreign key fk of table child", refusal.MessageText, StringComparison.Ordinal);
        Assert.Contains("MATCH FULL, DEFERRABLE or NOT VALID", refusal.MessageText, StringComparison.Ordinal);
        Assert.Equal(before, await KeyAsync(database));
    }

    [SkippableFact(DisplayName = "a key with ON UPDATE SET DEFAULT is refused by name and unchanged, "
        + "not rewritten to NO ACTION")]
    public async Task An_update_set_default_key_is_refused_and_unchanged()
    {
        await using var server = PostgresServer.Require();
        var database = await CreateAsync(server, "ON UPDATE SET DEFAULT");
        var before = await KeyAsync(database);

        var refusal = await RefusedAsync(database, Convert());

        Assert.Equal("d", before.Update);
        Assert.Equal("P0001", refusal.SqlState);
        Assert.Contains("foreign key fk of table child", refusal.MessageText, StringComparison.Ordinal);
        Assert.Contains("ON UPDATE action is SET DEFAULT", refusal.MessageText, StringComparison.Ordinal);
        Assert.Equal(before, await KeyAsync(database));
    }

    [SkippableFact(DisplayName = "a plain key made outside the library still converts and keeps its update action")]
    public async Task A_plain_key_still_converts()
    {
        await using var server = PostgresServer.Require();
        var database = await CreateAsync(server, "ON UPDATE CASCADE");

        await ConvertAsync(database, Convert());

        Assert.Equal(("c", "c", "s", false, true), await KeyAsync(database));
    }

    [SkippableFact(DisplayName = "a conversion whose delete action is already the target refuses and "
        + "changes nothing, whatever the key carries")]
    public async Task A_conversion_that_changes_nothing_refuses_nothing()
    {
        await using var server = PostgresServer.Require();
        var database = await CreateAsync(server, "MATCH FULL ON DELETE CASCADE ON UPDATE SET DEFAULT DEFERRABLE");
        var before = await KeyAsync(database);

        await ConvertAsync(database, Convert());

        Assert.Equal(("c", "d", "f", true, true), before);
        Assert.Equal(before, await KeyAsync(database));
    }

    [SkippableFact(DisplayName = "the update action a conversion carries is ignored: onUpdate RESTRICT "
        + "on an ON UPDATE CASCADE key leaves CASCADE")]
    public async Task The_carried_update_action_is_ignored()
    {
        await using var server = PostgresServer.Require();
        var database = await CreateAsync(server, "ON UPDATE CASCADE");

        await ConvertAsync(database, Convert(onUpdate: "RESTRICT"));

        Assert.Equal(("c", "c", "s", false, true), await KeyAsync(database));
    }
}
