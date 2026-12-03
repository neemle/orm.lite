namespace Neemle.OrmLite.Tests.Integration.Sharding;

// ORML-133 AC-133-01 and AC-133-02 on real SQLite files: a keyed insert, read, update and delete reaches exactly the
// file its key selects, and the oracle (a plain driver on a copy of each file) proves the rows, the affected counts and
// that no other file was written. Where this host cannot admit a file (macOS, an architecture or filesystem outside the
// profile) the SAME open is refused with the typed refusal and creates nothing.
public sealed class SqliteShardCrudTests
{
    private static int Expected(long key) => (int)(((key % 2) + 2) % 2);

    [Fact(DisplayName
        = "initialization creates every file, stamps it and records the version; a host outside the profile refuses " +
            "and creates nothing")]
    public async Task Initialization_creates_stamped_files()
    {
        using var h = new ShardHarness();
        if (!h.Positive) { await h.AssertRefusedAsync(); return; }

        await using var table = await h.InitializedAsync();

        for (var slot = 0; slot < 2; slot++)
        {
            Assert.Equal(["v1"], ShardOracle.Versions(h.PathOf(slot)));
            Assert.Equal(["id", "customer", "note", "qty"], ShardOracle.Columns(h.PathOf(slot)));
            Assert.Equal([(ShardHarness.SetId.ToString(), (long)slot, 1L, 2L)], ShardOracle.Stamp(h.PathOf(slot)));
            Assert.Empty(ShardOracle.Rows(h.PathOf(slot)));
        }
    }

    [Fact(DisplayName
        = "twenty rows with negative, zero, large and colliding keys each land in exactly the file their key selects")]
    public async Task Rows_land_in_their_file()
    {
        using var h = new ShardHarness();
        if (!h.Positive) { await h.AssertRefusedAsync(); return; }
        await using var table = await h.InitializedAsync();
        var keys = Enumerable.Range(-9, 20).Select(k => (long)k).Concat([long.MaxValue, long.MinValue]).ToList();
        var rows = keys.Select(k => ShardHarness.Order(k, "row" + k)).ToList();

        foreach (var row in rows) await table.InsertAsync(row);

        for (var slot = 0; slot < 2; slot++)
        {
            var expected = rows.Where(r => Expected(r.Customer) == slot).Select(r => (r.Id, r.Customer, r.Note))
                .OrderBy(r => r.Customer).ThenBy(r => r.Id).ToList();
            Assert.Equal(expected, ShardOracle.Rows(h.PathOf(slot)));
        }
        Assert.Equal(22, ShardOracle.Rows(h.PathOf(0)).Count + ShardOracle.Rows(h.PathOf(1)).Count);
    }

    [Fact(DisplayName
        = "the same Guid in two files is two rows: each read, update and delete touches only its own file")]
    public async Task Colliding_ids_are_independent_rows()
    {
        using var h = new ShardHarness();
        if (!h.Positive) { await h.AssertRefusedAsync(); return; }
        await using var table = await h.InitializedAsync();
        var id = Guid.NewGuid();
        await table.InsertAsync(ShardHarness.Order(0, "zero", id));
        await table.InsertAsync(ShardHarness.Order(1, "one", id));
        var untouched = ShardOracle.Hash(h.PathOf(1));

        Assert.Equal("zero", (await table.GetAsync(0, id))!.Note);
        Assert.Equal("one", (await table.GetAsync(1, id))!.Note);
        var changed = await table.UpdateAsync(0, id, ShardHarness.Order(0, "zero-v2", id));

        Assert.Equal(1, changed);
        Assert.Equal(untouched, ShardOracle.Hash(h.PathOf(1)));
        Assert.Equal("zero-v2", ShardOracle.Rows(h.PathOf(0)).Single().Note);
        var afterDelete = ShardOracle.Hash(h.PathOf(0));

        Assert.Equal(1, await table.DeleteAsync(1, id));

        Assert.Equal(afterDelete, ShardOracle.Hash(h.PathOf(0)));
        Assert.Empty(ShardOracle.Rows(h.PathOf(1)));
        Assert.Equal("zero-v2", (await table.GetAsync(0, id))!.Note);
        Assert.Null(await table.GetAsync(1, id));
    }

    [Fact(DisplayName
        = "a wrong routing key in the SAME bucket finds, changes and removes nothing, and the file is byte-identical")]
    public async Task Wrong_key_in_the_same_bucket_touches_nothing()
    {
        using var h = new ShardHarness();
        if (!h.Positive) { await h.AssertRefusedAsync(); return; }
        await using var table = await h.InitializedAsync();
        var id = Guid.NewGuid();
        await table.InsertAsync(ShardHarness.Order(0, "kept", id));
        var before = ShardOracle.Hash(h.PathOf(0));

        Assert.Null(await table.GetAsync(2, id));
        Assert.Equal(0, await table.UpdateAsync(2, id, ShardHarness.Order(2, "hijacked", id)));
        Assert.Equal(0, await table.DeleteAsync(2, id));

        Assert.Equal(before, ShardOracle.Hash(h.PathOf(0)));
        Assert.Equal("kept", ShardOracle.Rows(h.PathOf(0)).Single().Note);
    }

    [Fact(DisplayName = "update and delete of an absent row affect zero rows and read of it is null, in every file")]
    public async Task Absent_rows_are_zero_and_null()
    {
        using var h = new ShardHarness();
        if (!h.Positive) { await h.AssertRefusedAsync(); return; }
        await using var table = await h.InitializedAsync();
        var absent = ShardHarness.Order(1, "ghost");

        Assert.Equal(0, await table.UpdateAsync(1, absent.Id, absent));
        Assert.Equal(0, await table.DeleteAsync(1, absent.Id));
        Assert.Null(await table.GetAsync(1, absent.Id));
        Assert.Empty(ShardOracle.Rows(h.PathOf(0)));
        Assert.Empty(ShardOracle.Rows(h.PathOf(1)));
    }

    [Fact(DisplayName = "an update never moves a row: neither key is assigned, only the other columns change")]
    public async Task Update_never_assigns_a_key()
    {
        using var h = new ShardHarness();
        if (!h.Positive) { await h.AssertRefusedAsync(); return; }
        await using var table = await h.InitializedAsync();
        var row = ShardHarness.Order(4, "old");
        await table.InsertAsync(row);
        var replacement = new ShardOrder { Id = row.Id, Customer = 4, Note = "new", Qty = 9 };

        await table.UpdateAsync(4, row.Id, replacement);
        var moved = new ShardOrder { Id = row.Id, Customer = 5, Note = "moved" };

        await Assert.ThrowsAsync<ShardingRefusedException>(() => table.UpdateAsync(4, row.Id, moved));
        var read = (await table.GetAsync(4, row.Id))!;
        Assert.Equal(("new", 9), (read.Note, read.Qty));
        Assert.Empty(ShardOracle.Rows(h.PathOf(1)));
    }

    [Fact(DisplayName = "after reopening, the rows read back and a second initialization changes nothing")]
    public async Task Reopen_and_repeat_keep_the_rows()
    {
        using var h = new ShardHarness();
        if (!h.Positive) { await h.AssertRefusedAsync(); return; }
        var row = ShardHarness.Order(7, "persisted");
        await using (var first = await h.InitializedAsync()) await first.InsertAsync(row);
        var hashes = new[] { ShardOracle.Hash(h.PathOf(0)), ShardOracle.Hash(h.PathOf(1)) };

        await using var second = await h.OpenAsync();
        var report = await second.MigrateAsync(ShardHarness.Baseline());

        Assert.All(report.Slots, s => Assert.Equal(ShardSlotOutcome.AlreadyCurrent, s.Outcome));
        Assert.Equal("persisted", (await second.GetAsync(7, row.Id))!.Note);
        Assert.Equal(["v1"], ShardOracle.Versions(h.PathOf(0)));
        Assert.Equal(hashes[0], ShardOracle.Hash(h.PathOf(0)));
        Assert.Equal(hashes[1], ShardOracle.Hash(h.PathOf(1)));
    }

    [Fact(DisplayName = "three files route by key modulo three and the oracle agrees")]
    public async Task Three_slots_route_modulo_three()
    {
        using var h = new ShardHarness(3);
        if (!h.Positive) { await h.AssertRefusedAsync(); return; }
        await using var table = await h.InitializedAsync();
        var rows = Enumerable.Range(-6, 13).Select(k => ShardHarness.Order(k)).ToList();

        foreach (var row in rows) await table.InsertAsync(row);

        for (var slot = 0; slot < 3; slot++)
            Assert.Equal(rows.Where(r => (((r.Customer % 3) + 3) % 3) == slot).Select(r => r.Customer).Order(),
                ShardOracle.Rows(h.PathOf(slot)).Select(r => r.Customer));
    }
}
