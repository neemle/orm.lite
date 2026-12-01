// Provenance (ORML-290, FULL, round 1): reviewer-authored, placed unchanged except this header. Admitted FAILS of an INTRODUCED
// defect (finding L2): DEV fixes the implementation, never this test, and re-runs it to a pass.
using Neemle.OrmLite.Nodes;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.RunStatement;

// MAJOR | INTRODUCED: root-only classification permits a DELETE CTE on ForReads.
// Source: src/Runtime/StatementShape.cs:56; src/Runtime/TypedStatements.cs:80.
// Fix: reject modifying descendants of a read root, or propagate their write
// effect into the compiled statement and replica check.
public sealed class L2ReplicaCteTests
{
    [SkippableTheory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task A_read_root_cannot_delete_from_the_replica(
        bool compiled, bool rows)
    {
        await using var run = await RunDatabase.OpenAsync(
            "postgres", replica: true);

        await run.SeedAsync((1L, "primary", 1, (string?)null));

        // Raw() supplies the appropriate driver. Redirect this one connection
        // to the helper's second, ordinary writable temporary database.
        await using (var seed = run.Raw())
        {
            seed.ConnectionString = run.Replica!;
            await seed.OpenAsync();
            await using var command = seed.CreateCommand();
            command.CommandText =
                "INSERT INTO rs_items (id, name, rank) VALUES (2, 'replica', 1)";
            await command.ExecuteNonQueryAsync();
        }

        Assert.Equal(1L, await run.CountAsync(database: run.Replica));

        Node tree = new Select(
            [new Call(Fn.Count, [new Star()])],
            new TableRef("d"),
            With: new With([
                new CommonTable(
                    "d",
                    new Delete(
                        new TableRef("rs_items"),
                        Returning: new Returning([new ColumnRef("id")])))
            ]));

        var reads = run.Db.ForReads();
        var error = await Record.ExceptionAsync(async () =>
        {
            if (compiled)
            {
                var statement = StatementCompiler.Compile(
                    tree, run.Provider, StatementKind.Read);
                if (rows)
                    await reads.RowsAsync(statement, r => r.GetInt64(0));
                else
                    await reads.ScalarAsync<long>(statement);
            }
            else
            {
                if (rows)
                    await reads.RowsAsync(tree, r => r.GetInt64(0));
                else
                    await reads.ScalarAsync<long>(tree);
            }
        });

        // On HEAD this is zero: this assertion witnesses an actual deletion,
        // rather than merely trusting a recorded command's classification.
        Assert.Equal(1L, await run.CountAsync(database: run.Replica));
        Assert.Equal(1L, await run.CountAsync());
        Assert.Empty(run.Sink.Statements);

        Assert.True(
            error is ArgumentException ||
            error is InvalidOperationException &&
            error.Message.Contains(
                "needs the primary database", StringComparison.Ordinal),
            error?.ToString() ?? "The modifying CTE was accepted.");
    }
}
