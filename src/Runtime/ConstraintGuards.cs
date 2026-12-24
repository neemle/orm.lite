using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite;

// ORML-286: the operations that are decided against the live catalogue: a guarded constraint add and a drop restricted to one
// kind. Neither has a static statement, so neither can be a member of a Script (which is planned as one statement list).
internal static class ConstraintGuards
{
    internal static bool NeedsCatalogue(Node node) =>
        node is AddConstraint { IfNotExists: true } or AddForeignKey { IfNotExists: true } or DropConstraint { OnlyKind: not null };

    internal static void RefuseInScript(Node member)
    {
        var message = $"{member.Name} cannot be a member of a Script: a guarded or kind-checked constraint operation is decided against the live catalogue; "
            + "add it as its own operation of the migration.";
        throw member is AddForeignKey
            ? new NotSupportedException(message + " MigrationRunner runs it there.")
            : (Exception)new InvalidOperationException(message);
    }
}
