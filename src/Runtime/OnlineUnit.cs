using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite;

internal static class OnlineUnit
{
    internal static string? Refusal(IReadOnlyList<Node> operations, MigrationOptions options, MigrationRunPlan? plan)
    {
        if (operations.Select(Nested).FirstOrDefault(found => found is not null) is { } nested)
            return Asked(nested) + " inside another operation; add it to the migration as an operation of its own.";
        if (operations.OfType<CreateIndex>().FirstOrDefault(index => index.Concurrently) is not { } online) return null;
        if (operations.Count > 1)
            return Asked(online) + $", which commits on its own, in a unit of {operations.Count} operations; "
                + "move it to a migration that does nothing else.";
        if (!options.IsEmpty)
            return Asked(online) + " in a migration that declares LockTimeout or StatementTimeout, which apply to a "
                + "transaction it does not run in; remove them from this migration.";
        return plan is { Exclusive: false }
            ? Asked(online) + " from a provider whose run plan is not exclusive; drop Concurrently on this provider."
            : null;
    }

    private static string Asked(CreateIndex index) =>
        $"CreateIndex '{index.Index}' on table '{index.Table}' asks for a concurrent build";

    private static CreateIndex? Nested(Node operation) =>
        operation.Children()
            .Select(child => child is CreateIndex { Concurrently: true } online ? online : Nested(child))
            .FirstOrDefault(found => found is not null);
}
