// §803 reviewer test (ORML-283, FULL, round 1); placed as proposed. The only edits are this header, the Held constant and its use; the
// held tests are allow-listed in tests/unit-allowlist.txt (HELD per §803.8, routing item named in the constant).
namespace Neemle.OrmLite.Tests.Unit.Comments;

public sealed class CommentDefaultCatalogRemedyTests
{
    private const string Held = "HELD (§803.8): ORML-400 owes the default catalog refusal says to forward the members";

    private sealed class FiveMembers : ISchemaCatalog
    {
        public Task<bool> TableExistsAsync(string table, CancellationToken ct = default) => throw new NotSupportedException();

        public Task<CatalogView?> ViewAsync(string view, CancellationToken ct = default) => throw new NotSupportedException();

        public Task<IReadOnlyList<CatalogColumn>> ColumnsAsync(string table, CancellationToken ct = default) => throw new NotSupportedException();

        public Task<IReadOnlyList<CatalogIndex>> IndexesAsync(string table, CancellationToken ct = default) => throw new NotSupportedException();

        public Task<IReadOnlyList<CatalogForeignKey>> ForeignKeysAsync(string table, CancellationToken ct = default) => throw new NotSupportedException();
    }

    [Fact(DisplayName = "the refusal tells the author to forward both comment members, and does not point at the capability", Skip = Held)]
    public async Task The_refusal_tells_the_author_to_forward_both_members()
    {
        ISchemaCatalog catalog = new FiveMembers();

        var refusal = await Assert.ThrowsAsync<NotSupportedException>(() => catalog.TableCommentAsync("docs"));

        Assert.Contains("forward", refusal.Message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("ask Capabilities", refusal.Message, StringComparison.Ordinal);
    }
}
