namespace Neemle.OrmLite;

/// <summary>
/// Runs one plan over all slots in ascending order. Everything knowable is checked first (the plan, then every existing
/// file read-only), so a known-invalid set refuses before any file changes. After that each file commits on its own:
/// the first failure stops the run, earlier files stay as committed, and the report says what each slot is known to
/// hold.
/// </summary>
internal static class ShardMigrator
{
    internal static async Task<ShardMigrationReport> RunAsync(
        IShardSlots slots, ShardSnapshot snapshot, ShardMigrationPlan plan, CancellationToken ct)
    {
        var contributions = ShardMigrationPlans.Validated(plan, slots.SqlProvider);
        var versions = contributions.Select(c => c.Version).ToList();
        var states = new List<ShardSlotState>();
        for (var i = 0; i < snapshot.Count; i++)
        {
            var state = await slots.InspectAsync(i, ct);
            RequireKnownPrefix(state, versions, i);
            states.Add(state);
        }
        var reports = states.Select((s, i) => Report(i, ShardSlotOutcome.NotStarted, false,
            s.AppliedVersions)).ToList();
        for (var i = 0; i < snapshot.Count; i++) await StepAsync(slots, i, (states[i], contributions), reports, ct);
        return new ShardMigrationReport(reports);
    }

    private static async Task StepAsync(
        IShardSlots slots, int slot, (ShardSlotState State, IReadOnlyList<MigrationContribution> Plan) step,
        List<ShardSlotReport> reports, CancellationToken ct)
    {
        var created = false;
        try
        {
            if (!step.State.Exists)
            {
                await slots.CreateAsync(slot, ct);
                created = true;
            }
            await slots.MigrateAsync(slot, step.Plan, ct);
            var after = await slots.InspectAsync(slot, ct);
            var changed = created || after.AppliedVersions.Count != step.State.AppliedVersions.Count;
            reports[slot] = Report(slot, changed ? ShardSlotOutcome.Applied : ShardSlotOutcome.AlreadyCurrent, created,
                after.AppliedVersions);
        }
        catch (Exception failure)
        {
            reports[slot] = await StoppedAsync(slots, slot, created);
            throw new ShardMigrationException(new ShardMigrationReport(reports), failure);
        }
    }

    // What the stopped slot holds now, read again without the call's token (a cancelled call must still tell the
    // truth); a file that cannot be read is Unknown, never assumed unchanged.
    private static async Task<ShardSlotReport> StoppedAsync(IShardSlots slots, int slot, bool created)
    {
        try
        {
            var seen = await slots.InspectAsync(slot, CancellationToken.None);
            return Report(slot, ShardSlotOutcome.Failed, created, seen.AppliedVersions);
        }
        catch (Exception)
        {
            return Report(slot, ShardSlotOutcome.Unknown, created, []);
        }
    }

    // A file may hold nothing, or exactly the first versions of the plan: a prefix this run can continue. A version the
    // plan does not name, or one that skips an earlier version, is a file that was changed by something else.
    private static void RequireKnownPrefix(ShardSlotState state, List<string> ordered, int slot)
    {
        var known = ordered.OrderBy(v => v, StringComparer.Ordinal).ToList();
        var applied = state.AppliedVersions.OrderBy(v => v, StringComparer.Ordinal).ToList();
        if (applied.Count <= known.Count && applied.SequenceEqual(known.Take(applied.Count),
            StringComparer.Ordinal)) return;
        throw new ShardingRefusedException(ShardingRefusalKind.IdentityMismatch, "preflight",
            "the file's migration history is not a prefix of the plan.", ShardSnapshot.IdOf(slot));
    }

    private static ShardSlotReport Report(
        int slot, ShardSlotOutcome outcome, bool created, IReadOnlyList<string> versions) =>
        new(ShardSnapshot.IdOf(slot), outcome, created, versions);
}
