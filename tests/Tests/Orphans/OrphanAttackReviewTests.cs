// Provenance (§3.3): ORML-113, FULL, round 1 (§803) - reviewer-authored, screened by QA (triage e45e083a).
// F1 (SEC-113-02) and F2 (SEC-113-01) are committed with assertions unchanged. F5 is HELD (§803.8): it
// carries a Skip naming the item that owes its redesign (ORML-177) and is allow-listed in
// tests/skip-allowlist.txt; it is not weakened. F3 exercised the in-flight check of the row-history guard and went with it
// (ORML-175). The reviewer withdrew F4, so it is not committed. The only edits are
// this header, the HELD Skip marker and the removal of F4 with the one using only it needed.
using System.Collections.Concurrent;
using System.Data.Common;
using System.Diagnostics;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;
using static Neemle.OrmLite.Tests.Orphans.ReplaceModel;

namespace Neemle.OrmLite.Tests.Orphans;

[Collection("Graph")]
public sealed class OrphanAttackReviewTests
{
    // HELD markers (§803.8): each names the routing record and the item owing the redesign. Remove the Skip when that
    // item lands; the test then runs unchanged and must PASS as an ordinary regression guard.
    private const string F5Held = "HELD (§803.8): ORML-177 owes the redesign. The orphan emitters parse "
        + "generated C# with Roslyn instead of building it through Composer "
        + "(§803 ORML-113 FULL 3daf6e6a round 1, triage e45e083a).";

    [Fact]
    public async Task F1_Case_varied_fk_must_not_allow_cascade()
    {
        await using var db = await OrphanAttackDatabase.OpenAsync("sqlite");
        await db.SeedAsync("orep_children", 11);
        await db.ExecuteAsync("""
            CREATE TABLE attack_dependent(
                id INTEGER PRIMARY KEY,
                child_id TEXT NOT NULL
                    REFERENCES "OREP_CHILDREN"(id) ON DELETE CASCADE
            )
            """);
        await db.ExecuteAsync(
            "INSERT INTO attack_dependent(id,child_id) VALUES(1,@p0)", Key(11));
        Assert.Equal(1L, await db.CountAsync(
            "SELECT COUNT(*) FROM attack_dependent"));

        Exception? failure;
        await using (var scope = await OrphanCollections.BeginAsync(
            db.Context, Children, Key(1), Options(OrphanMode.Delete)))
        {
            failure = await Record.ExceptionAsync(async () =>
            {
                await scope.ApplyAsync(Keep());
            });
        }

        // Current prediction: both rows disappeared and Apply committed.
        Assert.Equal(1L, await db.CountAsync(
            "SELECT COUNT(*) FROM attack_dependent"));
        Assert.Equal(1L, await db.CountAsync(
            "SELECT COUNT(*) FROM orep_children WHERE id=@p0", Key(11)));

        var refused = Assert.IsType<OrphanException>(failure);
        Assert.Equal(OrphanError.UnverifiedEffects, refused.Error);
        Assert.Equal(OrphanOutcome.RolledBack, refused.Outcome);
    }

    [SkippableTheory]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task F2_Orphan_diagnostics_must_not_publish_sql_or_values(
        string provider)
    {
        await using var db =
            await OrphanAttackDatabase.OpenAsync(provider, logParameters: true);
        await db.SeedAsync("orep_children", 11);
        db.Statements.Clear();

        var activities = new ConcurrentQueue<Activity>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == "Neemle.OrmLite",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) =>
                ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = activities.Enqueue,
        };
        ActivitySource.AddActivityListener(listener);

        const string marker = "violet orchard payload";
        var supplied = new ReplaceChild
        {
            Id = Key(11),
            ParentId = Key(1),
            Name = marker,
        };

        await using (var scope = await OrphanCollections.BeginAsync(
            db.Context, Children, Key(1), Options(OrphanMode.Nullify)))
        {
            var result = await scope.ApplyAsync(new(
                [Key(11)], OrphanPresentWrites<ReplaceChild>.None.Update(supplied)));
            Assert.Equal(OrphanOutcome.Committed, result.Outcome);
            Assert.Equal(1, result.Updated);
        }

        var events = db.Statements.ToArray();
        var valuesLeaked = events.Any(e => e.Parameters is { } parameters
            && parameters.Any(p =>
                p.Value == marker
                || string.Equals(p.Value, Key(1).ToString(),
                    StringComparison.OrdinalIgnoreCase)
                || string.Equals(p.Value, Key(11).ToString(),
                    StringComparison.OrdinalIgnoreCase)));
        var sqlLeaked = events.Any(e => e.Text.Contains(
            "orep_children", StringComparison.OrdinalIgnoreCase));
        var activitySqlLeaked = activities.Any(a =>
            a.GetTagItem("db.statement") is string sql
            && sql.Contains("orep_children", StringComparison.OrdinalIgnoreCase));

        // Report only channel flags, never the captured SQL or values.
        Assert.True(!valuesLeaked && !sqlLeaked && !activitySqlLeaked,
            $"Disclosure: values={valuesLeaked}, sinkSql={sqlLeaked}, " +
            $"activitySql={activitySqlLeaked}.");
    }

    [SkippableTheory]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task F2_Orphan_failure_events_must_not_publish_provider_exceptions(
        string provider)
    {
        await using var db = await OrphanAttackDatabase.OpenAsync(provider);
        await db.SeedAsync("orep_children", 11);
        await db.ExecuteAsync(
            "INSERT INTO orep_pins(id,child_id) VALUES(@p0,@p1)", Key(91), Key(11));
        db.Statements.Clear();

        await using (var scope = await OrphanCollections.BeginAsync(
            db.Context, Children, Key(1), Options(OrphanMode.Delete)))
        {
            var failure = await Assert.ThrowsAsync<OrphanException>(
                () => scope.ApplyAsync(Keep()));
            Assert.Equal(OrphanOutcome.RolledBack, failure.Outcome);
        }

        Assert.False(db.Statements.Any(e => e.Error is DbException),
            "An orphan diagnostic event published the original provider exception.");
        Assert.Equal(1L, await db.CountAsync(
            "SELECT COUNT(*) FROM orep_children WHERE id=@p0", Key(11)));
    }

    [Theory(Skip = F5Held)]
    [InlineData("OrphanBootstrapEmitter.cs")]
    [InlineData("OrphanSourceEmitter.cs")]
    public void F5_Orphan_emission_must_not_parse_generated_csharp(string file)
    {
        // Standard tests/Tests/bin/{configuration}/net10.0 output location.
        // Reads repository source only; emits no assembly or generated file.
        var root = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "../../../../.."));
        var path = Path.Combine(root, "src", "Generator", "Orphans", file);
        Assert.True(File.Exists(path), "Run from the standard Tests project output.");

        var syntax = CSharpSyntaxTree.ParseText(File.ReadAllText(path)).GetRoot();
        var forbidden = syntax.DescendantNodes()
            .OfType<InvocationExpressionSyntax>()
            .Select(call => call.Expression.ToString())
            .Where(name => name is
                "SyntaxFactory.ParseStatement"
                or "SyntaxFactory.ParseMemberDeclaration"
                or "CSharpSyntaxTree.ParseText")
            .ToArray();

        Assert.Empty(forbidden);
    }
}
