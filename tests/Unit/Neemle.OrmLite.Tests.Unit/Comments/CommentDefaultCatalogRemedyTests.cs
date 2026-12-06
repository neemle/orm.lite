// §803 reviewer test (ORML-283, FULL, round 1); placed as proposed. The only edits are this header and the removal
// of the Held constant and its use, when ORML-400 added the length refusal to the catalog reads and reworded the default.
namespace Neemle.OrmLite.Tests.Unit.Comments;

public sealed class CommentDefaultCatalogRemedyTests
{
    private sealed class FiveMembers : ISchemaCatalog
    {
        public Task<bool> TableExistsAsync(string table, CancellationToken ct = default) => throw new NotSupportedException();

        public Task<CatalogView?> ViewAsync(string view, CancellationToken ct = default) => throw new NotSupportedException();

        public Task<IReadOnlyList<CatalogColumn>> ColumnsAsync(string table, CancellationToken ct = default) => throw new NotSupportedException();

        public Task<IReadOnlyList<CatalogIndex>> IndexesAsync(string table, CancellationToken ct = default) => throw new NotSupportedException();

        public Task<IReadOnlyList<CatalogForeignKey>> ForeignKeysAsync(string table, CancellationToken ct = default) => throw new NotSupportedException();
    }

    [Fact(DisplayName = "the refusal tells the author to forward both comment members, and does not point at the capability")]
    public async Task The_refusal_tells_the_author_to_forward_both_members()
    {
        ISchemaCatalog catalog = new FiveMembers();

        var refusal = await Assert.ThrowsAsync<NotSupportedException>(() => catalog.TableCommentAsync("docs"));

        Assert.Contains("forward", refusal.Message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("ask Capabilities", refusal.Message, StringComparison.Ordinal);
    }
}
