using Microsoft.Data.Sqlite;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Npgsql;

namespace Neemle.OrmLite.Tests.Integration.Comments;

// ORML-283 across both engines: one migration written once and guarded by the capability runs on both, a node that is bad
// in itself is refused identically on both, and the serializer alone never writes a comment node.
public sealed class CommentBothProvidersTests
{
    // The one body for both providers: the comment is written only where the provider stores it.
    private static IReadOnlyList<Node> Body(ISqlProvider provider)
    {
        var builder = new MigrationBuilder(provider)
            .CreateTable("docs", t => t.Column("id", ColumnType.Int64, nullable: false, primaryKey: true).Column("title", ColumnType.Text));
        if (provider.Capabilities.Of(Capability.ObjectComment) != Support.None)
            builder.SetTableComment("docs", "the documents").SetColumnComment("docs", "title", "the title");
        return builder.Nodes;
    }

    [Fact(DisplayName = "the guarded body runs unchanged on SQLite: the table exists and the catalog reads no comment")]
    public async Task The_guarded_body_runs_on_sqlite()
    {
        using var files = new SqliteFiles();
        var options = new OrmLiteOptions { Provider = "sqlite", ConnectionString = "Data Source=" + files.Path("guard.db") };
        var provider = SqliteProviderFactory.Instance.CreateProvider(options);
        var source = SqliteProviderFactory.Instance.CreateDataSource(options, DbLaneKind.Request);

        await MigrationRunner.RunAsync(source, provider, [MigrationContribution.Of("0100_docs", Reversibility.Reversible, Body(provider))]);

        await using var connection = new SqliteConnection("Data Source=" + files.Path("guard.db") + ";Pooling=False");
        await connection.OpenAsync();
        var catalog = provider.CreateCatalog(connection);
        Assert.True(await catalog.TableExistsAsync("docs"));
        Assert.Null(await catalog.TableCommentAsync("docs"));
        Assert.Null(await catalog.ColumnCommentAsync("docs", "title"));
    }

    [SkippableFact(DisplayName = "the same guarded body runs unchanged on PostgreSQL: the table exists and both comments are stored")]
    public async Task The_guarded_body_runs_on_postgres()
    {
        await using var server = PostgresServer.Require();
        var database = await server.CreateDatabaseAsync();

        await CommentRuns.RunAsync(database, MigrationContribution.Of("0100_docs", Reversibility.Reversible, Body(PostgresProvider.Instance)));

        Assert.Equal("the documents", await CommentRuns.TableAsync(database, "docs"));
        Assert.Equal("the title", await CommentRuns.ColumnAsync(database, "docs", "title"));
    }

    public static TheoryData<string, SetComment, string> Bad => new()
    {
        { "empty text", new SetComment("docs", null, ""), "Text" },
        { "a NUL in the text", new SetComment("docs", "title", "a\0b"), "Text" },
        { "no table name", new SetComment("", null, "x"), "Table" },
        { "an empty prior", new SetComment("docs", null, "x") { Prior = new PriorComment("") }, "Prior" },
    };

    [Theory(DisplayName = "a hand-built bad node is refused on SQLite by an argument error that names the field, before any unit begins and before the capability refusal")]
    [MemberData(nameof(Bad))]
    public async Task A_bad_node_is_refused_on_sqlite(string why, SetComment node, string field)
    {
        using var files = new SqliteFiles();
        var options = new OrmLiteOptions { Provider = "sqlite", ConnectionString = "Data Source=" + files.Path("bad.db") };

        var refusal = await Record.ExceptionAsync(() => MigrationRunner.ApplyAsync(
            SqliteProviderFactory.Instance.CreateDataSource(options, DbLaneKind.Request),
            SqliteProviderFactory.Instance.CreateProvider(options), [node]));

        Assert.True(refusal is ArgumentException, why + ": " + refusal);
        Assert.Equal(field, ((ArgumentException)refusal!).ParamName);
    }

    [SkippableTheory(DisplayName = "the same bad node is refused on PostgreSQL by the same argument error naming the same field, before any unit begins")]
    [MemberData(nameof(Bad))]
    public async Task A_bad_node_is_refused_on_postgres(string why, SetComment node, string field)
    {
        await using var server = PostgresServer.Require();
        var database = await server.CreateDatabaseAsync();
        await using var source = NpgsqlDataSource.Create(database);

        var refusal = await Record.ExceptionAsync(() => MigrationRunner.ApplyAsync(source, PostgresProvider.Instance, [node]));

        Assert.True(refusal is ArgumentException, why + ": " + refusal);
        Assert.Equal(field, ((ArgumentException)refusal!).ParamName);
    }

    [Fact(DisplayName = "a table or column name over the 63 bytes PostgreSQL keeps is refused by length on PostgreSQL, and by capability on SQLite, before any connection opens")]
    public async Task A_long_name_is_refused_by_length_on_postgres_only()
    {
        var node = new SetComment(new string('t', 64), "c", "x");
        await using var unused = new NpgsqlDataSourceBuilder("Host=unused").Build();

        var postgres = await Assert.ThrowsAsync<IdentifierTooLongException>(() => MigrationRunner.ApplyAsync(unused, PostgresProvider.Instance, [node]));
        var sqlite = await Assert.ThrowsAsync<CapabilityNotSupportedException>(() => MigrationRunner.ApplyAsync(unused, SqliteProvider.Instance, [node]));

        Assert.Equal("table", postgres.Kind);
        Assert.Equal(Capability.ObjectComment, sqlite.Capability);
    }

    [Fact(DisplayName = "the public serializer of each provider refuses a comment node that was not lowered, and names it")]
    public void The_serializer_refuses_an_unlowered_node()
    {
        var node = new SetComment("docs", null, "x");

        foreach (var provider in new ISqlProvider[] { PostgresProvider.Instance, SqliteProvider.Instance })
        {
            var refusal = Assert.Throws<NotSupportedException>(() => provider.CreateSerializer().Serialize(node));

            Assert.Contains("SetComment", refusal.Message, StringComparison.Ordinal);
            Assert.Contains("lowered", refusal.Message, StringComparison.Ordinal);
        }
    }
}
