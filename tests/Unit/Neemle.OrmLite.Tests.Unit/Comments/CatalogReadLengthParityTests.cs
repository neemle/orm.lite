using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Tests.Unit.Doubles;

namespace Neemle.OrmLite.Tests.Unit.Comments;

// ORML-400 (§803 F6-B3): the six other reads of PostgresCatalog hand the table name to to_regclass, and
// ConstraintAsync compares the constraint name as the catalog type name, so the server cuts a name at 63 bytes and
// answers for the object its first 63 bytes name. Like the two comment reads, each refuses a longer name
// (NameRules.Name, the one length rule) before any command, and still reads a name of exactly 63 bytes.
public sealed class CatalogReadLengthParityTests
{
    private static readonly string At = new('t', 63);
    private static readonly string Over = new('t', 64);

    private static (PostgresCatalog Catalog, FakeDatabase Database) Catalog(params object?[] answers)
    {
        var database = new FakeDatabase();
        foreach (var answer in answers) database.Answer(answer);
        return (new PostgresCatalog(PostgresProvider.Instance, new FakeConnection(database)), database);
    }

    private static async Task Refused(Func<PostgresCatalog, Task> read, string kind, string name)
    {
        var (catalog, database) = Catalog();

        var refusal = await Assert.ThrowsAsync<IdentifierTooLongException>(() => read(catalog));

        Assert.Equal(kind, refusal.Kind);
        Assert.Equal(name, refusal.Name);
        Assert.Equal(64, refusal.Bytes);
        Assert.Equal(63, refusal.Limit);
        Assert.Empty(database.Executed);
    }

    [Fact(DisplayName = "the table read refuses a 64-byte name before any command, as the comment read does")]
    public Task The_table_read_refuses() => Refused(c => c.TableExistsAsync(Over), "table", Over);

    [Fact(DisplayName = "the view read refuses a 64-byte name as a view")]
    public Task The_view_read_refuses() => Refused(c => c.ViewAsync(Over), "view", Over);

    [Fact(DisplayName = "the columns read refuses a 64-byte table name")]
    public Task The_columns_read_refuses() => Refused(c => c.ColumnsAsync(Over), "table", Over);

    [Fact(DisplayName = "the indexes read refuses a 64-byte table name")]
    public Task The_indexes_read_refuses() => Refused(c => c.IndexesAsync(Over), "table", Over);

    [Fact(DisplayName = "the foreign keys read refuses a 64-byte table name")]
    public Task The_foreign_keys_read_refuses() => Refused(c => c.ForeignKeysAsync(Over), "table", Over);

    [Fact(DisplayName = "the constraint lookup, which decides a guarded constraint operation, refuses a 64-byte table")]
    public Task The_constraint_lookup_refuses_a_table() =>
        Refused(c => c.ConstraintAsync(Over, "docs_pkey"), "table", Over);

    [Fact(DisplayName = "the constraint lookup refuses a 64-byte constraint name, which the server would compare cut")]
    public Task The_constraint_lookup_refuses_a_name() =>
        Refused(c => c.ConstraintAsync("docs", Over), "constraint", Over);

    [Fact(DisplayName = "every one of the six reads still sends its query for names of exactly 63 bytes")]
    public async Task A_name_at_the_limit_is_read()
    {
        var (catalog, database) = Catalog(FakeDatabase.Rows([("exists", true)]));

        Assert.True(await catalog.TableExistsAsync(At));
        Assert.Null(await catalog.ViewAsync(At));
        Assert.Empty(await catalog.ColumnsAsync(At));
        Assert.Empty(await catalog.IndexesAsync(At));
        Assert.Empty(await catalog.ForeignKeysAsync(At));
        Assert.Null(await catalog.ConstraintAsync(At, At));
        Assert.True(database.Executed.Count >= 6);
    }
}
