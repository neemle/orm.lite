using Microsoft.Data.Sqlite;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Sqlite;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

// ORML-433, ORML-426 and ORML-425 on a real SQLite file (design: F9 ADR 7d7cc616): converting a key's delete action
// rebuilds the table with the key written from its columns and actions, so a key made outside the library that carries
// what that cannot write (MATCH FULL, DEFERRABLE, ON UPDATE SET DEFAULT) is refused by name while planning and the
// stored table text stays as it was, a plain key still converts, a conversion that changes nothing refuses nothing,
// and the update action the conversion carries is ignored.
public sealed class SqliteForeignKeyConvertRefusalTests
{
    private const string Parent = "CREATE TABLE parent(id INTEGER PRIMARY KEY);";

    private static MigrationContribution Converting(string version, Node node) =>
        MigrationContribution.Of(version, Reversibility.Reversible, []) with
        {
            Nodes = target => new MigrationBuilder(target).Add(node).Nodes,
        };

    private static Node Convert(string onUpdate = "NO ACTION") =>
        ForeignKeyActionDdl.Up("child", "fk", ["parent_id"], "parent", ["id"], "CASCADE", "NO ACTION", onUpdate);

    private static string Child(string key) =>
        "CREATE TABLE child(id INTEGER PRIMARY KEY, parent_id INTEGER, CONSTRAINT fk FOREIGN KEY (parent_id) "
        + "REFERENCES parent(id) " + key + ");";

    private static async Task<string> CreateAsync(SqliteFiles files, string key)
    {
        var path = files.Path("convert.db");
        await using var connection = new SqliteConnection("Data Source=" + path + ";Pooling=False");
        await connection.OpenAsync();
        await SqliteFiles.ExecAsync(connection, Parent + Child(key));
        return path;
    }

    private static async Task<string> TableTextAsync(string path)
    {
        await using var connection = new SqliteConnection("Data Source=" + path + ";Pooling=False");
        await connection.OpenAsync();
        var sql = await SqliteFiles.ScalarAsync(connection, "SELECT sql FROM sqlite_master WHERE name = 'child'");
        return (string)sql!;
    }

    private static Task RunAsync(string path, Node convert)
    {
        var options = new OrmLiteOptions { Provider = "sqlite", Path = path };
        var source = SqliteProviderFactory.Instance.CreateDataSource(options, DbLaneKind.Request);
        var provider = SqliteProviderFactory.Instance.CreateProvider(options);
        return MigrationRunner.RunAsync(source, provider, [Converting("0001_convert", convert)]);
    }

    [Theory(DisplayName = "a key made outside the library with something a rewrite cannot write "
        + "is refused by name and unchanged")]
    [InlineData("MATCH FULL ON UPDATE CASCADE DEFERRABLE INITIALLY DEFERRED", "MATCH")]
    [InlineData("MATCH FULL", "MATCH")]
    [InlineData("DEFERRABLE", "DEFERRABLE")]
    [InlineData("DEFERRABLE INITIALLY DEFERRED", "DEFERRABLE")]
    public async Task A_key_with_match_or_deferrable_is_refused_and_unchanged(string key, string property)
    {
        using var files = new SqliteFiles();
        var path = await CreateAsync(files, key);
        var before = await TableTextAsync(path);

        var refusal = await Assert.ThrowsAnyAsync<NotSupportedException>(() => RunAsync(path, Convert()));

        Assert.Contains("'child'", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("'fk'", refusal.Message, StringComparison.Ordinal);
        Assert.Contains(property, refusal.Message, StringComparison.Ordinal);
        Assert.Equal(before, await TableTextAsync(path));
    }

    [Fact(DisplayName = "a key with ON UPDATE SET DEFAULT is refused naming the table and the key, and unchanged")]
    public async Task An_update_set_default_key_is_refused_and_unchanged()
    {
        using var files = new SqliteFiles();
        var path = await CreateAsync(files, "ON UPDATE SET DEFAULT");
        var before = await TableTextAsync(path);

        var refusal = await Assert.ThrowsAnyAsync<NotSupportedException>(() => RunAsync(path, Convert()));

        Assert.Contains("'child'", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("'fk'", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("SET DEFAULT", refusal.Message, StringComparison.Ordinal);
        Assert.Equal(before, await TableTextAsync(path));
    }

    [Fact(DisplayName = "a plain key made outside the library still converts and keeps its update action")]
    public async Task A_plain_key_still_converts()
    {
        using var files = new SqliteFiles();
        var path = await CreateAsync(files, "ON UPDATE CASCADE NOT DEFERRABLE");

        await RunAsync(path, Convert());

        var text = await TableTextAsync(path);
        Assert.Contains("ON UPDATE CASCADE ON DELETE CASCADE", text, StringComparison.Ordinal);
        Assert.DoesNotContain("MATCH", text, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a conversion whose delete action is already the target refuses and "
        + "changes nothing for a MATCH FULL key")]
    public async Task A_conversion_that_changes_nothing_refuses_nothing()
    {
        using var files = new SqliteFiles();
        var path = await CreateAsync(files, "MATCH FULL ON DELETE CASCADE DEFERRABLE");
        var before = await TableTextAsync(path);

        await RunAsync(path, Convert());

        Assert.Equal(before, await TableTextAsync(path));
    }

    [Fact(DisplayName = "the update action a conversion carries is ignored: onUpdate RESTRICT "
        + "on an ON UPDATE CASCADE key leaves CASCADE")]
    public async Task The_carried_update_action_is_ignored()
    {
        using var files = new SqliteFiles();
        var path = await CreateAsync(files, "ON UPDATE CASCADE");

        await RunAsync(path, Convert("RESTRICT"));

        var text = await TableTextAsync(path);
        Assert.Contains("ON UPDATE CASCADE ON DELETE CASCADE", text, StringComparison.Ordinal);
        Assert.DoesNotContain("RESTRICT", text, StringComparison.Ordinal);
    }

    private static async Task<string> CreateInlineAsync(SqliteFiles files, string clauses)
    {
        var path = files.Path("inline.db");
        await using var connection = new SqliteConnection("Data Source=" + path + ";Pooling=False");
        await connection.OpenAsync();
        await SqliteFiles.ExecAsync(
            connection,
            Parent + "CREATE TABLE child(id INTEGER PRIMARY KEY, parent_id INTEGER CONSTRAINT fk REFERENCES parent(id) "
            + clauses + ");");
        return path;
    }

    [Fact(DisplayName = "a named key a column declares inline is refused by name, not skipped, and unchanged")]
    public async Task A_named_inline_key_is_refused_and_unchanged()
    {
        using var files = new SqliteFiles();
        var path = await CreateInlineAsync(files, "");
        var before = await TableTextAsync(path);

        var refusal = await Assert.ThrowsAnyAsync<NotSupportedException>(() => RunAsync(path, Convert()));

        Assert.Contains("'child'", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("'fk'", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("inline", refusal.Message, StringComparison.Ordinal);
        Assert.Equal(before, await TableTextAsync(path));
    }

    [Fact(DisplayName = "a named inline key already at the target passes through and changes nothing")]
    public async Task An_inline_key_at_the_target_passes_through()
    {
        using var files = new SqliteFiles();
        var path = await CreateInlineAsync(files, "ON DELETE CASCADE");
        var before = await TableTextAsync(path);

        await RunAsync(path, Convert());

        Assert.Equal(before, await TableTextAsync(path));
    }
}
