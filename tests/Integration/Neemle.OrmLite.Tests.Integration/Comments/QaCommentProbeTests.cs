using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;

namespace Neemle.OrmLite.Tests.Integration.Comments;

// QA adversarial probes for ORML-283 on PostgreSQL: names and texts the developer's list does not hold.
public sealed class QaCommentProbeTests
{
    [SkippableFact(DisplayName = "QA: texts that look like SQL null, end in a backslash or hold control characters round-trip; a text 'NULL' is a text, not a removal")]
    public async Task Odd_texts()
    {
        await using var server = PostgresServer.Require();
        var database = await server.CreateDatabaseAsync();
        var texts = new[]
        {
            "NULL", "null", "ends with a backslash \\", "\\", "\\\\", "''", "'", "E'x'", "tab\there", "\u0001\u001f\u007f", new string([(char)0x85, (char)0x2028, (char)0x2029]),
            "a\\'; DROP TABLE t0; --", "\U0001F4A9 end", "%s %d {0} {1}", "--", "/* */", "\"quoted\"",
            new string('é', 40_000), new string('x', 1_000_000),
        };
        await CommentRuns.RunAsync(database, CommentRuns.Migration("0100_texts", b =>
        {
            for (var i = 0; i < texts.Length; i++)
            {
                var name = "t" + i;
                b.CreateTable(name, t => t.Column("c", ColumnType.Text)).SetTableComment(name, texts[i]).SetColumnComment(name, "c", texts[i]);
            }
        }));
        for (var i = 0; i < texts.Length; i++)
        {
            Assert.True(texts[i] == await CommentRuns.TableAsync(database, "t" + i), "table " + i);
            Assert.True(texts[i] == await CommentRuns.ColumnAsync(database, "t" + i, "c"), "column " + i);
        }
    }

    [SkippableFact(DisplayName = "QA: table and column names with a backslash, an apostrophe, capitals, non-ASCII and a space carry a comment and read back")]
    public async Task Odd_names()
    {
        await using var server = PostgresServer.Require();
        var database = await server.CreateDatabaseAsync();
        var names = new[] { "a\\b", "it's", "Mixed Case", "таблица", "x\\'y\"z", "UPPER", "$dollar$" };
        await CommentRuns.RunAsync(database, CommentRuns.Migration("0100_names", b =>
        {
            foreach (var n in names)
                b.CreateTable(n, t => t.Column(n, ColumnType.Text)).SetTableComment(n, "t:" + n).SetColumnComment(n, n, "c:" + n);
        }));
        foreach (var n in names)
        {
            Assert.Equal("t:" + n, await CommentRuns.TableAsync(database, n));
            Assert.Equal("c:" + n, await CommentRuns.ColumnAsync(database, n, n));
        }
    }

    [SkippableFact(DisplayName = "QA: a lone surrogate text is either kept or refused as a whole, and a refusal leaves nothing of the unit")]
    public async Task Lone_surrogate()
    {
        await using var server = PostgresServer.Require();
        var database = await server.CreateDatabaseAsync();
        await CommentRuns.RunAsync(database, CommentRuns.Migration("0100_t", b => b.CreateTable("docs", t => t.Column("c", ColumnType.Text))));

        var failure = await Record.ExceptionAsync(() => CommentRuns.RunAsync(database, CommentRuns.Migration(
            "0200_bad", b => b.SetTableComment("docs", "good first").SetColumnComment("docs", "c", "bad \uD800 text"))));

        Assert.NotNull(failure);
        Assert.Null(await CommentRuns.TableAsync(database, "docs"));
        Assert.Equal(0, await CommentRuns.CountAsync(database, "SELECT count(*) FROM schema_migrations WHERE version = '0200_bad'"));
    }

    [SkippableFact(DisplayName = "QA: a table named at the 63-byte limit takes a comment, one byte over is refused before any statement")]
    public async Task Name_limit()
    {
        await using var server = PostgresServer.Require();
        var database = await server.CreateDatabaseAsync();
        var ok = new string('a', 63);
        await CommentRuns.RunAsync(database, CommentRuns.Migration("0100_ok", b =>
            b.CreateTable(ok, t => t.Column("c", ColumnType.Text)).SetTableComment(ok, "at the limit")));
        Assert.Equal("at the limit", await CommentRuns.TableAsync(database, ok));

        var refusal = Record.Exception(() => DdlCompiler.Compile(new SetComment(ok + "b", null, "x"), PostgresProvider.Instance));
        Assert.NotNull(refusal);
        var multi = new string('é', 32);
        Assert.NotNull(Record.Exception(() => DdlCompiler.Compile(new SetComment("t", multi, "x"), PostgresProvider.Instance)));
    }

    [SkippableFact(DisplayName = "QA: the comment of a partitioned table, replaced twice in one migration, ends as the last text; removal of an absent comment is accepted")]
    public async Task Partitioned_and_idempotent_removal()
    {
        await using var server = PostgresServer.Require();
        var database = await server.CreateDatabaseAsync();
        await PostgresServer.ExecAsync(database, "CREATE TABLE parted (id int) PARTITION BY RANGE (id)");
        await CommentRuns.RunAsync(database, CommentRuns.Migration("0100_c", b =>
            b.SetTableComment("parted", "one").SetTableComment("parted", "two").SetColumnComment("parted", "id", null).SetColumnComment("parted", "id", null)));
        Assert.Equal("two", await CommentRuns.TableAsync(database, "parted"));
        Assert.Null(await CommentRuns.ColumnAsync(database, "parted", "id"));
    }

    [SkippableFact(DisplayName = "QA: a comment on a table or column that does not exist is refused by the server and the unit rolls back")]
    public async Task Missing_objects()
    {
        await using var server = PostgresServer.Require();
        var database = await server.CreateDatabaseAsync();
        await CommentRuns.RunAsync(database, CommentRuns.Migration("0100_t", b => b.CreateTable("docs", t => t.Column("c", ColumnType.Text))));
        var one = await Record.ExceptionAsync(() => CommentRuns.RunAsync(database, CommentRuns.Migration("0200_a", b => b.SetTableComment("nope", "x"))));
        var two = await Record.ExceptionAsync(() => CommentRuns.RunAsync(database, CommentRuns.Migration("0300_b", b => b.SetColumnComment("docs", "nope", "x"))));
        Assert.NotNull(one);
        Assert.NotNull(two);
        Assert.Equal(1, await CommentRuns.CountAsync(database, "SELECT count(*) FROM schema_migrations"));
    }
}
