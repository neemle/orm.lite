using Neemle.OrmLite.Tests.SoftDelete.Fixtures;
using Neemle.OrmLite;

namespace Neemle.OrmLite.Tests.SoftDelete.Reads;

public sealed record RootReadPath(
    string Name,
    string[] Members,
    Func<Query<SoftRoot>, Task<long[]>> Run,
    long[] Live,
    long[] AllRows)
{
    public static readonly IReadOnlyList<RootReadPath> Census =
    [
        new("ToListAsync", [nameof(Query<SoftRoot>.ToListAsync), nameof(Query<SoftRoot>.RenderSelect)],
            async q => (await q.OrderBy(r => r.Rank).ToListAsync()).Select(r => (long)r.Rank).ToArray(),
            [SoftDeleteDb.LiveRank], [SoftDeleteDb.LiveRank, SoftDeleteDb.DeletedRank]),

        new("FirstOrDefaultAsync", [nameof(Query<SoftRoot>.FirstOrDefaultAsync)],
            async q => [(await q.OrderByDescending(r => r.Rank).FirstOrDefaultAsync())!.Rank],
            [SoftDeleteDb.LiveRank], [SoftDeleteDb.DeletedRank]),

        new("CountAsync", [nameof(Query<SoftRoot>.CountAsync)],
            async q => [await q.CountAsync()],
            [1], [2]),

        new("SumAsync", [nameof(Query<SoftRoot>.SumAsync)],
            async q => [await q.SumAsync(r => r.Rank)],
            [SoftDeleteDb.LiveRank], [SoftDeleteDb.LiveRank + SoftDeleteDb.DeletedRank]),

        new("ScalarAsync", [nameof(Query<SoftRoot>.ScalarAsync), nameof(Query<SoftRoot>.RenderScalar)],
            async q =>
            {
                var rank = await q.Where(r => r.Name == SoftDeleteDb.DeletedName).ScalarAsync<object?>(r => r.Rank);
                return [rank is null ? -1 : Convert.ToInt64(rank)];
            },
            [-1], [SoftDeleteDb.DeletedRank]),

        new("AnyAsync", [nameof(Query<SoftRoot>.AnyAsync)],
            async q => [await q.Where(r => r.Name == SoftDeleteDb.DeletedName).AnyAsync() ? 1 : 0],
            [0], [1]),

        new("AggregatesAsync", [nameof(Query<SoftRoot>.AggregatesAsync), nameof(Query<SoftRoot>.RenderAggregates)],
            async q => (await q.AggregateCount().AggregateSum(r => r.Rank).AggregatesAsync()).Select(Convert.ToInt64).ToArray(),
            [1, SoftDeleteDb.LiveRank], [2, SoftDeleteDb.LiveRank + SoftDeleteDb.DeletedRank]),

        new("ProjectAsync", [nameof(Query<SoftRoot>.ProjectAsync), nameof(Query<SoftRoot>.RenderProject)],
            async q => (await q.OrderBy(r => r.Rank).ProjectAsync([r => r.Rank], reader => Convert.ToInt64(reader.GetValue(0)))).ToArray(),
            [SoftDeleteDb.LiveRank], [SoftDeleteDb.LiveRank, SoftDeleteDb.DeletedRank]),

        new("ProjectionAsync", [nameof(Query<SoftRoot>.ProjectionAsync), nameof(Query<SoftRoot>.RenderProjection)],
            async q => (await q.ProjectColumn(r => r.Rank).OrderBy(r => r.Rank).ProjectionAsync(reader => Convert.ToInt64(reader.GetValue(0)))).ToArray(),
            [SoftDeleteDb.LiveRank], [SoftDeleteDb.LiveRank, SoftDeleteDb.DeletedRank]),

        // ORML-124, standing §701.1 approval (memory process:roster-test-approval): a hierarchy read walks a type by
        // its single [Key]; the soft root is registered without one, so both reads refuse before any statement and
        // no row, live or soft-deleted, comes back. The live filter over a walked tree is executed in
        // tests/Integration/Neemle.OrmLite.Tests.Integration (HierarchySuite, soft-deleted branch).
        new("AncestorsAsync and DescendantsAsync",
            [nameof(Query<SoftRoot>.AncestorsAsync), nameof(Query<SoftRoot>.DescendantsAsync)],
            async q =>
            [
                await RefusedAsync(() => q.AncestorsAsync(r => r.Id, SoftDeleteDb.LiveRootId)),
                await RefusedAsync(() => q.DescendantsAsync(r => r.Id, SoftDeleteDb.DeletedRootId)),
            ],
            [1, 1], [1, 1]),
    ];

    private static async Task<long> RefusedAsync(Func<Task<List<SoftRoot>>> read)
    {
        try
        {
            await read();
            return 0;
        }
        catch (InvalidOperationException error) when (error.Message.Contains("has no single [Key] column", StringComparison.Ordinal))
        {
            return 1;
        }
    }

    public static RootReadPath Named(string name) => Census.Single(p => p.Name == name);
}
