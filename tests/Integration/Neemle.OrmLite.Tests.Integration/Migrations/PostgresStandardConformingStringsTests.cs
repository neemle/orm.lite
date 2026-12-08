using System.Data.Common;
using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Npgsql;
using NpgsqlTypes;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

// ORML-441 AC3: the real standard_conforming_strings on/off case, on the PostgreSQL 18 server of tests/compose.yaml
// (the postgres-18 service, ORMLITE_TEST_POSTGRES_18). PostgreSQL 19 refuses the off setting (SQLSTATE 0A000), so the
// server below 19 is the only place the server lexer's off behaviour can be run. The class never reads
// ORMLITE_TEST_POSTGRES: without the 18 variable it skips, and the CI gate (tests/integration-postgres-witness.txt)
// requires it to have run and passed on both .NET legs, so a missing variable in CI is a red step, not a skip.
// The oracles are written by the test and never by the library under test: the documents go in through a bound
// parameter built by System.Text.Json, the expected values come from those documents in memory, the expected index
// definition is the server's own deparse rule written out here, and the expected bytes of a literal come from the C#
// text.
public sealed class PostgresStandardConformingStringsTests
{
    private const string On = "on";
    private const string Off = "off";

    // Every key of the round-two attack set (it holds a backslash, a quote, both, a trailing backslash, a dollar tag,
    // line breaks and non-BMP text), plus the four the setting changes the meaning of when a plain literal is used.
    private static readonly string[] Keys = [.. new[] { "a\\b", "a'b", "a\\'b", "a\\" }
        .Concat(RoundTwoAttackKeys.Keys).Distinct(StringComparer.Ordinal)];

    // The setting is a startup option of every session the library's source opens (not a SET on one connection), so
    // the runner, the reconcile statement and the reads all run under it. Pooling is off: a session never carries the
    // setting to a connection that did not ask for it.
    private static string Under(string database, string setting) =>
        new NpgsqlConnectionStringBuilder(database)
        {
            Options = "-c standard_conforming_strings=" + setting,
            Pooling = false,
        }.ConnectionString;

    [SkippableFact(DisplayName = "ORML-441 AC3 the JSON-key index for a key with a backslash or a quote is created, "
        + "listed and read the same under standard_conforming_strings on and off (PostgreSQL 18)")]
    public async Task Json_key_index_is_the_same_under_standard_conforming_strings_on_and_off()
    {
        await using var server = PostgresServer.Require18();
        var documents = Documents();

        var on = await RunAsync(server, On, documents);
        var off = await RunAsync(server, Off, documents);

        Assert.Equal(on.Definitions, off.Definitions);
        Assert.Equal(on.Reads, off.Reads);
        Assert.Equal(Keys.Length, on.Definitions.Count);
    }

    // The setting only changes what a plain literal means, so on a server below 19 the library's literal must be ONE
    // value under both settings: the bytes the server holds for it are the bytes of the C# text.
    [SkippableFact(DisplayName = "ORML-441 AC3 the library's literal is the C# text, byte for byte, under "
        + "standard_conforming_strings on and off on a server below 19")]
    public async Task Server_below_19_accepts_off_and_the_library_literal_is_one_value()
    {
        await using var server = PostgresServer.Require18();
        var database = await server.CreateDatabaseAsync();
        await using var connection = new NpgsqlConnection(database);
        await connection.OpenAsync();

        var version = int.Parse(await ScalarAsync(connection, "SHOW server_version_num"), CultureInfo.InvariantCulture);
        Assert.InRange(version, 160000, 189999);

        foreach (var setting in new[] { On, Off })
        {
            await ScalarAsync(connection, "SET standard_conforming_strings TO " + setting);
            Assert.Equal(setting, await ScalarAsync(connection, "SHOW standard_conforming_strings"));

            foreach (var text in new[] { "a\\b", "a\\b'c\\", "\\", "\\'", "abc\\", "a'b", "plain", "\\n\\t\\\\" })
            {
                var literal = PostgresProvider.Instance.CreateSerializer().Fragment(new StringLit(text));
                var held = await ScalarAsync(connection, "SELECT encode(convert_to(" + literal + ", 'UTF8'), 'hex')");

                Assert.Equal(Hex(text), held);
            }
        }
    }

    // The control that makes the two cases above able to fail: on this server a hand-written PLAIN literal of a
    // backslash text means a different value under off than under on, and the library's literal means the same under
    // both. Without this difference the other cases would pass for any writer.
    [SkippableFact(DisplayName =
        "ORML-441 AC3 control: on this server a plain literal with a backslash changes meaning under off")]
    public async Task The_off_setting_changes_a_plain_literal_on_this_server()
    {
        await using var server = PostgresServer.Require18();
        var database = await server.CreateDatabaseAsync();
        await using var connection = new NpgsqlConnection(database);
        await connection.OpenAsync();
        const string plain = "SELECT encode(convert_to('a\\b', 'UTF8'), 'hex')";

        await ScalarAsync(connection, "SET standard_conforming_strings TO on");
        var withOn = await ScalarAsync(connection, plain);
        await ScalarAsync(connection, "SET standard_conforming_strings TO off");
        var withOff = await ScalarAsync(connection, plain);

        Assert.Equal(Hex("a\\b"), withOn);
        Assert.Equal(Hex("a\b"), withOff);
        Assert.NotEqual(withOn, withOff);
    }

    private sealed record Run(List<string> Definitions, List<string> Reads);

    // One database on the 18 server, every session of it under the setting: the index of every key is created on the
    // plain path (the runner) and on the reconcile path (one nested EXECUTE), listed through a reading session that
    // is the same for both settings, and read through the literal-key read of the query layer.
    private static async Task<Run> RunAsync(PostgresServer server, string setting,
        Dictionary<string, string>[] documents)
    {
        var database = await server.CreateDatabaseAsync();
        await using var source = NpgsqlDataSource.Create(Under(database, setting));
        await using var reader = NpgsqlDataSource.Create(Under(database, On));
        Assert.Equal(setting, await ShowAsync(source));
        Assert.Equal(On, await ShowAsync(reader));
        await PrepareAsync(source, documents);

        var run = new Run([], []);
        for (var i = 0; i < Keys.Length; i++) await GuardedKeyAsync(setting, (source, reader), documents, i, run);

        Assert.Equal(Keys.Length * 2L, await CountAsync(reader,
            "SELECT count(*) FROM pg_indexes WHERE tablename = 'docs' AND starts_with(indexname, 'ix_')"));
        return run;
    }

    // The table of documents (made by the runner, under the setting) and one document per key.
    private static async Task PrepareAsync(DbDataSource source, Dictionary<string, string>[] documents)
    {
        var provider = PostgresProvider.Instance;
        await MigrationRunner.ApplyAsync(source, provider,
            new MigrationBuilder(provider).CreateTable("docs", t => t
                .Column("id", ColumnType.Int64, false, true)
                .Column("doc", ColumnType.Json)).Nodes);
        for (var i = 0; i < documents.Length; i++) await InsertAsync(source, i, documents[i]);
    }

    // A failure of one key names the setting and the key, so a red run says which iteration and which key it was.
    private static async Task GuardedKeyAsync(string setting, (DbDataSource Source, DbDataSource Reader) sources,
        Dictionary<string, string>[] documents, int i, Run run)
    {
        try
        {
            await OneKeyAsync(sources.Source, sources.Reader, documents, i, run);
        }
        catch (Exception error) when (error is Xunit.Sdk.XunitException or PostgresException)
        {
            throw new Xunit.Sdk.XunitException(
                "[standard_conforming_strings=" + setting + ", key #" + i + "] " + error.Message, error);
        }
    }

    private static async Task OneKeyAsync(DbDataSource source, DbDataSource reader,
        Dictionary<string, string>[] documents, int i, Run run)
    {
        var provider = PostgresProvider.Instance;
        var key = Keys[i];
        var plain = "ix_p_" + i;
        await MigrationRunner.ApplyAsync(source, provider,
            new MigrationBuilder(provider).CreateIndex(plain, "docs", IndexTerm.JsonKeyOf("doc", key)).Nodes);
        var plainDefinition = await DefinitionAsync(reader, plain);
        Assert.Contains(plain + " ", await PlanAsync(reader, Select(key, i)));

        var reconciled = "ix_r_" + i;
        await MigrationRunner.ApplyAsync(source, provider, [Reconcile(reconciled, key)]);
        var reconciledDefinition = await DefinitionAsync(reader, reconciled);

        // the same index twice, once per path, and the server holds the key the C# text names
        Assert.Equal(plainDefinition, reconciledDefinition.Replace(reconciled, plain, StringComparison.Ordinal));
        Assert.EndsWith(" USING btree (" + ExpectedExpression(key) + ")", plainDefinition, StringComparison.Ordinal);
        Assert.Equal(2L, await CountAsync(reader,
            "SELECT count(*) FROM pg_indexes WHERE indexname IN ('" + plain + "', '" + reconciled + "')"));

        var expectedValue = documents[i][key];
        Assert.Equal(expectedValue, await ReadValueAsync(source, key, i));
        Assert.Equal(Expected(documents, key, expectedValue), await ReadIdsAsync(source, key, expectedValue));
        run.Definitions.Add(plainDefinition);
        run.Reads.Add(expectedValue + "|" + string.Join(",", await ReadIdsAsync(source, key, expectedValue)));

    }

    // One document per key: the key with its value, and a decoy member named by what a PLAIN literal of the key means
    // under the off setting, with a value that tells the two apart. A writer that left the backslash to the server
    // lexer under off would read the decoy.
    private static Dictionary<string, string>[] Documents() => [.. Keys.Select((key, i) =>
    {
        var document = new Dictionary<string, string>(StringComparer.Ordinal) { [key] = "v" + i };
        if (OffMeaning(key) is { } decoy && decoy != key) document[decoy] = "decoy" + i;
        return document;
    })];

    // What a plain literal of the key means with standard_conforming_strings off: a backslash starts an escape, and a
    // trailing one swallows the closing quote (no value: the statement is a syntax error).
    private static string? OffMeaning(string key)
    {
        var meaning = new StringBuilder();
        for (var i = 0; i < key.Length; i++)
        {
            if (key[i] != '\\')
            {
                meaning.Append(key[i]);
                continue;
            }

            if (i + 1 == key.Length) return null;
            var next = key[++i];
            meaning.Append(next switch
            {
                'b' => '\b',
                'f' => '\f',
                'n' => '\n',
                'r' => '\r',
                't' => '\t',
                _ => next,
            });
        }

        return meaning.ToString();
    }

    // How the server writes the text constant of the key in an index definition (pg_get_indexdef) to a session that
    // has the setting ON: a plain literal with the quotes doubled and the backslash as it is. (Measured on the 18
    // server: the deparse follows the READING session's setting, so a definition read under off shows the backslash
    // doubled; that is why the definitions are read through one reading session that is always on.) Written here, not
    // taken from the library.
    private static string ExpectedExpression(string key) =>
        "((doc ->> '" + key.Replace("'", "''", StringComparison.Ordinal) + "'::text))";

    private static long[] Expected(Dictionary<string, string>[] documents, string key, string value) =>
        [.. documents.Select((document, id) => (document, id))
            .Where(x => x.document.TryGetValue(key, out var held) && held == value).Select(x => (long)x.id)];

    private static string Select(string key, int id) => "SELECT id FROM docs WHERE " + Read(key) + " = 'v" + id + "'";

    private static string Read(string key) => PostgresProvider.Instance.CreateSerializer()
        .Serialize(new JsonKeyText(new ColumnRef("doc"), new StringLit(key))).Text;

    private static ReconcileIndexes Reconcile(string name, string key) => new([new ReconcileIndex(
        new CreateIndex(name, "docs", NodeList.Of([IndexTerm.JsonKeyOf("doc", key).ToNode()])),
        NodeList.Of([new ColumnRef("doc")]))]);

    private static string Hex(string text) => Convert.ToHexString(Encoding.UTF8.GetBytes(text)).ToLowerInvariant();

    private static async Task InsertAsync(DbDataSource source, int id, Dictionary<string, string> document)
    {
        var json = JsonSerializer.Serialize(document,
            new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
        await using var connection = await source.OpenConnectionAsync();
        await using var command = new NpgsqlCommand("INSERT INTO docs (id, doc) VALUES (@id, @doc)",
            (NpgsqlConnection)connection);
        command.Parameters.AddWithValue("id", (long)id);
        command.Parameters.Add(new NpgsqlParameter("doc", NpgsqlDbType.Jsonb) { Value = json });
        await command.ExecuteNonQueryAsync();
    }

    private static async Task<string> DefinitionAsync(DbDataSource reader, string index)
    {
        await using var connection = await reader.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT indexdef FROM pg_indexes WHERE indexname = '" + index + "'";
        return (string)(await command.ExecuteScalarAsync())!;
    }

    private static async Task<string> ReadValueAsync(DbDataSource source, string key, int id) =>
        (string)(await ScalarAsync(source, "SELECT " + Read(key) + " FROM docs WHERE id = " +
            id.ToString(CultureInfo.InvariantCulture)))!;

    private static async Task<long[]> ReadIdsAsync(DbDataSource source, string key, string value)
    {
        await using var connection = await source.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT id FROM docs WHERE " + Read(key) + " = '"
            + value.Replace("'", "''", StringComparison.Ordinal) + "' ORDER BY id";
        var ids = new List<long>();
        await using var rows = await command.ExecuteReaderAsync();
        while (await rows.ReadAsync()) ids.Add(rows.GetInt64(0));
        return [.. ids];
    }

    private static async Task<string> ShowAsync(DbDataSource source) =>
        (string)(await ScalarAsync(source, "SHOW standard_conforming_strings"))!;

    private static async Task<object?> ScalarAsync(DbDataSource source, string sql)
    {
        await using var connection = await source.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return await command.ExecuteScalarAsync();
    }

    private static async Task<string> ScalarAsync(NpgsqlConnection connection, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        return Convert.ToString(await command.ExecuteScalarAsync(), CultureInfo.InvariantCulture) ?? "";
    }

    private static async Task<long> CountAsync(DbDataSource source, string sql) =>
        Convert.ToInt64(await ScalarAsync(source, sql), CultureInfo.InvariantCulture);

    private static async Task<string> PlanAsync(DbDataSource source, string select)
    {
        await using var connection = await source.OpenConnectionAsync();
        await using var off = connection.CreateCommand();
        off.CommandText = "SET enable_seqscan = off";
        await off.ExecuteNonQueryAsync();

        await using var command = connection.CreateCommand();
        command.CommandText = "EXPLAIN " + select;
        var plan = new StringBuilder();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync()) plan.Append(reader.GetValue(0)).Append('\n');
        return plan.ToString();
    }
}
