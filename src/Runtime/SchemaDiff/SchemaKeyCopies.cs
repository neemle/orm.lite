namespace Neemle.OrmLite;

// Copies and validates the observed foreign keys of a table (ORML-359): names are real names, a key's local and
// referenced columns pair up, the actions are defined, the keys come out in one canonical order, and each key spends
// one catalogue object of the budget.
internal static class SchemaKeyCopies
{
    internal static SchemaFact<IReadOnlyList<SchemaObservedForeignKey>> Keys(
        SchemaFact<IReadOnlyList<SchemaObservedForeignKey>> fact, SchemaDiffBudget budget) => fact.Copy(keys =>
        {
            var copied = new List<SchemaObservedForeignKey>();
            foreach (var key in keys)
            {
                budget.Object();
                copied.Add(Key(key));
            }
            return Array.AsReadOnly(copied.OrderBy(k => k.Name, StringComparer.Ordinal)
                .ThenBy(k => string.Join('\0', k.Columns), StringComparer.Ordinal)
                .ThenBy(k => k.Target.Namespace, StringComparer.Ordinal)
                .ThenBy(k => k.Target.Table, StringComparer.Ordinal)
                .ThenBy(k => string.Join('\0', k.Target.Columns), StringComparer.Ordinal).ToArray());
        });

    private static SchemaObservedForeignKey Key(SchemaObservedForeignKey key)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(key.Target);
        ArgumentNullException.ThrowIfNull(key.Actions);
        var columns = Names(key.Columns);
        var referenced = Names(key.Target.Columns);
        if (columns.Count != referenced.Count || !Defined(key.Actions.OnDelete) || !Defined(key.Actions.OnUpdate))
            throw new SchemaDiffException(SchemaDiffError.InvalidRequest);
        return new(key.Name is null ? null : SchemaDiffNames.Required(key.Name), columns,
            new(key.Target.Namespace is null ? null : SchemaDiffNames.Required(key.Target.Namespace),
                SchemaDiffNames.Required(key.Target.Table), referenced), key.Actions with { });
    }

    private static IReadOnlyList<string> Names(IReadOnlyList<string> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        if (values.Count == 0) throw new SchemaDiffException(SchemaDiffError.InvalidRequest);
        return Array.AsReadOnly(values.Select(SchemaDiffNames.Required).ToArray());
    }

    private static bool Defined(SchemaForeignKeyAction action) => Enum.IsDefined(action);
}
