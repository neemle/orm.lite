namespace Neemle.OrmLite;

// ORML-359: the foreign keys an existing table carries are compared with the ones the model declares for it. The diff
// never creates or drops a key, so any difference (a declared key the database lacks, a key the model does not declare,
// a key declared one way and held another) is a compatibility risk the sync refuses; equal keys change nothing. A
// declared key on a column the table lacks is not reported here: adding that column is already refused
// (unsupported-add-effects).
internal static class SchemaCompareForeignKeys
{
    internal static void Compare(SchemaCompareState state, SchemaDesiredTable desired, SchemaObservedTable actual)
    {
        var rest = actual.Facts.ForeignKeys.GetKnown().ToList();
        var fold = state.Observation.ProviderProfile == SchemaCreatedInventory.SqliteProfile;
        foreach (var key in desired.DeclaredKeys)
        {
            if (actual.Columns.All(c => c.Name != key.LocalColumn)) continue;
            var found = rest.FirstOrDefault(o => Located(o, key, state.Target.Scope.Namespace, fold));
            if (found is null)
            {
                Report(state, desired.Name, key.LocalColumn, "foreign-key-missing");
                continue;
            }
            rest.Remove(found);
            if (!Equal(found, key, fold)) Report(state, desired.Name, key.LocalColumn, "foreign-key-differs");
        }
        foreach (var extra in rest) Report(state, desired.Name, extra.Columns[0], "foreign-key-undeclared");
    }

    // The same key by what it joins: the local column, the target table and its column, in the scope's namespace.
    private static bool Located(SchemaObservedForeignKey observed, ForeignKeyDescriptor key, string space, bool fold) =>
        observed.Columns.Count == 1 && observed.Target.Columns.Count == 1
        && Same(observed.Columns[0], key.LocalColumn, fold) && Same(observed.Target.Table, key.Target.Table, fold)
        && Same(observed.Target.Columns[0], key.Target.Column, fold) && InSpace(observed.Target.Namespace, space, fold);

    private static bool InSpace(string? observed, string space, bool fold) =>
        observed is null || Same(observed, space, fold);

    private static bool Equal(SchemaObservedForeignKey observed, ForeignKeyDescriptor key, bool fold) =>
        observed.Actions.Plain && observed.Actions.OnDelete == Action(key.OnDelete)
        && observed.Actions.OnUpdate == SchemaForeignKeyAction.NoAction
        && (observed.Name is null || Same(observed.Name, key.Name, fold));

    private static SchemaForeignKeyAction Action(Nodes.ReferentialAction action) => action switch
    {
        Nodes.ReferentialAction.Restrict => SchemaForeignKeyAction.Restrict,
        Nodes.ReferentialAction.Cascade => SchemaForeignKeyAction.Cascade,
        Nodes.ReferentialAction.SetNull => SchemaForeignKeyAction.SetNull,
        _ => SchemaForeignKeyAction.NoAction,
    };

    // SQLite folds the ASCII letters of a name and nothing else; PostgreSQL names are exact.
    private static bool Same(string left, string right, bool fold) =>
        fold ? AsciiNames.Same(left, right) : left == right;

    private static void Report(SchemaCompareState state, string table, string column, string category) =>
        state.Change(SchemaDiffChangeKind.KeyOrConstraintChange, new(table, column),
            SchemaDiffImpact.CompatibilityRisk, category);
}
