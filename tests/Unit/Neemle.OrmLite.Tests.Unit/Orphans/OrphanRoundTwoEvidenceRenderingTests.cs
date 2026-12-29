// Provenance (§3.3): ORML-113, FULL, round 2 (§803 record d8c4d421) - reviewer-authored, screened by QA, which ran
// all 16 cases green. Placed verbatim at the path and namespace QA ran; the only edit is this header.
using Neemle.OrmLite.Tests.Orphans;
using Xunit;
using static Neemle.OrmLite.Tests.Orphans.ReplaceModel;

namespace Neemle.OrmLite.Tests.Unit.Orphans;

[Collection("Graph")]
public sealed class OrphanRoundTwoEvidenceRenderingTests
{
    // Expected PASS: a cancellation's sensitive cause/Data is not copied out.
    [Fact]
    public void Cancellation_wrapper_keeps_cause_out_of_routine_surfaces()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        const string marker = "private-cancellation-sql-and-key";
        var cause = new OperationCanceledException(marker, cancellation.Token);
        cause.Data["statement"] = marker;

        var error = Assert.IsType<OrphanCanceledException>(
            OrphanGuardFailure.Safe(cause, cancellation.Token));

        Assert.Equal(cancellation.Token, error.CancellationToken);
        Assert.Empty(error.Data);
        Assert.DoesNotContain(marker, error.Message);
        Assert.DoesNotContain(marker, error.ToString());
        Assert.Same(cause, error.InnerException);
    }

    // Expected PASS; closes F7 without restoring SQL in diagnostics.
    [Theory]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task Prepared_update_precedes_every_delete(string provider)
    {
        await using var db = await OrphanAttackDatabase.OpenAsync(provider);
        var operation = new OrphanOperation(
            db.Context, Children, Key(1), Options(OrphanMode.Delete));
        var update = new ReplaceChild
        {
            Id = Key(11), ParentId = Key(1), Name = "changed",
        };
        var request = new OrphanReplacementRequest<ReplaceChild, Guid>(
            [Key(11)], OrphanPresentWrites<ReplaceChild>.None.Update(update));
        var plan = OrphanPlan<ReplaceChild, Guid>.Build(
            operation, [Key(11), Key(12), Key(13)], request);
        var commands = OrphanStatements.Build(operation, plan);

        Assert.Equal(3, commands.Count);
        Assert.StartsWith("UPDATE", commands[0].Statement.Text.TrimStart(),
            StringComparison.OrdinalIgnoreCase);
        Assert.All(commands.Skip(1), command =>
            Assert.StartsWith("DELETE", command.Statement.Text.TrimStart(),
                StringComparison.OrdinalIgnoreCase));
        Assert.Empty(db.Statements);
    }
}
