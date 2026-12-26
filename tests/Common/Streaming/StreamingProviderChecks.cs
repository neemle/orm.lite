using Xunit;

namespace Neemle.OrmLite.Tests.Streaming;

internal static partial class StreamingProviderChecks
{
    internal static async Task<List<T>> CollectAsync<T>(QueryStream<T> stream)
    {
        var rows = new List<T>();
        await using var e = stream.GetAsyncEnumerator();
        while (await e.MoveNextAsync()) rows.Add(e.Current);
        var end = await e.Completion;
        Assert.Equal(QueryStreamStopReason.Completed, end.Reason);
        Assert.True(end.CleanupSucceeded);
        return rows;
    }
}
