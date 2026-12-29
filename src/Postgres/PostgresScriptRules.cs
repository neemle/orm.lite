using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Postgres;

internal static class PostgresScriptRules
{
    internal static void Refuse(Node operation) => Walk(operation, []);

    private static void Walk(Node member, List<Node> earlier)
    {
        if (member is Script { Statements: { } statements })
        {
            foreach (var statement in statements) Walk(statement, earlier);
            return;
        }
        if (member is DropForeignKey drop && Fits(drop.Constraint) && earlier.FirstOrDefault(e => CanAddConstraint(e, drop.Table)) is { } source)
            throw new NotSupportedException(
                $"DropForeignKey of the constraint '{drop.Constraint}' of table '{drop.Table}' is a member of a Script after {source.Name}, "
                + "and is refused by the kind of that earlier member, whether or not it adds a constraint: the catalogue is read before "
                + "the first member runs, so it cannot tell what a member of that kind leaves under that name; nothing was executed. "
                + "Add each of the two as an operation of its own to the migration.");
        earlier.Add(member);
    }

    private static bool CanAddConstraint(Node member, string table) => member switch
    {
        CreateTable n => SameRelation(n.Table, table),
        AddColumn n => SameRelation(n.Table, table),
        AddConstraint n => SameRelation(n.Table, table),
        RenameTable n => SameRelation(n.To, table),
        DropTable or DropColumn or DropConstraint or DropForeignKey or DropIndex or DropView or DropTrigger or DropFunction or DropSequence => false,
        RenameColumn or AddForeignKey or ConvertForeignKeyAction or CreateIndex or ReconcileIndex or ReconcileIndexes => false,
        ConvertToLiveOnlyIndex or SoftDeleteColumn or CreateView or CreateSequence or SetComment or SessionLock => false,
        InsertData or InsertSelect or DeleteData or UpdateData or DeleteDataWhere or NextValue => false,
        _ => true,
    };

    private static bool SameRelation(string left, string right) =>
        left is not null && right is not null && string.Equals(Kept(left), Kept(right), StringComparison.Ordinal);

    private static bool Fits(string name) => name is null || Kept(name).Length == name.Length;

    private static string Kept(string name)
    {
        var bytes = 0;
        var length = 0;
        foreach (var rune in name.EnumerateRunes())
        {
            bytes += rune.Utf8SequenceLength;
            if (bytes > PostgresProvider.MaxIdentifierBytes) break;
            length += rune.Utf16SequenceLength;
        }
        return name[..length];
    }
}
