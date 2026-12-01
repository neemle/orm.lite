// §803 reviewer test (ORML-283, FULL, round 1); placed as proposed. The only edits are this header, the Held constant and its use; the
// held tests are allow-listed in tests/unit-allowlist.txt (HELD per §803.8, routing item named in the constant).
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Tests.Unit.Doubles;

namespace Neemle.OrmLite.Tests.Unit.Comments;

public sealed class CommentNulNameTests
{
    private const string Held = "HELD (§803.8): ORML-398 owes CommentRules.Name and the catalog reads refuse a NUL name";

    [Fact(DisplayName = "a table name holding a NUL is refused by the builder, by the parameter name table", Skip = Held)]
    public void A_table_name_with_nul_is_refused_by_the_builder()
    {
        var builder = new MigrationBuilder(PostgresProvider.Instance);

        var refusal = Assert.ThrowsAny<ArgumentException>(() => { builder.SetTableComment("a\0b", "x"); });

        Assert.Equal("table", refusal.ParamName);
    }

    [Fact(DisplayName = "a column name holding a NUL is refused by DdlCompiler.Validate, by the field name Column", Skip = Held)]
    public void A_column_name_with_nul_is_refused_by_validate()
    {
        var refusal = Assert.ThrowsAny<ArgumentException>(
            () => { DdlCompiler.Validate(new SetComment("docs", "c\0", "x"), PostgresProvider.Instance); });

        Assert.Equal("Column", refusal.ParamName);
    }

    [Fact(DisplayName = "a catalog read of a table name holding a NUL is refused, or answers null without sending the query", Skip = Held)]
    public async Task A_catalog_read_with_nul_does_not_send_the_query()
    {
        var database = new FakeDatabase();
        var catalog = new PostgresCatalog(PostgresProvider.Instance, new FakeConnection(database));
        string? text = null;

        var refusal = await Record.ExceptionAsync(async () => { text = await catalog.TableCommentAsync("a\0b"); });

        Assert.True(
            refusal is ArgumentException || (text is null && database.Executed.Count == 0),
            "the query was sent with a NUL in the table name: " + database.Executed.Count + " command(s)");
    }
}
