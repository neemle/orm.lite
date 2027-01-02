using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Unit.Gaps.SqliteMigrationPlanner;

public sealed class UnitLifecycleTests
{
    private static readonly DropConstraint Rebuilding = new("s2_docs", "uq");

    [Fact(DisplayName = "a unit for operations that rebuild nothing sends no pragma and checks no key")]
    public async Task No_rebuild_leaves_enforcement_alone()
    {
        var database = new ScriptedSqlite();

        await using (var unit = await Planning.Planner.BeginUnitAsync(
            database, [new DropTable("s2_docs")], CancellationToken.None))
        {
            await using var transaction = await database.BeginTransactionAsync();
            await unit.VerifyAsync(transaction, CancellationToken.None);
        }

        Assert.Empty(database.Sent);
        database.Done();
    }

    [Theory(DisplayName = "a unit that may rebuild switches enforcement off at its start and on again once")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_rebuild_switches_enforcement_off_and_on_again(bool inScript)
    {
        var database = new ScriptedSqlite().Run(Catalogue.EnforcementOff).Run(Catalogue.EnforcementOn);
        Node operation = inScript ? new Script([Rebuilding]) : Rebuilding;

        var unit = await Planning.Planner.BeginUnitAsync(database, [operation], CancellationToken.None);
        Assert.Equal([Catalogue.EnforcementOff], database.Sent);
        await unit.DisposeAsync();
        await unit.DisposeAsync();

        database.Done();
    }

    [Fact(DisplayName = "the key check of a unit with enforcement off passes when the engine lists no violation")]
    public async Task No_violation_verifies()
    {
        var database = new ScriptedSqlite()
            .Run(Catalogue.EnforcementOff)
            .Read(Catalogue.ForeignKeyCheck)
            .Run(Catalogue.EnforcementOn);

        await using (var unit = await Planning.Planner.BeginUnitAsync(database, [Rebuilding], CancellationToken.None))
        {
            await using var transaction = await database.BeginTransactionAsync();
            await unit.VerifyAsync(transaction, CancellationToken.None);
        }

        database.Done();
    }

    [Fact(DisplayName = "the key check names how many rows violate a key and the first of them")]
    public async Task A_violation_fails_the_verification()
    {
        var database = new ScriptedSqlite()
            .Run(Catalogue.EnforcementOff)
            .Read(Catalogue.ForeignKeyCheck, ["s2_child", 7L, "s2_parent", 0L], ["s2_child", 9L, "s2_parent", 0L])
            .Run(Catalogue.EnforcementOn);

        await using (var unit = await Planning.Planner.BeginUnitAsync(database, [Rebuilding], CancellationToken.None))
        {
            await using var transaction = await database.BeginTransactionAsync();

            var failure = await Assert.ThrowsAsync<InvalidOperationException>(
                () => unit.VerifyAsync(transaction, CancellationToken.None));

            Assert.Equal(
                "the migration leaves 2 row(s) that violate a foreign key, the first in table 's2_child' (row 7) "
                + "against 's2_parent'; nothing was changed.",
                failure.Message);
        }

        database.Done();
    }

    // Whether the failure leaves DisposeAsync is not asserted: either is allowed here. So is a second attempt within
    // the same disposal, which succeeds: the unit may make it or leave it out.
    [Fact(DisplayName = "enforcement is restored outside any transaction and without a caller's token, even when it fails")]
    public async Task A_failing_restore_is_still_attempted()
    {
        var failure = new ScriptedDbException("busy");
        var database = new ScriptedSqlite()
            .Run(Catalogue.EnforcementOff)
            .Fail(Catalogue.EnforcementOn, failure)
            .MayRun(Catalogue.EnforcementOn);
        using var caller = new CancellationTokenSource();
        database.Token = caller.Token;
        var unit = await Planning.Planner.BeginUnitAsync(database, [Rebuilding], caller.Token);

        var thrown = await Record.ExceptionAsync(async () => await unit.DisposeAsync());

        Assert.True(thrown is null || Carries(thrown, failure), thrown?.ToString());
        database.Done();
    }

    private static bool Carries(Exception thrown, Exception failure)
    {
        for (var current = thrown; current is not null; current = current.InnerException)
            if (ReferenceEquals(current, failure)) return true;
        return false;
    }

    [Fact(DisplayName = "a unit begun for no rebuild refuses to rebuild, before it reads the catalogue")]
    public async Task A_rebuild_without_enforcement_off_is_refused()
    {
        var database = new ScriptedSqlite();
        await using var unit = await Planning.Planner.BeginUnitAsync(
            database, [new DropTable("s2_docs")], CancellationToken.None);
        await using var transaction = await database.BeginTransactionAsync();

        var refusal = await Assert.ThrowsAsync<InvalidOperationException>(
            () => unit.PlanAsync(Rebuilding, transaction, CancellationToken.None));

        Assert.Contains("rebuilding table 's2_docs' needs foreign key enforcement off", refusal.Message, StringComparison.Ordinal);
        Assert.Empty(database.Sent);
    }

    [Fact(DisplayName = "the members of a script are planned one after another, and a plain node is written as it is")]
    public async Task A_script_and_a_static_node_are_written_without_a_read()
    {
        var database = new ScriptedSqlite();
        var insert = new InsertData("s2_docs", [new ColumnRef("a")], [new DataRow([new IntLit(1)])]);
        var second = new InsertData("s2_docs", [new ColumnRef("a")], [new DataRow([new IntLit(2)])]);
        var table = new CreateTable("s2_new", [new ColumnDef("a", new TypeRef(ColumnType.Int64), false)]);

        var script = await Planning.PlanAsync(database, new Script([insert, second]));
        var plain = await Planning.PlanAsync(database, table);

        Assert.Equal(
            ["INSERT INTO \"s2_docs\" (\"a\") VALUES (1)", "INSERT INTO \"s2_docs\" (\"a\") VALUES (2)"], script);
        Assert.Equal(["CREATE TABLE IF NOT EXISTS \"s2_new\" (\"a\" integer NOT NULL)"], plain);
        Assert.Empty(database.Sent);
    }
}
