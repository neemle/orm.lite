namespace Neemle.OrmLite;

// The part of the development sync that runs the model's own migrations instead of an emitted diff: the route of a model
// whose baseline is not in the history yet. It owns the scope that route works in (ORML-358): the MANAGED tables.
internal static class DevelopmentSyncBaseline
{
    // The model reduced to the tables the sync owns. The comparison admits no managed index or soft deletion on this route,
    // so the only history or trigger contribution the full model could add is for an unmanaged entity, which is outside the
    // observed scope. Foreign keys and one-to-ones need both ends managed, so the subset validates. Its baseline, index and
    // reconcile versions are the full model's (the index set hash is managed only).
    internal static OrmSchema ManagedScope(OrmSchema model) =>
        OrmSchema.Of(model.Token, model.Entities.Where(e => e.Managed).ToArray());

    internal static bool Recorded(SchemaDiffReport report, OrmSchema model) =>
        report.Comparison.Before.History.AppliedVersions.GetKnown()
            .Contains(OrmSchema.BaselinePrefix + model.Token, StringComparer.Ordinal);

    // Without the model's baseline the comparison admits no existing model table, so every change is a CreateTable of a plain
    // table, and the managed model's own migrations create exactly those tables.
    internal static Task CreateAsync(OrmContext context, OrmSchema model, CancellationToken ct) =>
        MigrationRunner.RunAsync(context.DataSource, context.Provider, ManagedScope(model).Contributions(), ct);
}
