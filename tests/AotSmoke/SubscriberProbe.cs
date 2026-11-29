using Neemle.OrmLite;
using Neemle.OrmLite.Generated;
using Neemle.OrmLite.Postgres;

namespace AotSmoke;

// ORML-127: a NativeAOT consumer registers typed subscribers and the generated insert, update and delete dispatch to them.
// Each Before hook vetoes, so no call reaches the idle source (which would refuse to open a connection).
internal static class SubscriberProbe
{
    private sealed class Veto(List<string> trace) : IEntitySubscriber<AotCalculatedItem>
    {
        public ValueTask BeforeInsertAsync(AotCalculatedItem entity) => Stop("insert");

        public ValueTask BeforeUpdateAsync(AotCalculatedItem entity) => Stop("update");

        public ValueTask BeforeDeleteAsync(IReadOnlyList<object?> key) => Stop("delete");

        private ValueTask Stop(string what)
        {
            trace.Add(what);
            throw new OperationCanceledException(what);
        }
    }

    internal static async Task<bool> RunAsync()
    {
        var trace = new List<string>();
        var db = new OrmContext(new IdleSource(), PostgresProvider.Instance).Subscribe(new Veto(trace));
        var item = new AotCalculatedItem { Id = Guid.NewGuid(), Label = "x" };
        await Vetoed(() => AotCalculatedItemOrm.InsertAsync(db, item));
        await Vetoed(() => AotCalculatedItemOrm.UpdateAsync(db, item));
        await Vetoed(() => AotCalculatedItemOrm.DeleteAsync(db, item.Id));
        return trace.SequenceEqual(["insert", "update", "delete"]);
    }

    private static async Task Vetoed(Func<Task> call)
    {
        try
        {
            await call();
        }
        catch (OperationCanceledException)
        {
        }
    }
}
