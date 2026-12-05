using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite;

internal static class SchemaCompareTables
{
    internal static void Compare(SchemaCompareState state, SchemaDesiredTable desired, SchemaObservedTable actual)
    {
        if (!SchemaCompareKnowledge.Table(state, actual)) return;
        var item = new SchemaObjectRef(desired.Name, null);
        if (desired.IsView || desired.ComplexEffects || Composite(desired, actual))
        {
            state.Change(SchemaDiffChangeKind.KeyOrConstraintChange, item, SchemaDiffImpact.CompatibilityRisk,
                "unsupported-declared-effects");
            return;
        }
        if (!actual.Exists.GetKnown()) { Missing(state, desired, actual); return; }
        Existing(state, desired, actual);
    }

    // ORML-590: a composite key is compared on a table that exists. A table that does not exist is not created with one
    // (the create path and the identity model assume a sole key column), and a composite key is never a generated one.
    private static bool Composite(SchemaDesiredTable desired, SchemaObservedTable actual) =>
        desired.KeyColumns.Count > 1 && (desired.KeyGenerated || !actual.Exists.GetKnown());

    private static void Missing(SchemaCompareState state, SchemaDesiredTable desired, SchemaObservedTable actual)
    {
        var item = new SchemaObjectRef(desired.Name, null);
        var operation = state.Target.Baseline.OfType<CreateTable>().SingleOrDefault(t => t.Table == desired.Name);
        if (operation is null || desired.Columns.Count == 0 || operation.Constraints is { Count: > 0 }
            || desired.Columns.Any(c => SchemaPhysicalTypes.Target(c, state.Observation.ProviderProfile) is null)
            || actual.Facts.DependentObjects.GetKnown().Count > 0
            || !SchemaCreatedInventory.Creatable(desired, state.Observation.ProviderProfile, state.Target.Desired))
        {
            state.Change(SchemaDiffChangeKind.KeyOrConstraintChange, item, SchemaDiffImpact.CompatibilityRisk,
                "unsupported-create-effects");
            return;
        }
        state.Change(SchemaDiffChangeKind.CreateTable, item, SchemaDiffImpact.Additive, "plain-managed-table");
        state.Operation(operation);
    }

    private static void Existing(SchemaCompareState state, SchemaDesiredTable desired, SchemaObservedTable actual)
    {
        if (!state.SkipKeys) SchemaCompareForeignKeys.Compare(state, desired, actual);
        foreach (var column in desired.Columns)
        {
            var found = actual.Columns.SingleOrDefault(c => c.Name == column.Column);
            if (found is null) SchemaCompareAdd.Column(state, desired, actual, column);
            else SchemaCompareColumns.Existing(state, desired.Name, column, found, desired.KeyPosition(column.Column),
                desired.KeyGenerated);
        }
        foreach (var extra in actual.Columns.Where(c => desired.Columns.All(d => d.Column != c.Name)))
            state.Change(SchemaDiffChangeKind.DropColumn, new(desired.Name, extra.Name),
                SchemaDiffImpact.Destructive, "absent-from-target");
        if (!desired.KeyGenerated) return;
        IdentityRange(state, desired, actual);
        IdentityPolicy(state, desired, actual);
    }

    // ORML-255 (fresh §803 pass 3 P3-F3): PostgreSQL's observer stamps an identity whose generation mode or sequence
    // options are not the baseline's under the identity-policy name. Such an identity numbers rows differently from the
    // one the target describes (GENERATED ALWAYS refuses an explicit key, CYCLE hands keys out again), so it is reviewed
    // by hand.
    private static void IdentityPolicy(SchemaCompareState state, SchemaDesiredTable desired, SchemaObservedTable actual)
    {
        var stamps = actual.Facts.DependentObjects.GetKnown();
        if (stamps.Any(s => s.Name.StartsWith("identity-policy:", StringComparison.Ordinal)))
            state.Change(SchemaDiffChangeKind.KeyOrConstraintChange,
                new(desired.Name, desired.Columns.Single(c => c.Key).Column), SchemaDiffImpact.CompatibilityRisk,
                "identity-policy");
    }

    // ORML-120: SQLite stores an int and a long identity alike, as an AUTOINCREMENT integer; only the CHECK of an int key
    // holds it to the int range, and SQLite reports a column with a CHECK as a constraint of that column. The key column
    // of an int identity must be exactly the one the baseline builds, and a long identity's must carry no constraint:
    // any other (CHECK (id >= 0), say) is a different table.
    private static void IdentityRange(SchemaCompareState state, SchemaDesiredTable desired, SchemaObservedTable actual)
    {
        if (state.Observation.ProviderProfile != SchemaCreatedInventory.SqliteProfile) return;
        var key = desired.Columns.Single(c => c.Key);
        var found = actual.Facts.Constraints.GetKnown().Where(c => c.Name == key.Column).Select(c => c.DefinitionDigest);
        string[] expected = key.Type == ColumnType.Int32 ? [SchemaCreatedInventory.SqliteIntRange(key.Column)] : [];
        if (!found.SequenceEqual(expected))
            state.Change(SchemaDiffChangeKind.KeyOrConstraintChange, new(desired.Name, key.Column),
                SchemaDiffImpact.CompatibilityRisk, "identity-range");
    }
}
