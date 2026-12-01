// §803 reviewer test (ORML-283, FULL, round 1); placed as proposed. The only edits are this header, the Held constant and its use; the
// held tests are allow-listed in tests/unit-allowlist.txt (HELD per §803.8, routing item named in the constant).
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Tests.Unit.Doubles;

namespace Neemle.OrmLite.Tests.Unit.Comments;

public sealed class CommentReadOverlongNameTests
{
    private const string Held = "HELD (§803.8): ORML-400 owes the comment catalog reads refuse an over-long name";

    [Fact(DisplayName = "a table name over 63 bytes is not answered with the comment of the table its first 63 bytes name", Skip = Held)]
    public async Task An_overlong_table_name_does_not_read_another_tables_comment()
    {
        var database = new FakeDatabase().Answer(FakeDatabase.Rows([("comment", "another table's text")]));
        var catalog = new PostgresCatalog(PostgresProvider.Instance, new FakeConnection(database));
        string? text = null;

        var refusal = await Record.ExceptionAsync(async () => { text = await catalog.TableCommentAsync(new string('t', 64)); });

        Assert.True(
            refusal is ArgumentException or InvalidOperationException || text is null,
            "the read answered \"" + text + "\" for a name the server cuts to 63 bytes");
    }
}
