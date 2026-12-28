using Xunit;
using Neemle.OrmLite.Tests.GraphSaving;

namespace Neemle.OrmLite.Tests.Integration.GraphSaving;

[Collection("Graph")]
public sealed class SaveProviderRollbackTests
{
    [Theory(DisplayName = "[UC-006][AC-112-03/06/08/09][SEC] real provider failures after successful writes roll back the entire graph")]
    [InlineData("sqlite", false)] [InlineData("sqlite", true)]
    [InlineData("postgres", false)] [InlineData("postgres", true)]
    public async Task Constraint_after_successful_prefix_leaves_no_subset(string provider, bool linkFailure)
    {
        await using var db = await SaveProviderDatabase.OpenAsync(provider, linkFailure);
        var root = SaveProbeModel.Node(201);
        var child = SaveProbeModel.Node(202);
        if (!linkFailure) child.Name = "reject";
        var tag = new SaveProbeTag { Id = SaveProbeModel.Id(203) };
        root.Children.Add(child); root.Tags.Add(tag);
        var error = await Assert.ThrowsAsync<GraphSaveException>(() =>
            global::Neemle.OrmLite.GraphSave.SaveAsync(db.Context, SaveProviderAssertions.Request(root, child, tag)));
        Assert.Equal(GraphSaveError.ProviderFailure, error.Error);
        Assert.Equal(GraphSaveOutcome.RolledBack, error.Outcome);
        Assert.Null(error.CommittedResult);
        Assert.NotNull(error.InnerException);
        Assert.DoesNotContain("reject", error.ToString());
        Assert.Null(child.ParentId);
        Assert.Contains(db.Statements.Take(db.Statements.Count - 1), s => s.RowsAffected == 1 && s.Error is null);
        Assert.NotNull(db.Statements.Last().Error);
        Assert.DoesNotContain("SQLite", db.Statements.Last().Error!.ToString());
        SaveProviderAssertions.OneTransaction(db, db.Statements.Count, TransactionPhase.Rollback);
        Assert.Equal(0L, await db.ScalarAsync("SELECT COUNT(*) FROM gs112_probe_node"));
        Assert.Equal(0L, await db.ScalarAsync("SELECT COUNT(*) FROM gs112_probe_tag"));
        Assert.Equal(0L, await db.ScalarAsync("SELECT COUNT(*) FROM gs112_probe_links"));
    }

    [Theory(DisplayName = "[UC-006][AC-112-04/08] missing update and unchanged anchor refuse without upsert")]
    [InlineData("sqlite", false)] [InlineData("sqlite", true)]
    [InlineData("postgres", false)] [InlineData("postgres", true)]
    public async Task Missing_target_is_not_inserted(string provider, bool anchor)
    {
        await using var db = await SaveProviderDatabase.OpenAsync(provider);
        var root = SaveProbeModel.Node(301);
        var child = SaveProbeModel.Node(302);
        child.ParentId = root.Id;
        root.Children.Add(child);
        var request = anchor
            ? new GraphSaveRequest<SaveProbeNode>(root, GraphSaveIntent.Insert,
                new(GraphSaveIntents.Empty.With(child, GraphSaveIntent.Unchanged),
                    GraphSavePermissions.None.Allow(SaveProbeModel.Children, new(GraphSaveActions.None)), SaveProbeModel.Room))
            : new(root, GraphSaveIntent.Update, new(GraphSaveIntents.Empty, GraphSavePermissions.None, SaveProbeModel.Room));
        var error = await Assert.ThrowsAsync<GraphSaveException>(() => global::Neemle.OrmLite.GraphSave.SaveAsync(db.Context, request));
        Assert.Equal(anchor ? GraphSaveError.MissingAnchor : GraphSaveError.MissingExisting, error.Error);
        Assert.Equal(GraphSaveOutcome.RolledBack, error.Outcome);
        SaveProviderAssertions.OneTransaction(db, 1, TransactionPhase.Rollback);
        Assert.Equal(0L, await db.ScalarAsync("SELECT COUNT(*) FROM gs112_probe_node"));
    }
}
