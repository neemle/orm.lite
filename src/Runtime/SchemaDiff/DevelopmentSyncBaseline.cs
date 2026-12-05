using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite;

// The part of the development sync that runs the model's own migrations instead of an emitted diff: the route of a
// model whose baseline is not in the history yet. It owns the scope that route works in (ORML-358: the MANAGED
// tables) and how it creates them (ORML-354: strictly).
internal static class DevelopmentSyncBaseline
{
    // The model reduced to the tables the sync owns. The comparison admits no managed index or soft deletion on this
    // route, so the only history or trigger contribution the full model could add is for an unmanaged entity, which is
    // outside the observed scope. Foreign keys and one-to-ones need both ends managed, so the subset validates. Its
    // baseline, index and reconcile versions are the full model's (the index set hash is managed only).
    internal static OrmSchema ManagedScope(OrmSchema model) =>
        OrmSchema.Of(model.Token, model.Entities.Where(e => e.Managed).ToArray());

    internal static bool Recorded(SchemaDiffReport report, OrmSchema model) =>
        report.Comparison.Before.History.AppliedVersions.GetKnown()
            .Contains(OrmSchema.BaselinePrefix + model.Token, StringComparer.Ordinal);

    // Without the model's baseline the comparison admits no existing model table, so every change is a CreateTable of a
    // plain table, and the managed model's own migrations create exactly those tables. Each create is strict (no IF NOT
    // EXISTS), so a table created between the observation and this unit makes the database refuse it: the unit rolls
    // back, records no receipt and leaves the foreign table as it was.
    internal static Task CreateAsync(OrmContext context, OrmSchema model, CancellationToken ct) =>
        MigrationRunner.RunAsync(context.DataSource, context.Provider,
            ManagedScope(model).Contributions().Select(Strict).ToArray(), ct);

    // A retry after an interrupted baseline (ORML-355). The report says NoOp, the tables are there and the baseline
    // is recorded, yet a later contribution of the managed scope (the index or reconcile unit, each in a unit of its
    // own) may never have recorded its receipt. The runner applies only the pending ones; they are empty units of
    // this model, so no schema statement runs, only their receipts. NoOp without a recorded baseline (tables match,
    // never claimed) writes nothing. A failure propagates as it is: the receipts already written stay, the rest wait
    // for the next call.
    internal static async Task CompleteAsync(OrmContext context, OrmSchema model, SchemaDiffReport report,
        CancellationToken ct)
    {
        if (!Recorded(report, model)) return;
        var applied = report.Comparison.Before.History.AppliedVersions.GetKnown();
        var pending = ManagedScope(model).Contributions()
            .Where(c => !applied.Contains(c.Version, StringComparer.Ordinal)).ToArray();
        if (pending.Length == 0) return;
        await MigrationRunner.RunAsync(context.DataSource, context.Provider, pending, ct);
    }

    // A contribution whose creates are the strict statement of the schema diff, as plain text: a consumer's
    // `with { Nodes = ... }` decides what a contribution runs (MigrationContribution), so only the creates change.
    private static MigrationContribution Strict(MigrationContribution contribution)
    {
        if (!contribution.Version.StartsWith(OrmSchema.BaselinePrefix, StringComparison.Ordinal)
            || contribution.Nodes is not { } declared) return contribution;
        return contribution with
        {
            Nodes = provider => declared(provider).Select(node => node is CreateTable create
                ? new RawSql(null, SchemaStrictDdl.Compile(create, provider).Single().Text) : node).ToArray(),
        };
    }
}
