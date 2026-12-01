using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Npgsql;

namespace Neemle.OrmLite.Tests.Integration.Comments;

// ORML-283 on a real PostgreSQL: a table or column comment is set, replaced and removed by a typed migration op and read
// back through the catalog; the text reaches the server exactly as written; the inverse restores the prior state.
public sealed class PostgresCommentTests
{
    private static Action<MigrationBuilder> Docs => b =>
        b.CreateTable("docs", t => t.Column("id", ColumnType.Int64, nullable: false, primaryKey: true).Column("title", ColumnType.Text));

    [SkippableFact(DisplayName = "a table comment and a column comment are set, replaced and removed by three migrations and read back through the catalog and through the server's own function")]
    public async Task Set_replace_and_remove()
    {
        await using var server = PostgresServer.Require();
        var database = await server.CreateDatabaseAsync();

        await CommentRuns.RunAsync(database, CommentRuns.Migration("0100_set", b =>
        {
            Docs(b);
            b.SetTableComment("docs", "the documents").SetColumnComment("docs", "title", "the title");
        }));

        Assert.Equal("the documents", await CommentRuns.TableAsync(database, "docs"));
        Assert.Equal("the title", await CommentRuns.ColumnAsync(database, "docs", "title"));
        Assert.Equal("the documents", await CommentRuns.ServerTableAsync(database, "\"docs\""));
        Assert.Equal("the title", await CommentRuns.ServerColumnAsync(database, "\"docs\"", "title"));
        Assert.Null(await CommentRuns.ColumnAsync(database, "docs", "id"));

        await CommentRuns.RunAsync(database, CommentRuns.Migration("0200_replace", b =>
            b.SetTableComment("docs", "the documents v2").SetColumnComment("docs", "title", "the title v2")));

        Assert.Equal("the documents v2", await CommentRuns.TableAsync(database, "docs"));
        Assert.Equal("the title v2", await CommentRuns.ColumnAsync(database, "docs", "title"));
        Assert.Equal("the documents v2", await CommentRuns.ServerTableAsync(database, "\"docs\""));

        await CommentRuns.RunAsync(database, CommentRuns.Migration("0300_remove", b =>
            b.SetTableComment("docs", null).SetColumnComment("docs", "title", null)));

        Assert.Null(await CommentRuns.TableAsync(database, "docs"));
        Assert.Null(await CommentRuns.ColumnAsync(database, "docs", "title"));
        Assert.Null(await CommentRuns.ServerTableAsync(database, "\"docs\""));
        Assert.Null(await CommentRuns.ServerColumnAsync(database, "\"docs\"", "title"));
    }

    private static readonly (string Name, string Text)[] Texts =
    [
        ("a quote", "it's a 'quoted' text"),
        ("a backslash", "C:\\path\\to \\n not a newline"),
        ("a backslash and a quote", "a\\'b"),
        ("a newline", "line one\nline two"),
        ("a carriage return and a newline", "line one\r\nline two\r\n"),
        ("non-ASCII", "Ünïcode ключ 日本語 \U0001F600"),
        ("a dollar tag", "$tag$ body $tag$ and $$ and $1"),
        ("a parameter marker of the driver", "50% :name @p1 ?"),
        ("a second statement", "a'; COMMENT ON TABLE docs IS 'hijacked"),
        ("an injection-shaped text", "x'; DROP TABLE docs; --"),
        ("leading and trailing spaces", "  padded  "),
        ("whitespace only", " "),
        ("a long text", new string('x', 10_000)),
    ];

    [SkippableFact(DisplayName = "each text round-trips to the server and back unchanged, for a table and for a column: quote, backslash, newlines, non-ASCII, a dollar tag, an injection-shaped text, spaces, ten thousand characters")]
    public async Task Texts_round_trip()
    {
        await using var server = PostgresServer.Require();
        var database = await server.CreateDatabaseAsync();
        var texts = Texts;
        await CommentRuns.RunAsync(database, CommentRuns.Migration("0100_texts", b =>
        {
            for (var i = 0; i < texts.Length; i++)
            {
                var name = "docs_" + i;
                b.CreateTable(name, t => t.Column("c", ColumnType.Text))
                    .SetTableComment(name, texts[i].Text)
                    .SetColumnComment(name, "c", texts[i].Text);
            }
        }));

        for (var i = 0; i < texts.Length; i++)
        {
            Assert.True(texts[i].Text == await CommentRuns.TableAsync(database, "docs_" + i), "table: " + texts[i].Name);
            Assert.True(texts[i].Text == await CommentRuns.ColumnAsync(database, "docs_" + i, "c"), "column: " + texts[i].Name);
            Assert.True(texts[i].Text == await CommentRuns.ServerTableAsync(database, "docs_" + i), "server: " + texts[i].Name);
        }
    }

    [SkippableFact(DisplayName = "a table and a column with quotes in their names carry a comment, and a missing table, a missing column and a dropped column read as null")]
    public async Task Odd_names_and_missing_objects()
    {
        await using var server = PostgresServer.Require();
        var database = await server.CreateDatabaseAsync();
        await CommentRuns.RunAsync(database, CommentRuns.Migration("0100_odd", b =>
            b.CreateTable("we\"ird table", t => t.Column("co\"l", ColumnType.Text).Column("gone", ColumnType.Text))
                .SetTableComment("we\"ird table", "odd table")
                .SetColumnComment("we\"ird table", "co\"l", "odd column")
                .SetColumnComment("we\"ird table", "gone", "doomed")
                .DropColumn("we\"ird table", "gone")));

        Assert.Equal("odd table", await CommentRuns.TableAsync(database, "we\"ird table"));
        Assert.Equal("odd column", await CommentRuns.ColumnAsync(database, "we\"ird table", "co\"l"));
        Assert.Null(await CommentRuns.TableAsync(database, "no_such_table"));
        Assert.Null(await CommentRuns.ColumnAsync(database, "no_such_table", "c"));
        Assert.Null(await CommentRuns.ColumnAsync(database, "we\"ird table", "no_such_column"));
        Assert.Null(await CommentRuns.ColumnAsync(database, "we\"ird table", "gone"));
    }

    [SkippableFact(DisplayName = "the table read answers null for a view, which carries the library's own marker as its comment")]
    public async Task A_view_is_not_a_table()
    {
        await using var server = PostgresServer.Require();
        var database = await server.CreateDatabaseAsync();
        await CommentRuns.RunAsync(database, CommentRuns.Migration(
            "0100_view",
            new CreateTable("docs", [new ColumnDef("id", new TypeRef(ColumnType.Int64), false, true)]),
            new CreateView("docs_view", new Select([new ColumnRef("id")], new TableRef("docs")))));

        await using var connection = new NpgsqlConnection(database);
        await connection.OpenAsync();
        var catalog = PostgresProvider.Instance.CreateCatalog(connection);

        Assert.NotNull((await catalog.ViewAsync("docs_view"))!.Marker);
        Assert.Null(await catalog.TableCommentAsync("docs_view"));
    }

    [SkippableFact(DisplayName = "with the prior supplied the derived Down restores the prior text, then the prior absence, and undoes the table with the comment")]
    public async Task The_derived_down_restores()
    {
        await using var server = PostgresServer.Require();
        var database = await server.CreateDatabaseAsync();
        var first = MigrationContribution.Of("0100_first", Reversibility.Reversible, new MigrationBuilder(PostgresProvider.Instance)
            .CreateTable("docs", t => t.Column("id", ColumnType.Int64).Column("title", ColumnType.Text))
            .SetTableComment("docs", "v1", PriorComment.Absent)
            .SetColumnComment("docs", "title", "t1", PriorComment.Absent).Nodes);
        var second = MigrationContribution.Of("0200_second", Reversibility.Reversible, new MigrationBuilder(PostgresProvider.Instance)
            .SetTableComment("docs", "v2", PriorComment.Was("v1"))
            .SetColumnComment("docs", "title", null, PriorComment.Was("t1")).Nodes);
        await CommentRuns.RunAsync(database, first, second);
        Assert.Equal("v2", await CommentRuns.TableAsync(database, "docs"));
        Assert.Null(await CommentRuns.ColumnAsync(database, "docs", "title"));

        await CommentRuns.RevertAsync(database, second);

        Assert.Equal("v1", await CommentRuns.TableAsync(database, "docs"));
        Assert.Equal("t1", await CommentRuns.ColumnAsync(database, "docs", "title"));

        await CommentRuns.RevertAsync(database, first);

        Assert.Equal(0, await CommentRuns.CountAsync(database, "SELECT count(*) FROM pg_tables WHERE tablename = 'docs'"));
        Assert.Equal(0, await CommentRuns.CountAsync(database, "SELECT count(*) FROM schema_migrations"));
    }

    [SkippableFact(DisplayName = "a body whose comment has no supplied prior has no derived Down: Audit reports it declared Reversible but not invertible, and a revert is refused with nothing changed")]
    public async Task An_unsupplied_prior_is_unknown()
    {
        await using var server = PostgresServer.Require();
        var database = await server.CreateDatabaseAsync();
        var up = new MigrationBuilder(PostgresProvider.Instance)
            .CreateTable("docs", t => t.Column("id", ColumnType.Int64))
            .SetTableComment("docs", "kept").Nodes;
        var migration = MigrationContribution.Of("0100_unknown", Reversibility.Reversible, up);
        await CommentRuns.RunAsync(database, migration);

        Assert.Equal(ReversibilityFinding.DeclaredReversibleButNotInvertible, MigrationOps.Audit(migration, PostgresProvider.Instance));
        var refusal = await Assert.ThrowsAsync<InvalidOperationException>(() => CommentRuns.RevertAsync(database, migration));

        Assert.Contains("none can be derived", refusal.Message, StringComparison.Ordinal);
        Assert.Equal("kept", await CommentRuns.TableAsync(database, "docs"));
        Assert.Equal(1, await CommentRuns.CountAsync(database, "SELECT count(*) FROM schema_migrations WHERE version = '0100_unknown'"));
    }

    [SkippableFact(DisplayName = "a comment on the deleted_at column replaces the library's marker: the soft-delete Down then leaves the column and its rows in place")]
    public async Task The_soft_delete_marker_is_replaced()
    {
        await using var server = PostgresServer.Require();
        var database = await server.CreateDatabaseAsync();
        await CommentRuns.RunAsync(database, CommentRuns.Migration("0100_soft", b =>
        {
            b.CreateTable("docs", t => t.Column("id", ColumnType.Int64, nullable: false, primaryKey: true));
            b.Add(SoftDeleteColumnDdl.Up("docs", "0100_soft"));
        }));
        Assert.Equal("0100_soft", await CommentRuns.ColumnAsync(database, "docs", SoftDeleteColumnDdl.Column));
        await PostgresServer.ExecAsync(database, "INSERT INTO docs (id, deleted_at) VALUES (1, now())");

        await CommentRuns.RunAsync(database, CommentRuns.Migration("0200_mine", b =>
            b.SetColumnComment("docs", SoftDeleteColumnDdl.Column, "when the document was removed")));
        Assert.Equal("when the document was removed", await CommentRuns.ColumnAsync(database, "docs", SoftDeleteColumnDdl.Column));

        await using var source = NpgsqlDataSource.Create(database);
        await MigrationRunner.ApplyAsync(source, PostgresProvider.Instance, [SoftDeleteColumnDdl.Down("docs", "0100_soft")]);

        Assert.Equal(1, await CommentRuns.CountAsync(database,
            "SELECT count(*) FROM information_schema.columns WHERE table_name = 'docs' AND column_name = 'deleted_at'"));
        Assert.Equal(1, await CommentRuns.CountAsync(database, "SELECT count(*) FROM docs WHERE deleted_at IS NOT NULL"));
    }

    [SkippableFact(DisplayName = "a table comment on a view name is refused by the server as a wrong object type, and the unit rolls back, comment before it included")]
    public async Task A_view_name_is_refused_by_the_server()
    {
        await using var server = PostgresServer.Require();
        var database = await server.CreateDatabaseAsync();
        await CommentRuns.RunAsync(database, CommentRuns.Migration(
            "0100_base",
            new CreateTable("docs", [new ColumnDef("id", new TypeRef(ColumnType.Int64), false, true)]),
            new CreateView("docs_view", new Select([new ColumnRef("id")], new TableRef("docs")))));

        var refusal = await Record.ExceptionAsync(() => CommentRuns.RunAsync(database, CommentRuns.Migration(
            "0200_bad", b => b.SetTableComment("docs", "set first").SetTableComment("docs_view", "not allowed"))));

        Assert.Equal("42809", Assert.IsType<PostgresException>(refusal).SqlState);
        Assert.Null(await CommentRuns.TableAsync(database, "docs"));
        Assert.Equal(0, await CommentRuns.CountAsync(database, "SELECT count(*) FROM schema_migrations WHERE version = '0200_bad'"));
    }
}
