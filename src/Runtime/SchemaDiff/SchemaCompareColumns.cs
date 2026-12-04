namespace Neemle.OrmLite;

internal static class SchemaCompareColumns
{
    internal static void Existing(SchemaCompareState state, string table,
        ColumnDescriptor desired, SchemaObservedColumn actual, int keyPosition, bool generated = false)
    {
        var item = new SchemaObjectRef(table, desired.Column);
        var type = SchemaPhysicalTypes.Target(desired, state.Observation.ProviderProfile);
        if (type is null)
        {
            state.Change(SchemaDiffChangeKind.TypeChange, item, SchemaDiffImpact.CompatibilityRisk, "unsupported-type");
            return;
        }
        if (type != actual.Type.GetKnown())
            state.Change(SchemaDiffChangeKind.TypeChange, item, SchemaDiffImpact.CompatibilityRisk, "physical-type");
        Semantics(state, item, desired, actual, keyPosition, generated);
    }

    private static void Semantics(SchemaCompareState state, SchemaObjectRef item,
        ColumnDescriptor desired, SchemaObservedColumn actual, int keyPosition, bool generated)
    {
        if ((desired.Nullable && !desired.Key) != actual.Nullable.GetKnown())
            state.Change(SchemaDiffChangeKind.NullabilityChange, item,
                SchemaDiffImpact.CompatibilityRisk, "nullability");
        // ORML-590: the key is compared by position (1-based in the key's order, 0 outside it), so a composite key
        // compares part by part and a different set, arity or order moves at least one column.
        if (keyPosition != actual.KeyPosition.GetKnown())
            state.Change(SchemaDiffChangeKind.KeyOrConstraintChange, item, SchemaDiffImpact.CompatibilityRisk, "key");
        if (SchemaPhysicalTypes.Default(desired) != actual.Facts.Default.GetKnown().Kind)
            state.Change(SchemaDiffChangeKind.DefaultChange, item, SchemaDiffImpact.CompatibilityRisk, "default");
        // ORML-120: the key of a generated-key table must be an identity column, and that identity is then expected,
        // not an effect; an identity anywhere else stays a difference, as before.
        var identityKey = generated && desired.Key;
        if (identityKey && !actual.Facts.Identity.GetKnown())
            state.Change(SchemaDiffChangeKind.KeyOrConstraintChange, item, SchemaDiffImpact.CompatibilityRisk, "identity");
        if (identityKey) actual = actual with { Facts = actual.Facts with { Identity = SchemaFact<bool>.Known(false) } };
        if (actual.Facts.Generated.GetKnown() || actual.Facts.Identity.GetKnown()
            || actual.Facts.Collation.GetKnown() is not null)
            state.Change(SchemaDiffChangeKind.KeyOrConstraintChange, item, SchemaDiffImpact.CompatibilityRisk,
                "generated-identity-collation");
    }
}
