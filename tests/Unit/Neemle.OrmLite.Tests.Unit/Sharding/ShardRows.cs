using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.Sharding;

// The shapes the sharding tests share, on doubles only: one plain entity described by hand (the Unit tier has no
// generator output), a recording provider that implements the optional sharding port, and slots that answer from a
// script. Nothing here opens a file or a connection.
internal sealed record ShardRow(Guid Id, long Customer, string Note);

internal static class ShardFixtures
{
    internal const string FakeProvider = "shard-fake";

    internal static EntityDescriptor Descriptor() =>
        EntityDescriptor.Of(typeof(ShardRow).FullName!, "shard_rows", false)
            .Property("Id", "id", ColumnType.Uuid, false, true)
            .Property("Customer", "customer", ColumnType.Int64, false, false)
            .Property("Note", "note", ColumnType.Text, false, false);

    internal static ShardBinding<ShardRow> Binding(EntityDescriptor? descriptor = null) =>
        ShardBinding<ShardRow>.Create(descriptor ?? Descriptor(), r => new ShardRow(r.GetGuid(0), r.GetInt64(1),
            r.GetString(2)),
            row => OrmExec.Row(row.Id, row.Customer, row.Note),
            new ShardKeys<ShardRow>(nameof(ShardRow.Customer), r => r.Customer, nameof(ShardRow.Id), r => r.Id));

    internal static ShardLayout Layout(int slots = 2, string provider = FakeProvider, Action<OrmLiteOptions>? tweak
        = null)
    {
        var list = new List<ShardSlot>();
        for (var i = 0; i < slots; i++)
        {
            var options = new OrmLiteOptions { Provider = provider, Path = "/scratch/s" + i + ".db" };
            tweak?.Invoke(options);
            list.Add(new ShardSlot(i, options));
        }
        return new ShardLayout(Guid.Parse("11111111-2222-3333-4444-555555555555"), 1, "/scratch", list);
    }

    // The statements a double's registered provider was asked for, in order.
    internal sealed class Journal
    {
        internal List<string> Calls { get; } = [];
    }

    // ProviderRegistry keeps the first factory of a type for an id, so there is ONE double and a test resets it.
    internal static readonly FakeFactory Factory = new();

    internal static (FakeFactory Factory, Journal Journal, FakeSlots Slots) Reset()
    {
        var journal = new Journal();
        var slots = new FakeSlots(journal);
        Factory.Slots = slots;
        Factory.Admitted = null;
        ProviderRegistry.Register(Factory);
        return (Factory, journal, slots);
    }

    internal sealed class FakeFactory : IProviderFactory, IShardingProvider
    {
        internal ShardSnapshot? Admitted { get; set; }

        internal FakeSlots Slots { get; set; } = null!;

        public string Id => FakeProvider;

        public ISqlProvider CreateProvider(OrmLiteOptions options) => SqliteProvider.Instance;

        public System.Data.Common.DbDataSource CreateDataSource(OrmLiteOptions options, DbLaneKind lane) =>
            throw new NotSupportedException("the double has no data source");

        public ValueTask<IShardSlots> AdmitAsync(ShardSnapshot snapshot, CancellationToken ct)
        {
            Admitted = snapshot;
            return ValueTask.FromResult<IShardSlots>(Slots);
        }
    }

    internal sealed class FakeSlots(Journal journal) : IShardSlots
    {
        internal Func<int, ShardSlotState> State { get; set; } = _ => ShardSlotState.Absent;

        internal Func<int, Exception?> FailMigrate { get; set; } = _ => null;

        internal Func<int, Exception?> FailInspectAfter { get; set; } = _ => null;

        internal Dictionary<int, List<string>> Applied { get; } = [];

        internal Dictionary<int, bool> Created { get; } = [];

        private readonly Dictionary<int, int> _inspects = [];

        internal ISqlProvider? Provider { get; set; }

        internal Func<int, CancellationToken, Task<UnitOfWork>>? Begin { get; set; }

        public ISqlProvider SqlProvider => Provider ?? SqliteProvider.Instance;

        public Task<UnitOfWork> BeginAsync(int slot, CancellationToken ct) =>
            Begin?.Invoke(slot, ct) ?? throw new NotSupportedException("the double has no unit of work");

        public ValueTask<ShardSlotState> InspectAsync(int slot, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            _inspects[slot] = _inspects.GetValueOrDefault(slot) + 1;
            journal.Calls.Add("inspect " + slot);
            if (_inspects[slot] > 1 && FailInspectAfter(slot) is { } unreadable) throw unreadable;
            var exists = Created.GetValueOrDefault(slot) || State(slot).Exists;
            var versions = Applied.TryGetValue(slot, out var done) ? done : State(slot).AppliedVersions.ToList();
            return ValueTask.FromResult(new ShardSlotState(exists, versions));
        }

        public ValueTask CreateAsync(int slot, CancellationToken ct)
        {
            journal.Calls.Add("create " + slot);
            Created[slot] = true;
            return ValueTask.CompletedTask;
        }

        public Task MigrateAsync(int slot, IReadOnlyList<MigrationContribution> plan, CancellationToken ct)
        {
            journal.Calls.Add("migrate " + slot);
            if (FailMigrate(slot) is { } failure) return Task.FromException(failure);
            Applied[slot] = plan.Select(c => c.Version).OrderBy(v => v, StringComparer.Ordinal).ToList();
            return Task.CompletedTask;
        }

        public ValueTask DisposeAsync()
        {
            journal.Calls.Add("dispose");
            return ValueTask.CompletedTask;
        }
    }
}
