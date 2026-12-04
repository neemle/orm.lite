using System.Runtime.InteropServices;
using Microsoft.Data.Sqlite;
using Neemle.OrmLite.Generated;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Integration.Sharding;

// One scratch directory of real SQLite files per test, and what this host is expected to do with it. On the admitted
// profile (Linux, an admitted architecture, a local ext4 scratch) the sharding is positive and every file is inspected
// by the oracle; anywhere else the SAME call must be refused with the typed profile refusal and leave no file behind,
// so no test is skipped on a host that cannot run it. A CI host the policy admits whose scratch is not ext4 is a
// failure, not a quiet route to the refusal (ShardProfileTests).
internal sealed class ShardHarness : IDisposable
{
    internal const string ScratchVariable = "ORMLITE_SHARD_SCRATCH";

    internal static readonly Guid SetId = Guid.Parse("a1b2c3d4-0000-4000-8000-00000000d133");

    internal ShardHarness(int slots = 2)
    {
        SqliteProviderFactory.Register();
        var root = Environment.GetEnvironmentVariable(ScratchVariable) is { Length: > 0 } given ? given
            : Path.GetTempPath();
        Directory = Path.Combine(root, "shard-it-" + Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(Directory);
        Slots = slots;
    }

    internal string Directory { get; }

    internal int Slots { get; }

    internal static bool Admitted => SqliteShardProfile.Admits(SqliteShardHost.Current());

    // Positive when the policy admits this host and the scratch really is ext4 (read without the library's parser).
    internal bool Positive => Admitted && RawMountInfo.Of(Directory) is { Type: "ext4" };

    internal string PathOf(int slot) => Path.Combine(Directory, "orders-" + slot + ".db");

    internal ShardLayout Layout(int version = 1, Guid? set = null) => new(set ?? SetId, version, Directory,
        Enumerable.Range(0, Slots).Select(i => new ShardSlot(i, new OrmLiteOptions { Provider = "sqlite", Path
            = PathOf(i) })).ToList());

    internal static ShardBinding<ShardOrder> Binding() => ShardBinding<ShardOrder>.Create(
        ShardOrderOrm.Descriptor, ShardOrderOrm.Map, ShardOrderOrm.Values,
        new ShardKeys<ShardOrder>(nameof(ShardOrder.Customer), o => o.Customer, nameof(ShardOrder.Id), o => o.Id));

    internal Task<ShardedTable<ShardOrder>> OpenAsync(ShardLayout? layout = null) =>
        OrmLite.OpenShardedAsync(layout ?? Layout(), Binding());

    // The full table with its optional column, in one version.
    internal static ShardMigrationPlan Baseline() => Binding().Baseline("v1");

    internal static ShardOrder Order(long customer, string note = "n", Guid? id = null) =>
        new() { Id = id ?? Guid.NewGuid(), Customer = customer, Note = note };

    internal async Task<ShardedTable<ShardOrder>> InitializedAsync(ShardMigrationPlan? plan = null)
    {
        var table = await OpenAsync();
        await table.MigrateAsync(plan ?? Baseline());
        return table;
    }

    // Removes a database file with the sidecars a read-only inspection can leave behind (a read-only last connection
    // cannot delete them): the loss of a whole file, as an operator would see it.
    internal static void Remove(string path)
    {
        foreach (var suffix in new[] { "", "-wal", "-shm", "-journal" })
            if (File.Exists(path + suffix)) File.Delete(path + suffix);
    }

    // What a host that cannot run the positive path must see for the same call, and that nothing was created.
    internal async Task AssertRefusedAsync()
    {
        var refusal = await Assert.ThrowsAsync<ShardingRefusedException>(() => OpenAsync());
        Assert.True(refusal.Kind is ShardingRefusalKind.UnsupportedProfile or ShardingRefusalKind.UnsafeLocation,
            "expected a profile refusal, got " + refusal.Kind);
        Assert.Empty(System.IO.Directory.GetFileSystemEntries(Directory));
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (System.IO.Directory.Exists(Directory)) System.IO.Directory.Delete(Directory, true);
    }
}
