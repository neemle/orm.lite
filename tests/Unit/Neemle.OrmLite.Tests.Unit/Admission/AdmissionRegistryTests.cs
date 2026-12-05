using System.Collections;
using System.Data.Common;
using System.Reflection;
using System.Runtime.CompilerServices;
using Neemle.OrmLite.Tests.Unit.Exclusive;

namespace Neemle.OrmLite.Tests.Unit.Admission;

// ORML-142 S12 (AC-142-11, ADR D6/D12): admission state has no registry of its own. The per-database queue (SQLite) is a
// field of the database's gate, and the queue of a pooled data source is an instance-level weak table of that same gate,
// so whatever evicts or re-keys a gate does so for admission too, and an entry dies with its data source. Reflection reaches
// the internal registry without a new InternalsVisibleTo grant.
public sealed class AdmissionRegistryTests
{
    private const BindingFlags All = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic
        | BindingFlags.DeclaredOnly;

    private static readonly Assembly Runtime = typeof(OrmLite).Assembly;

    private static Type Internal(string name) => Runtime.GetType("Neemle.OrmLite." + name, throwOnError: true)!;

    private static IEnumerable<FieldInfo> StaticFields(Type type) =>
        type.GetFields(All).Where(f => f.IsStatic && !f.IsLiteral);

    // ORML-445 (701.1, a necessary edit): s_gates is now a weak-value GateRegistry; its entries are the registry's map.
    private static IDictionary Gates()
    {
        var registry = Internal("DatabaseGate")
            .GetField("s_gates", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
        return (IDictionary)registry.GetType()
            .GetField("_entries", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(registry)!;
    }

    private static object GateOf(DbDataSource source) =>
        typeof(GatedDataSource).GetProperty("Gate", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(source)!;

    [Fact(DisplayName = "contexts over many distinct databases leave one retained gate each while their data sources"
        + " live and no other per-database object: the gate registry is the only one")]
    public async Task One_registry_holds_the_per_database_state()
    {
        const int Databases = 40;
        var marker = "admission-registry-" + Guid.NewGuid().ToString("N") + "-";
        var rigs = new List<GateRig>();
        for (var i = 0; i < Databases; i++)
        {
            var rig = GateRig.Of(marker + i, defaults: new RigDefaults { DefaultMaxActive = _ => 1, PerDatabase = true });
            using var _ = DbLane.Enter(DbLaneKind.Request);
            await (await rig.DataSource.OpenConnectionAsync().AsTask().Within()).DisposeAsync();
            await rig.Context.DisposeAsync();
            rigs.Add(rig);
        }

        var retained = Gates().Keys.Cast<string>().Count(key => key.Contains(marker, StringComparison.Ordinal));
        Assert.Equal(Databases, retained);
        Assert.Empty(StaticFields(Internal("Admission")));
        Assert.Empty(StaticFields(Internal("AdmissionSlot")));
        Assert.Empty(StaticFields(Internal("AdmissionPlan")));
        Assert.Equal(["s_gates"], StaticFields(Internal("DatabaseGate")).Select(f => f.Name).Order().ToArray());
        Assert.Equal(["s_leases"], StaticFields(typeof(GatedDataSource)).Select(f => f.Name).Order().ToArray());
        // The rigs stay referenced through the count and every assertion above. That the registry holds each gate while
        // its data source lives is pinned by GateRegistryTests and GateLifetimeTests, not by this count, which also
        // counts the shells of reclaimed gates.
        GC.KeepAlive(rigs);
    }

    [Fact(DisplayName = "the queue of a pooled data source is one instance-level weak table on the gate, and the queue holds no reference to its data source")]
    public void The_per_source_queue_is_an_instance_weak_table()
    {
        var gate = Internal("DatabaseGate");
        var tables = gate.GetFields(All).Where(f => f.FieldType.IsGenericType
            && f.FieldType.GetGenericTypeDefinition() == typeof(ConditionalWeakTable<,>)).ToArray();

        var table = Assert.Single(tables);
        Assert.False(table.IsStatic);
        Assert.Equal([typeof(DbDataSource), Internal("Admission")], table.FieldType.GetGenericArguments());
        Assert.DoesNotContain(Internal("Admission").GetFields(All),
            f => typeof(DbDataSource).IsAssignableFrom(f.FieldType) || f.FieldType == typeof(GatedDataSource)
                || f.FieldType == gate || typeof(ISqlProvider).IsAssignableFrom(f.FieldType));
    }

    [Fact(DisplayName = "when the data source is unreachable its entry is gone from the gate's table and nothing static keeps it or its queue")]
    public void An_entry_dies_with_its_data_source()
    {
        var (gate, replica) = Lease();
        var table = Assert.Single(gate.GetType().GetFields(All), f => f.FieldType.IsGenericType
            && f.FieldType.GetGenericTypeDefinition() == typeof(ConditionalWeakTable<,>)).GetValue(gate)!;
        Assert.Equal(1, Entries(table));

        // Other tests run in this process at the same time: give the collector blocking, forced rounds until the source is
        // gone or the bound (about 3 seconds) passes.
        var watch = System.Diagnostics.Stopwatch.StartNew();
        while ((replica.IsAlive || Entries(table) != 0) && watch.Elapsed < TimeSpan.FromSeconds(3))
        {
            GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
            Thread.Sleep(20);
        }

        Assert.False(replica.IsAlive, "the data source is still reachable: something keeps it");
        Assert.Equal(0, Entries(table));
    }

    // A context over a pooled replica that took one lease through it, then let go of everything; the gate is kept. The
    // factory holds nothing of the replica (it recognises it by name), so only the library could keep it alive.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (object Gate, WeakReference Replica) Lease()
    {
        var replica = new GateSource("registry-replica", new GateLog());
        var factory = new PoolFactory("admission-registry-pool-" + Guid.NewGuid().ToString("N"));
        ProviderRegistry.Register(factory);
        var context = OrmLite.OpenAsync(new OrmLiteOptions { Provider = factory.Id, ReplicaDataSource = replica })
            .GetAwaiter().GetResult();
        var reads = context.ForReads().DataSource;
        using (DbLane.Enter(DbLaneKind.Request))
            reads.OpenConnectionAsync().AsTask().GetAwaiter().GetResult().DisposeAsync().AsTask().GetAwaiter().GetResult();
        var gate = GateOf(reads);
        context.DisposeAsync().AsTask().GetAwaiter().GetResult();
        return (gate, new WeakReference(replica));
    }

    private sealed class PoolFactory(string id) : IProviderFactory
    {
        private readonly GateLog _log = new();
        private readonly string _key = GateRig.NewKey();

        public string Id => id;

        public ISqlProvider CreateProvider(OrmLiteOptions options) => new GateProvider(_log) { Key = _key };

        public DbDataSource CreateDataSource(OrmLiteOptions options, DbLaneKind lane) => new GateSource(lane.ToString(), _log);

        public DbDataSource? CreateReplicaDataSource(OrmLiteOptions options) => options.ReplicaDataSource;

        public int? DefaultMaxActive(DbDataSource source) =>
            source.ConnectionString.Contains("registry-replica", StringComparison.Ordinal) ? 2 : null;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int Entries(object table) => ((IEnumerable)table).Cast<object>().Count();
}
