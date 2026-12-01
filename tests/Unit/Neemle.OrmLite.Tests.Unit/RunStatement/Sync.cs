using Xunit;
using Xunit.Sdk;

namespace Neemle.OrmLite.Tests.Unit.RunStatement;

/// <summary>
/// An argument refusal of the executor is thrown by the call itself, before any task exists. Assert.Throws on a
/// task-returning call is rejected by the xUnit analyzer, and ThrowsAsync would also accept a refusal that only arrives
/// inside the returned task, so this asserts the call throws and returns nothing.
/// </summary>
internal static class Sync
{
    internal static T Throws<T>(Func<Task> call) where T : Exception
    {
        Task returned;
        try
        {
            returned = call();
        }
        catch (Exception thrown)
        {
            return Assert.IsType<T>(thrown);
        }
        returned.ContinueWith(static t => _ = t.Exception, TaskScheduler.Default);
        throw new XunitException("the call returned a task; the refusal belongs at the call, before any task");
    }
}
