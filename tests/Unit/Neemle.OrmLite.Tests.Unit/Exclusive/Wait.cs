using System.Data.Common;

namespace Neemle.OrmLite.Tests.Unit.Exclusive;

// The one bound every wait in these tests is given: a hang is a failure, never a stuck run.
internal static class Wait
{
    internal static readonly TimeSpan Bound = TimeSpan.FromSeconds(20);

    // How long a call that must stay pending is watched for: a margin, not a synchronisation.
    internal static readonly TimeSpan Margin = TimeSpan.FromMilliseconds(300);

    internal static Task<T> Within<T>(this Task<T> task) => task.WaitAsync(Bound);

    internal static Task Within(this Task task) => task.WaitAsync(Bound);

    internal static async Task<DbConnection> OpenAsync(this GateRig rig) =>
        await rig.DataSource.OpenConnectionAsync().AsTask().Within();

    // Asserts the task is still pending after the margin (the callers whose completion would be synchronous assert
    // IsCompleted instead).
    internal static async Task StaysPending(Task task)
    {
        await Assert.ThrowsAsync<TimeoutException>(() => task.WaitAsync(Margin));
        Assert.False(task.IsCompleted);
    }
}
