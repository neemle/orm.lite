// §803 FULL proposal (ORML-292, FULL, round 2); placed unchanged except that the test is HELD (see Held).
using System.Data.Common;
using System.Runtime.CompilerServices;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Tests.Unit.Doubles;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Runtime;

public sealed class ConstraintBindingLifetimeTests
{
    // HELD (§803.8): the routing item ORML-350 owes the fix, so this test cannot pass at this commit. Remove this
    // constant and the Skip that names it when ORML-350 lands; the test must then pass.
    private const string Held = "HELD (§803.8): ORML-350 owes the fix. A disposed unit of work leaves its provider attached to a retained connection (803 FULL round 2 F3).";

    [Fact(Skip = Held)]
    public void Disposed_unit_releases_provider_while_connection_is_retained()
    {
        var (connection, provider) = CreateDisposedUnit();

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        var retained = provider.IsAlive;
        GC.KeepAlive(connection);

        Assert.False(retained,
            "The completed unit still roots its provider through its connection.");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (DbConnection Connection, WeakReference Provider)
        CreateDisposedUnit()
    {
        using var source = new FaultingDataSource(new DriverFault("unused"));
        var provider = new ForwardingProvider();
        var weak = new WeakReference(provider);
        var context = new OrmContext(source, provider);
        var unit = UnitOfWork.BeginAsync(context).GetAwaiter().GetResult();
        var connection = unit.Connection;

        // No command executes: this isolates the connection registration.
        unit.DisposeAsync().GetAwaiter().GetResult();
        context.DisposeAsync().GetAwaiter().GetResult();

        return (connection, weak);
    }

    private sealed class ForwardingProvider : ISqlProvider
    {
        public string Id => PostgresProvider.Instance.Id;
        public CapabilitySet Capabilities =>
            PostgresProvider.Instance.Capabilities;
        public ISerializer CreateSerializer() =>
            PostgresProvider.Instance.CreateSerializer();
        public Node Lower(Node tree) =>
            PostgresProvider.Instance.Lower(tree);

        public ConstraintViolationException? ClassifyConstraintViolation(
            DbException error) =>
            PostgresProvider.Instance.ClassifyConstraintViolation(error);
    }
}
