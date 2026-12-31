// What this file shows (chapter 17ab)
//   Rows of ONE logical table spread over several SQLite files. The host declares a layout (a set id, a routing version,
//   one approved directory and slots 0..N-1, each a file), binds the generated descriptor of ShardOrder to its two keys, and
//   gets a ShardedTable with exactly four keyed operations (insert, get, update, delete) and a migration. A row goes to
//   the file of slot (customer modulo the slot count); the other files are never opened for it.
//
// Library features exercised here
//   OrmLite.OpenShardedAsync, ShardLayout, ShardSlot, ShardBinding, ShardKeys, ShardedTable (InsertAsync, GetAsync,
//       UpdateAsync, DeleteAsync, MigrateAsync), ShardMigrationPlan, ShardRouting.SlotOf, ShardingRefusedException.
//
// What it prints
//   17ab.1  the migration creates and stamps both files and records version v1 in each.
//   17ab.2  six customers are inserted and land in the slots their key selects; a plain SQLite driver counts the rows in a
//           copy of each file (an observer that is not the library).
//   17ab.3  the same Guid in two files is two rows: each read, the update of one and the delete of the other touch only
//           their own file; a wrong routing key in the same bucket finds, changes and removes nothing.
//   17ab.4  a second table opened over the same files reads the rows, and running the migration again changes nothing; an
//           additive version is applied to both files.
//   17ab.5  refusals: a one-slot layout, an empty key, and files that do not exist (nothing is created).
//   On a host outside the admitted file-identity profile (anything but Linux on glibc with an admitted architecture and an
//   ext4 directory) the SAME open is refused with UnsupportedProfile, no file is created and the chapter passes with one
//   line saying so. PostgreSQL has no sharding: the same open is refused with UnsupportedProvider before a connection is
//   made, and the ordinary unsharded insert, read and delete still work. ORMLITE_DEMO_SHARD_DIR names a directory on
//   a local ext4 volume to use instead of the temporary folder (a container's overlay file system is not admitted).

using Microsoft.Data.Sqlite;
using Neemle.OrmLite;
using Neemle.OrmLite.Generated;
using Neemle.OrmLite.Nodes;

namespace OrmLiteDemo;

internal static class ShardingChapter
{
    private static readonly Guid SetId = Guid.Parse("c0de1330-0000-4000-8000-00000000ab17");

    internal static async Task<int> RunAsync(string[] args)
    {
        if (args is not ["sqlite" or "postgres"])
        {
            Console.Error.WriteLine("Usage: shard sqlite|postgres");
            return 1;
        }
        // The receipt of the run: the runtime, whether the code is ahead-of-time compiled, the architecture and the provider.
        Console.WriteLine($"shard run: {System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription}, "
            + $"{(System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeSupported ? "JIT" : "NativeAOT")}, "
            + $"{System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture}, provider {args[0]}");
        var ok = args[0] == "sqlite" ? await SqliteAsync() : await PostgresAsync(null);
        Console.WriteLine(ok ? "shard chapter ok" : "shard chapter FAILED");
        return ok ? 0 : 1;
    }

    internal static async Task<bool> RunAsync(OrmContext db)
    {
        var ok = db.Provider.Id == "sqlite" ? await SqliteAsync() : await PostgresAsync(db);
        Console.WriteLine($"17ab. sharding: {(ok ? "ok" : "FAILED")}");
        return ok;
    }

    private static ShardBinding<ShardOrder> Binding() => ShardBinding<ShardOrder>.Create(
        ShardOrderOrm.Descriptor, ShardOrderOrm.Map, ShardOrderOrm.Values,
        new ShardKeys<ShardOrder>(nameof(ShardOrder.Customer), o => o.Customer, nameof(ShardOrder.Id), o => o.Id));

    private static ShardLayout Layout(string folder, int slots, string prefix) => new(SetId, 1, folder,
        Enumerable.Range(0, slots).Select(i => new ShardSlot(i, new OrmLiteOptions
        {
            Provider = "sqlite", Path = Path.Combine(folder, prefix + i + ".db"),
        })).ToList());

    private static ShardOrder Order(long customer, string note, Guid? id = null) =>
        new() { Id = id ?? Guid.NewGuid(), Customer = customer, Note = note };

    private static async Task<bool> SqliteAsync()
    {
        Neemle.OrmLite.Sqlite.SqliteProviderFactory.Register();
        var root = Environment.GetEnvironmentVariable("ORMLITE_DEMO_SHARD_DIR") is { Length: > 0 } given ? given : Path.GetTempPath();
        var folder = Path.Combine(root, "ormlite-shard-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            return await ShowAsync(folder);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(folder, true);
        }
    }

    private static async Task<bool> ShowAsync(string folder)
    {
        ShardedTable<ShardOrder> table;
        try
        {
            table = await OrmLite.OpenShardedAsync(Layout(folder, 2, "orders-"), Binding());
        }
        catch (ShardingRefusedException refusal) when (refusal.Kind == ShardingRefusalKind.UnsupportedProfile)
        {
            Console.WriteLine($"17ab. sharding is refused on this host ({refusal.Kind}); no file was created: "
                + (Directory.GetFileSystemEntries(folder).Length == 0));
            return Directory.GetFileSystemEntries(folder).Length == 0;
        }
        await using (table)
        {
            var created = await table.MigrateAsync(Binding().Baseline("v1"));
            Console.WriteLine("17ab.1 migration: " + string.Join(", ", created.Slots.Select(s => $"{s.ShardId} {s.Outcome}"
                + $" created {s.Created} [{string.Join(" ", s.AppliedVersions)}]")));
            var first = created.Complete && created.Slots.All(s => s.Created);
            var placed = await PlacementAsync(table, folder);
            var colliding = await CollidingAsync(table, folder);
            var again = await ReopenAsync(folder);
            var refused = await RefusalsAsync(folder);
            return first && placed && colliding && again && refused;
        }
    }

    private static async Task<bool> PlacementAsync(ShardedTable<ShardOrder> table, string folder)
    {
        var rows = Enumerable.Range(1, 6).Select(c => Order(c, "customer " + c)).ToList();
        foreach (var row in rows) await table.InsertAsync(row);
        var slots = string.Join(" ", rows.Select(r => $"{r.Customer}->{ShardRouting.SlotOf(r.Customer, 2)}"));
        var counts = new[] { CountRows(Path.Combine(folder, "orders-0.db")), CountRows(Path.Combine(folder, "orders-1.db")) };
        Console.WriteLine($"17ab.2 customer->slot: {slots}; rows per file: {counts[0]} and {counts[1]}");
        var read = await table.GetAsync(4, rows[3].Id);
        return counts is [3, 3] && read?.Note == "customer 4";
    }

    private static async Task<bool> CollidingAsync(ShardedTable<ShardOrder> table, string folder)
    {
        var id = Guid.NewGuid();
        await table.InsertAsync(Order(10, "even", id));
        await table.InsertAsync(Order(11, "odd", id));
        var even = await table.GetAsync(10, id);
        var odd = await table.GetAsync(11, id);
        var changed = await table.UpdateAsync(10, id, Order(10, "even v2", id));
        var wrongKey = (await table.GetAsync(12, id), await table.UpdateAsync(12, id, Order(12, "x", id)), await table.DeleteAsync(12, id));
        var removed = await table.DeleteAsync(11, id);
        Console.WriteLine($"17ab.3 same Guid in both files: read '{even?.Note}' and '{odd?.Note}', updated {changed}, "
            + $"wrong key in the same bucket: {(wrongKey.Item1 is null ? "not found" : "found")}, {wrongKey.Item2} updated, "
            + $"{wrongKey.Item3} deleted; deleted the odd one: {removed}");
        var rowsLeft = CountRows(Path.Combine(folder, "orders-0.db"));
        return even?.Note == "even" && odd?.Note == "odd" && changed == 1 && wrongKey is (null, 0, 0) && removed == 1 && rowsLeft == 4;
    }

    private static async Task<bool> ReopenAsync(string folder)
    {
        var withIndex = Binding().Baseline("v1").Then("v2",
            new CreateIndex("ix_shard_orders_note", "shard_orders", NodeList.Create([new ColumnRef("note")])));
        await using var table = await OrmLite.OpenShardedAsync(Layout(folder, 2, "orders-"), Binding());
        var rerun = await table.MigrateAsync(Binding().Baseline("v1"));
        var upgraded = await table.MigrateAsync(withIndex);
        var read = await table.GetAsync(1, (await FirstIdAsync(table, folder, 1)));
        Console.WriteLine("17ab.4 reopened: rerun " + string.Join("/", rerun.Slots.Select(s => s.Outcome))
            + ", additive version " + string.Join("/", upgraded.Slots.Select(s => $"{s.Outcome} [{string.Join(" ", s.AppliedVersions)}]"))
            + $", row still read: {read?.Note}");
        return rerun.Slots.All(s => s.Outcome == ShardSlotOutcome.AlreadyCurrent)
            && upgraded.Slots.All(s => s.Outcome == ShardSlotOutcome.Applied) && read?.Note == "customer 1";
    }

    // The id of a row whose routing key is known: the rows of 17ab.2 were created with random Guids, so read it from the file.
    private static Task<Guid> FirstIdAsync(ShardedTable<ShardOrder> table, string folder, long customer)
    {
        using var connection = Open(Path.Combine(folder, "orders-" + ShardRouting.SlotOf(customer, table.SlotCount) + ".db"));
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT id FROM shard_orders WHERE customer = $c";
        command.Parameters.AddWithValue("$c", customer);
        return Task.FromResult(Guid.Parse((string)command.ExecuteScalar()!));
    }

    private static async Task<bool> RefusalsAsync(string folder)
    {
        var one = await Kind(() => OrmLite.OpenShardedAsync(Layout(folder, 1, "one-"), Binding()));
        await using var absent = await OrmLite.OpenShardedAsync(Layout(folder, 2, "never-created-"), Binding());
        var unavailable = await Kind(() => absent.GetAsync(1, Guid.NewGuid()));
        var empty = await Kind(() => absent.GetAsync(1, Guid.Empty));
        var created = Directory.GetFiles(folder, "never-created-*").Length;
        Console.WriteLine($"17ab.5 refused: one slot {one}, files that do not exist {unavailable}, an empty key {empty}; "
            + $"files created for them: {created}");
        return one == ShardingRefusalKind.InvalidLayout && unavailable == ShardingRefusalKind.UnavailableShard
            && empty == ShardingRefusalKind.InvalidKey && created == 0;
    }

    private static async Task<ShardingRefusalKind?> Kind(Func<Task> call)
    {
        try
        {
            await call();
            return null;
        }
        catch (ShardingRefusedException refusal)
        {
            return refusal.Kind;
        }
    }

    // A plain driver on a COPY of the file, so the observer adds no sidecar to the file it looks at.
    private static long CountRows(string path)
    {
        var copy = Path.Combine(Path.GetDirectoryName(path)!, "observer-" + Guid.NewGuid().ToString("N"));
        File.Copy(path, copy);
        try
        {
            using var connection = Open(copy);
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT count(*) FROM shard_orders";
            return (long)command.ExecuteScalar()!;
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            foreach (var suffix in new[] { "", "-wal", "-shm", "-journal" })
                if (File.Exists(copy + suffix)) File.Delete(copy + suffix);
        }
    }

    private static SqliteConnection Open(string path)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ConnectionString);
        connection.Open();
        return connection;
    }

    // Inside the whole demo the context exists already; on its own the chapter makes a scratch database (and drops it).
    private static async Task<bool> PostgresAsync(OrmContext? existing)
    {
        if (existing is not null) return await PostgresControlAsync(existing);
        var scratch = await GraphDemoDatabase.OpenAsync("postgres");
        bool ok;
        try
        {
            ok = await PostgresControlAsync(scratch.Context);
        }
        finally
        {
            await scratch.DisposeAsync();
        }
        return ok && scratch.CleanupSucceeded;
    }

    private static async Task<bool> PostgresControlAsync(OrmContext db)
    {
        var layout = new ShardLayout(SetId, 1, "/unused", Enumerable.Range(0, 2).Select(i => new ShardSlot(i,
            new OrmLiteOptions { Provider = "postgres", ConnectionString = "Host=127.0.0.1;Database=unused" })).ToList());
        var kind = await Kind(() => OrmLite.OpenShardedAsync(layout, Binding()));
        Console.WriteLine($"17ab.1 PostgreSQL has no file sharding: OpenShardedAsync is refused ({kind}) before a connection opens");
        await db.MigrateAsync();
        var note = new Note { Id = Guid.NewGuid(), Title = "shard control " + Guid.NewGuid().ToString("N"), Body = "b", Stars = 1 };
        await NoteOrm.InsertAsync(db, note);
        var read = await NoteOrm.GetAsync(db, note.Id);
        await NoteOrm.DeleteAsync(db, note.Id);
        var gone = await NoteOrm.GetAsync(db, note.Id);
        Console.WriteLine($"17ab.2 the ordinary unsharded insert, read and delete are unchanged: read '{read?.Stars}', then {(gone is null ? "gone" : "still there")}");
        return kind == ShardingRefusalKind.UnsupportedProvider && read?.Stars == 1 && gone is null;
    }
}
