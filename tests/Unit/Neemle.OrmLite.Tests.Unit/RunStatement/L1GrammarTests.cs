// Provenance (ORML-290, FULL, round 1): reviewer-authored, placed unchanged except this header. Admitted FAILS of an INTRODUCED
// defect (finding L1): DEV fixes the implementation, never this test, and re-runs it to a pass.
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.RunStatement;

// MAJOR | INTRODUCED: the new execution boundary accepts forbidden grammar
// assembled from individually allowed nodes. Serializer permissiveness predates it.
// Source: src/Runtime/StatementShape.cs:73.
// Fix: validate parent/slot grammar, including Select.Joins, before compilation
// and before granting a compiled statement its runnable marker.
public sealed class L1GrammarTests
{
    public static IEnumerable<object[]> Cases()
    {
        foreach (var example in new[] { "into", "session-lock", "abs" })
        foreach (var where in example == "abs"
                     ? new[] { "context" }
                     : new[] { "context", "unit" })
        foreach (var compiled in new[] { false, true })
        foreach (var rows in new[] { false, true })
            yield return new object[] { example, where, compiled, rows };
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task Token_composition_is_refused_before_any_command(
        string example, string where, bool compiled, bool rows)
    {
        ISqlProvider provider = example == "abs"
            ? SqliteProvider.Instance
            : PostgresProvider.Instance;

        await using var open = await OpenTarget.OpenAsync(where, provider);
        var connectionsBefore = open.Store.Opened;

        Node tree = example switch
        {
            "into" => new Select(
                [new Aliased(new IntLit(1), "n")],
                Joins: [new AliasRef("INTO"), new TableRef("made")]),

            "session-lock" => new Select(
                [new AliasRef("pg_advisory_lock")],
                Joins: [new Group(new IntLit(290))]),

            "abs" => new Select(
                [new AliasRef("abs")],
                Joins: [new Group(new IntLit(-1))]),

            _ => throw new ArgumentOutOfRangeException(nameof(example))
        };

        // Include Compile in the assertion: either compilation or execution
        // may become the boundary that rejects this tree.
        await Assert.ThrowsAnyAsync<ArgumentException>(async () =>
        {
            if (compiled)
            {
                var statement = StatementCompiler.Compile(
                    tree, provider, StatementKind.Read);
                if (rows)
                    await open.Target.RowsAsync(statement, _ => 0);
                else
                    await open.Target.ScalarAsync<long>(statement);
            }
            else
            {
                if (rows)
                    await open.Target.RowsAsync(tree, _ => 0);
                else
                    await open.Target.ScalarAsync<long>(tree);
            }
        });

        Assert.Empty(open.Store.Commands);
        Assert.Equal(connectionsBefore, open.Store.Opened);
    }
}
