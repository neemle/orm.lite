namespace Neemle.OrmLite.Tests.Unit.RelationLoadingOwnerCleanup;

internal sealed class OwnerRelease(OwnerFaultPlan plan) : IAsyncDisposable
{
    public ValueTask DisposeAsync() { plan.Resource("release"); return ValueTask.CompletedTask; }
}
