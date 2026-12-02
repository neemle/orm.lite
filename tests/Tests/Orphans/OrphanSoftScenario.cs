using Xunit;
using static Neemle.OrmLite.Tests.Orphans.ReplaceModel;

namespace Neemle.OrmLite.Tests.Orphans;

// ORML-152: the one history-backed SoftDelete replacement the in-flight check tests run, and what it must leave behind.
// Parent 1 owns the soft children 41-44 and the replacement keeps only 41; parent 2's child 51 and the unowned child 61
// are independent rows. Built once for the two-database proof, the same-database control and the prepared pair.
internal static class OrphanSoftScenario
{
    internal static readonly int[] Original = [41, 42, 43, 44];
    internal static readonly int[] Omitted = [42, 43, 44];

    internal static async Task SeedAsync(OrphanAttackDatabase db)
    {
        foreach (var id in Original) await db.SeedAsync("orep_soft", id);
        await db.ExecuteAsync("INSERT INTO orep_parents(id,name) VALUES(@p0,@p1)", Key(2), "second");
        await db.ExecuteAsync("INSERT INTO orep_soft(id,parent_id,name) VALUES(@p0,@p1,@p2)", Key(51), Key(2), "other");
        await db.ExecuteAsync("INSERT INTO orep_soft(id,parent_id,name) VALUES(@p0,NULL,@p1)", Key(61), "unowned");
    }

    // Begin, observe and apply in one scope; the replacement keeps only child 41.
    internal static async Task<OrphanResult> ReplaceAsync(OrphanAttackDatabase db)
    {
        await using var scope = await OrphanCollections.BeginAsync(
            db.Context, SoftChildren, Key(1), Options(OrphanMode.SoftDelete));
        Assert.Equal(Original.Select(Key).OrderBy(k => k), scope.Observation.OriginalKeys.OrderBy(k => k));
        return await scope.ApplyAsync(new([Key(41)], OrphanPresentWrites<ReplaceSoftChild>.None));
    }

    // Committed, exactly the omitted live children soft-deleted, nothing else touched, and one soft_delete history row
    // per omitted child that names only the stamped column.
    internal static async Task AssertCommittedAsync(OrphanAttackDatabase db, OrphanResult result)
    {
        Assert.Equal((OrphanOutcome.Committed, false, 0, 0, Omitted.Length, 0),
            (result.Outcome, result.Disabled, result.Nullified, result.Deleted, result.SoftDeleted, result.Updated));
        Assert.Equal(1L, await db.CountAsync(
            "SELECT COUNT(*) FROM orep_soft WHERE parent_id=@p0 AND deleted_at IS NULL", Key(1)));
        Assert.Equal(1L, await db.CountAsync(
            "SELECT COUNT(*) FROM orep_soft WHERE id=@p0 AND parent_id=@p1 AND name=@p2 AND deleted_at IS NULL",
            Key(41), Key(1), "child 41"));
        foreach (var id in Omitted)
            Assert.Equal(1L, await db.CountAsync(
                "SELECT COUNT(*) FROM orep_soft WHERE id=@p0 AND parent_id=@p1 AND name=@p2 AND deleted_at IS NOT NULL",
                Key(id), Key(1), "child " + id));
        await AssertIndependentRowsAsync(db);
        Assert.Equal(string.Join(";", Omitted.Select(id => Key(id) + ":soft_delete:deleted_at")),
            await db.ScalarAsync(HistoryRows));
    }

    // The refusal left the table exactly as seeded and wrote no history row.
    internal static async Task AssertUntouchedAsync(OrphanAttackDatabase db)
    {
        Assert.Equal((long)Original.Length, await db.CountAsync(
            "SELECT COUNT(*) FROM orep_soft WHERE parent_id=@p0 AND deleted_at IS NULL", Key(1)));
        Assert.Equal(0L, await db.CountAsync("SELECT COUNT(*) FROM orep_soft WHERE deleted_at IS NOT NULL"));
        await AssertIndependentRowsAsync(db);
        Assert.Equal(0L, await db.CountAsync("SELECT COUNT(*) FROM row_history"));
    }

    // Retained and independent rows keep their values; both parents remain.
    private static async Task AssertIndependentRowsAsync(OrphanAttackDatabase db)
    {
        Assert.Equal(1L, await db.CountAsync(
            "SELECT COUNT(*) FROM orep_soft WHERE id=@p0 AND parent_id=@p1 AND name=@p2 AND deleted_at IS NULL",
            Key(51), Key(2), "other"));
        Assert.Equal(1L, await db.CountAsync(
            "SELECT COUNT(*) FROM orep_soft WHERE id=@p0 AND parent_id IS NULL AND name=@p1 AND deleted_at IS NULL",
            Key(61), "unowned"));
        Assert.Equal(2L, await db.CountAsync("SELECT COUNT(*) FROM orep_parents"));
    }

    private const string HistoryRows =
        "SELECT pg_catalog.string_agg(row_id::pg_catalog.text||':'||op||':'||"
        + "(SELECT pg_catalog.string_agg(k,',' ORDER BY k) FROM pg_catalog.jsonb_object_keys(old_values) k),"
        + "';' ORDER BY row_id) FROM row_history WHERE source_table='orep_soft'";
}
