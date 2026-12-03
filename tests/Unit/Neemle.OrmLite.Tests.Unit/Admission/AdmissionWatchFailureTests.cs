using System.Reflection;
using Neemle.OrmLite.Tests.Unit.Exclusive;

namespace Neemle.OrmLite.Tests.Unit.Admission;

// ORML-142 (attack review, F-N1): a waiter is queued before its token is watched. If watching the token fails, nothing is
// left to take the waiter out of the queue, so the next place that came back would be handed to a caller that is gone.
// The queue is internal and the tier has no friend access to it, so it is driven by reflection (as the registry test
// reads it) and the watch is replaced by one that fails, the only way to make the registration of a real token fail.
public sealed class AdmissionWatchFailureTests
{
    private const BindingFlags Members = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    private static readonly Type QueueType = typeof(OrmLite).Assembly.GetType("Neemle.OrmLite.Admission", throwOnError: true)!;

    private static object Queue(int limit, Func<CancellationToken, Action<object?>, object?, CancellationTokenRegistration> watch)
    {
        var queue = Activator.CreateInstance(QueueType, limit)!;
        QueueType.GetProperty("Watch", Members)!.SetValue(queue, watch);
        return queue;
    }

    private static async Task<object> EnterAsync(object queue, CancellationToken ct)
    {
        var entered = QueueType.GetMethod("EnterAsync", Members)!.Invoke(queue, [false, ct])!;
        var task = (Task)entered.GetType().GetMethod("AsTask")!.Invoke(entered, null)!;
        await task;
        return task.GetType().GetProperty("Result")!.GetValue(task)!;
    }

    private static void Release(object slot) => slot.GetType().GetMethod("Release", Members)!.Invoke(slot, null);

    [Fact(DisplayName = "a waiter whose token cannot be watched leaves the queue with the failure and is never handed a place")]
    public async Task A_failed_registration_takes_the_waiter_out_of_the_queue()
    {
        var queue = Queue(1, (_, _, _) => throw new InvalidOperationException("the token could not be watched"));
        var holder = await EnterAsync(queue, CancellationToken.None).Within();
        using var source = new CancellationTokenSource();

        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => EnterAsync(queue, source.Token).Within());
        Assert.Equal("the token could not be watched", failure.Message);

        var next = EnterAsync(queue, CancellationToken.None);
        Release(holder);

        Release(await next.Within());
        Release(await EnterAsync(queue, CancellationToken.None).Within());
    }

    [Fact(DisplayName = "a waiter that is handed a place in the instant its token fails to be watched returns that place")]
    public async Task A_place_granted_before_the_failure_goes_back()
    {
        object? holder = null;
        var queue = Queue(1, (_, _, _) =>
        {
            Release(holder!);
            throw new InvalidOperationException("the token could not be watched");
        });
        holder = await EnterAsync(queue, CancellationToken.None).Within();
        using var source = new CancellationTokenSource();

        await Assert.ThrowsAsync<InvalidOperationException>(() => EnterAsync(queue, source.Token).Within());

        Release(await EnterAsync(queue, CancellationToken.None).Within());
    }

    [Fact(DisplayName = "a token that can be watched keeps working through the same path: cancelling a queued waiter leaves it and keeps no place")]
    public async Task A_watched_waiter_still_leaves_on_cancel()
    {
        var queue = Queue(1, static (token, callback, state) => token.UnsafeRegister(callback, state));
        var holder = await EnterAsync(queue, CancellationToken.None).Within();
        using var source = new CancellationTokenSource();

        var waiter = EnterAsync(queue, source.Token);
        await Wait.StaysPending(waiter);
        await source.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiter.Within());

        Release(holder);
        Release(await EnterAsync(queue, CancellationToken.None).Within());
    }
}
