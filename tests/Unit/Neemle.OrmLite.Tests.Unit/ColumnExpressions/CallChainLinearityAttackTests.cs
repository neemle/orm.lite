// Provenance (section 803.8): ORML-280, FULL, round 2. Reviewer-authored source, placed unchanged except for this header line.
using System.Diagnostics;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.ColumnExpressions;

public sealed class CallChainLinearityAttackTests
{
    private const int LargeStack = 256 * 1024 * 1024;

    private static ColumnPredicate LowerChain(int depth)
    {
        var term = ColumnValue.Column("a");
        for (var i = 0; i < depth; i++) term = ColumnValue.Lower(term);
        return ColumnPredicate.Equal(term, ColumnValue.Text("x"));
    }

    private static double BestMilliseconds(Action work)
    {
        work();
        var best = double.MaxValue;
        for (var round = 0; round < 3; round++)
        {
            var watch = Stopwatch.StartNew();
            work();
            best = Math.Min(best, watch.Elapsed.TotalMilliseconds);
        }
        return best;
    }

    [Fact(DisplayName = "ATTACK-2 rendering a call chain with no decimal takes under 3x for twice the depth, on SQLite and on the PostgreSQL control", Skip = "HELD (section 803.8): ORML-524 owes linear rendering of a nested call chain on SQLite (ORML-280 FULL round 2, finding R3-04, attempt A2)")]
    public void Call_chain_without_decimal_renders_in_linear_time()
    {
        var shallow = LowerChain(10000).ToNode();
        var deep = LowerChain(20000).ToNode();
        var sqliteShallow = 0d;
        var sqliteDeep = 0d;
        var pgShallow = 0d;
        var pgDeep = 0d;

        var thread = new Thread(() =>
        {
            sqliteShallow = BestMilliseconds(() => SqliteProvider.Instance.CreateSerializer().Fragment(shallow));
            sqliteDeep = BestMilliseconds(() => SqliteProvider.Instance.CreateSerializer().Fragment(deep));
            pgShallow = BestMilliseconds(() => PostgresProvider.Instance.CreateSerializer().Fragment(shallow));
            pgDeep = BestMilliseconds(() => PostgresProvider.Instance.CreateSerializer().Fragment(deep));
        }, LargeStack);
        thread.Start();
        thread.Join();

        Assert.True(pgDeep < 3 * pgShallow, $"control: PostgreSQL ratio {pgDeep / pgShallow:F2}");
        Assert.True(sqliteDeep < 3 * sqliteShallow, $"SQLite ratio {sqliteDeep / sqliteShallow:F2} (shallow {sqliteShallow:F1} ms, deep {sqliteDeep:F1} ms)");
    }
}
