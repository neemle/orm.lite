using System.Diagnostics;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Integration.Sharding;

// ORML-133 AC-133-04 and SEC-133-01 against the REAL kernel: aliases, links, foreign and unstamped files, replaced or
// vanished files and stray sidecars are refused with their own typed refusal, before a row is read or written, and the
// physical files show it (byte-identical hashes, no file created).
public sealed class SqliteShardAdmissionTests
{
    private static async Task<ShardingRefusedException> OpenRefusedAsync(ShardHarness h) =>
        await Assert.ThrowsAsync<ShardingRefusedException>(() => h.OpenAsync());

    private static void HardLink(string existing, string alias)
    {
        using var ln = Process.Start(new ProcessStartInfo("ln", [existing, alias]) { RedirectStandardError = true })!;
        ln.WaitForExit();
        Assert.Equal(0, ln.ExitCode);
    }

    [Fact(DisplayName = "a hard-link alias as the second slot is UnsafeLocation at open and neither file is written")]
    public async Task Hard_link_alias_is_refused()
    {
        using var h = new ShardHarness();
        if (!h.Positive) { await h.AssertRefusedAsync(); return; }
        await using (var first = await h.InitializedAsync()) { }
        ShardHarness.Remove(h.PathOf(1));
        HardLink(h.PathOf(0), h.PathOf(1));
        var before = ShardOracle.Hash(h.PathOf(0));

        var refusal = await OpenRefusedAsync(h);

        Assert.Equal(ShardingRefusalKind.UnsafeLocation, refusal.Kind);
        Assert.Equal(before, ShardOracle.Hash(h.PathOf(0)));
    }

    [Fact(DisplayName = "a symbolic link as a slot file is UnsafeLocation and the target is not written")]
    public async Task Symbolic_link_slot_file_is_refused()
    {
        using var h = new ShardHarness();
        if (!h.Positive) { await h.AssertRefusedAsync(); return; }
        await using (var first = await h.InitializedAsync()) { }
        var real = h.PathOf(1) + ".real";
        File.Move(h.PathOf(1), real);
        File.CreateSymbolicLink(h.PathOf(1), real);
        var before = ShardOracle.Hash(real);

        Assert.Equal(ShardingRefusalKind.UnsafeLocation, (await OpenRefusedAsync(h)).Kind);

        Assert.Equal(before, ShardOracle.Hash(real));
    }

    [Fact(DisplayName
        = "a symbolic link as the approved directory is UnsafeLocation even when every file below it is real")]
    public async Task Symbolic_link_directory_is_refused()
    {
        using var h = new ShardHarness();
        if (!h.Positive) { await h.AssertRefusedAsync(); return; }
        await using (var first = await h.InitializedAsync()) { }
        var viaLink = h.Directory + "-link";
        Directory.CreateSymbolicLink(viaLink, h.Directory);
        try
        {
            var layout = h.Layout() with
            {
                ApprovedDirectory = viaLink,
                Slots = Enumerable.Range(0, 2).Select(i => new ShardSlot(i,
                    new OrmLiteOptions { Provider = "sqlite", Path = Path.Combine(viaLink, "orders-" + i
                        + ".db") })).ToList(),
            };

            var refusal = await Assert.ThrowsAsync<ShardingRefusedException>(() => h.OpenAsync(layout));

            Assert.Equal(ShardingRefusalKind.UnsafeLocation, refusal.Kind);
        }
        finally
        {
            File.Delete(viaLink);
        }
    }

    [Fact(DisplayName
        = "an ordinary operation on a slot whose file does not exist is UnavailableShard and creates nothing")]
    public async Task Missing_file_is_unavailable_and_not_created()
    {
        using var h = new ShardHarness();
        if (!h.Positive) { await h.AssertRefusedAsync(); return; }
        await using var table = await h.OpenAsync();

        var refusal = await Assert.ThrowsAsync<ShardingRefusedException>(()
            => table.InsertAsync(ShardHarness.Order(1)));

        Assert.Equal((ShardingRefusalKind.UnavailableShard, "slot-1"), (refusal.Kind, refusal.ShardId));
        Assert.Empty(Directory.GetFileSystemEntries(h.Directory));
    }

    [Fact(DisplayName
        = "a file stamped for another set, another slot or another routing version is IdentityMismatch with no row " +
            "read or written")]
    public async Task Foreign_stamps_are_refused()
    {
        using var h = new ShardHarness();
        if (!h.Positive) { await h.AssertRefusedAsync(); return; }
        await using (var first = await h.InitializedAsync()) await first.InsertAsync(ShardHarness.Order(0, "zero"));
        var before = (ShardOracle.Hash(h.PathOf(0)), ShardOracle.Hash(h.PathOf(1)));

        foreach (var layout in new[]
        {
            h.Layout(set: Guid.Parse("ffffffff-0000-4000-8000-000000000001")), h.Layout(version: 2),
        })
        {
            await using var table = await h.OpenAsync(layout);
            var refusal = await Assert.ThrowsAsync<ShardingRefusedException>(() => table.GetAsync(0, Guid.NewGuid()));
            Assert.Equal(ShardingRefusalKind.IdentityMismatch, refusal.Kind);
        }

        File.Copy(h.PathOf(0), h.PathOf(1), true);
        await using var swapped = await h.OpenAsync();
        await Assert.ThrowsAsync<ShardingRefusedException>(() => swapped.InsertAsync(ShardHarness.Order(1)));
        Assert.Equal(before.Item1, ShardOracle.Hash(h.PathOf(0)));
    }

    [Fact(DisplayName
        = "a correctly stamped file whose table lost a column is IdentityMismatch before any statement, and nothing " +
            "is read")]
    public async Task Drifted_schema_is_refused()
    {
        using var h = new ShardHarness();
        if (!h.Positive) { await h.AssertRefusedAsync(); return; }
        var id = Guid.NewGuid();
        await using (var first = await h.InitializedAsync()) await first.InsertAsync(ShardHarness.Order(1, "x", id));
        using (var raw
            = new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder
        {
            DataSource = h.PathOf(1), Mode = Microsoft.Data.Sqlite.SqliteOpenMode.ReadWrite, Pooling = false,
        }.ConnectionString))
        {
            raw.Open();
            using var drop = raw.CreateCommand();
            drop.CommandText = "ALTER TABLE shard_orders DROP COLUMN qty";
            drop.ExecuteNonQuery();
        }
        var before = ShardOracle.Hash(h.PathOf(1));

        await using var table = await h.OpenAsync();
        var read = await Assert.ThrowsAsync<ShardingRefusedException>(() => table.GetAsync(1, id));
        var write = await Assert.ThrowsAsync<ShardingRefusedException>(() => table.InsertAsync(ShardHarness.Order(3)));

        Assert.Equal((ShardingRefusalKind.IdentityMismatch, "slot-1"), (read.Kind, read.ShardId));
        Assert.Equal(ShardingRefusalKind.IdentityMismatch, write.Kind);
        Assert.Equal(before, ShardOracle.Hash(h.PathOf(1)));
    }

    [Fact(DisplayName
        = "an unstamped file (an interrupted creation) is never adopted: the ordinary operation and the migration " +
            "both refuse")]
    public async Task Unstamped_file_is_not_adopted()
    {
        using var h = new ShardHarness();
        if (!h.Positive) { await h.AssertRefusedAsync(); return; }
        await using (var first = await h.InitializedAsync()) { }
        File.WriteAllBytes(h.PathOf(1), []);

        await using var table = await h.OpenAsync();

        var write = await Assert.ThrowsAsync<ShardingRefusedException>(() => table.InsertAsync(ShardHarness.Order(1)));
        var migrate = await Assert.ThrowsAsync<ShardingRefusedException>(()
            => table.MigrateAsync(ShardHarness.Baseline()));
        Assert.Equal(ShardingRefusalKind.IdentityMismatch, write.Kind);
        Assert.Equal(ShardingRefusalKind.IdentityMismatch, migrate.Kind);
        Assert.Equal(0, new FileInfo(h.PathOf(1)).Length);
    }

    [Fact(DisplayName
        = "a file replaced or removed after the table opened is IdentityMismatch, never read through the new file")]
    public async Task Replaced_and_removed_files_are_refused()
    {
        using var h = new ShardHarness();
        if (!h.Positive) { await h.AssertRefusedAsync(); return; }
        await using var table = await h.InitializedAsync();
        var id = Guid.NewGuid();
        await table.InsertAsync(ShardHarness.Order(1, "x", id));
        var copy = h.PathOf(1) + ".copy";
        File.Copy(h.PathOf(1), copy);
        File.Delete(h.PathOf(1));
        File.Move(copy, h.PathOf(1));

        var replaced = await Assert.ThrowsAsync<ShardingRefusedException>(() => table.GetAsync(1, id));
        File.Delete(h.PathOf(1));
        var gone = await Assert.ThrowsAsync<ShardingRefusedException>(() => table.GetAsync(1, id));

        Assert.Equal(ShardingRefusalKind.IdentityMismatch, replaced.Kind);
        Assert.Equal(ShardingRefusalKind.IdentityMismatch, gone.Kind);
        Assert.False(File.Exists(h.PathOf(1)));
    }

    [Fact(DisplayName
        = "a stray sidecar of a file that does not exist is UnsafeLocation and the sidecar is left as it was")]
    public async Task Orphan_sidecar_is_refused()
    {
        using var h = new ShardHarness();
        if (!h.Positive) { await h.AssertRefusedAsync(); return; }
        File.WriteAllText(h.PathOf(0) + "-wal", "stray");

        var refusal = await OpenRefusedAsync(h);

        Assert.Equal(ShardingRefusalKind.UnsafeLocation, refusal.Kind);
        Assert.Equal("stray", File.ReadAllText(h.PathOf(0) + "-wal"));
        Assert.False(File.Exists(h.PathOf(0)));
    }

    [Fact(DisplayName = "refusal messages name the stage and slot but never a path, a directory or a row value")]
    public async Task Messages_carry_no_path_or_value()
    {
        using var h = new ShardHarness();
        if (!h.Positive) { await h.AssertRefusedAsync(); return; }
        await using var table = await h.OpenAsync();

        var refusal = await Assert.ThrowsAsync<ShardingRefusedException>(() => table.GetAsync(1234567, Guid.NewGuid()));

        Assert.DoesNotContain(h.Directory, refusal.Message);
        Assert.DoesNotContain("orders-", refusal.Message);
        Assert.DoesNotContain("1234567", refusal.Message);
    }
}
