using System.Text;
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite;

/// <summary>
/// The one length rule of the names a statement writes (ORML-376): a name over what the provider keeps (63 UTF-8 bytes
/// on PostgreSQL) would be cut by the server and address another object that starts with the same bytes, so it is
/// refused by name, never cut and never rewritten. The migration check (<see cref="DeclaredIdentifiers"/>) refuses
/// through <see cref="Length"/>, the typed data statements (<see cref="StatementShape"/>, one walk) through
/// <see cref="Refuse"/>, which compares the byte count of the walk with the limit; both throw
/// <see cref="IdentifierTooLongException"/>.
/// </summary>
internal static class NameRules
{
    /// <summary>
    /// Refuses a text a SQL name or literal cannot carry (<see cref="TextDefects"/>: a NUL, a lone surrogate) with an
    /// <see cref="ArgumentException"/> naming <paramref name="member"/>; null is an
    /// <see cref="ArgumentNullException"/>. The message names the defect and never repeats the text.
    /// </summary>
    internal static void Text(string member, string? value)
    {
        ArgumentNullException.ThrowIfNull(value, member);
        if (TextDefects.Of(value) is { } defect)
            throw new ArgumentException($"{member} holds {defect}; remove it from the text.", member);
    }

    /// <summary>
    /// Holds a string literal of a node tree to <see cref="Text"/> (ORML-399), by the member <c>StringLit.Value</c>:
    /// the node check of <see cref="DdlCompiler"/>, so a hand-built literal is refused by Validate as by Compile, alone
    /// or inside another node (a <c>PgComment</c> text is such a literal). Other nodes pass.
    /// </summary>
    internal static void Literal(Node node)
    {
        if (node is StringLit literal) Text(nameof(StringLit) + "." + nameof(StringLit.Value), literal.Value);
    }

    /// <summary>
    /// Holds a name a direct caller (not a node) hands over to both rules, text first so a name with a NUL or a lone
    /// surrogate is an <see cref="ArgumentException"/> named <paramref name="member"/> whatever its length, then length
    /// (<see cref="IdentifierTooLongException"/> of <paramref name="kind"/>). The catalog comment reads use it
    /// (ORML-400).
    /// </summary>
    internal static void Name(ISqlProvider provider, string kind, string member, string? name)
    {
        Text(member, name);
        Length(provider, kind, name!);
    }

    /// <summary>
    /// Refuses a name over the identifier limit of the provider; a provider that states none refuses nothing.
    /// </summary>
    internal static void Length(ISqlProvider provider, string kind, string name)
    {
        if (provider.Capabilities.MaxIdentifierBytes is not { } limit) return;
        var bytes = Encoding.UTF8.GetByteCount(name);
        if (bytes > limit) throw new IdentifierTooLongException(provider.Id, kind, name, bytes, limit);
    }

    /// <summary>
    /// Refuses the longest name a typed data statement holds when it is over the limit; the byte count was made once,
    /// by the walk. A statement the library lowers from DDL (<see cref="StatementKind.Ddl"/>) is checked by
    /// <see cref="DdlCompiler"/> and is not read here.
    /// </summary>
    internal static void Refuse(ISqlProvider provider, StatementKind kind, StatementShape.Shape shape)
    {
        if (kind == StatementKind.Ddl || shape.Longest is not { } longest) return;
        if (provider.Capabilities.MaxIdentifierBytes is { } limit && longest.Bytes > limit)
            throw new IdentifierTooLongException(provider.Id, longest.Kind, longest.Name, longest.Bytes, limit);
    }

    /// <summary>
    /// The names a node of a typed data statement writes quoted, which the server would cut at the limit: how many
    /// there are (0, 1 or 2, none allocated) and the first and the second of them.
    /// </summary>
    internal static int Written(Node node, out (string Kind, string Name) first, out (string Kind, string Name) second)
    {
        second = default;
        switch (node)
        {
            case TableRef n:
                first = ("table", n.Table);
                if (n.Alias is null) return 1;
                second = ("alias", n.Alias);
                return 2;
            case ColumnRef n: first = ("column", n.Column); return 1;
            case AliasRef n: first = ("alias", n.Alias); return 1;
            case Aliased n: first = ("alias", n.Alias); return 1;
            case CommonTable n: first = ("common table expression", n.Table); return 1;
            case Star { Qualifier: { } qualifier }: first = ("alias", qualifier); return 1;
            case OrderTerm { Collation: { } collation }: first = ("collation", collation); return 1;
            case InsertData n: first = ("table", n.Table); return 1;
            case UpdateData n: first = ("table", n.Table); return 1;
            case DeleteDataWhere n: first = ("table", n.Table); return 1;
            case InsertSelect n: first = ("table", n.Table); return 1;
            case DeleteData n:
                first = ("table", n.Table);
                second = ("column", n.Column);
                return 2;
            default: first = default; return 0;
        }
    }

    /// <summary>
    /// Holds every name a node of a migration holds to <see cref="Text"/> (ORML-399): the looked-up names listed here
    /// and the names a data statement writes (<see cref="Written"/>); the names a node declares are held by
    /// <see cref="DeclaredIdentifiers"/>. So Validate, which never serializes, refuses a NUL or a lone surrogate as
    /// Compile does, by the node and the kind (<c>DropTable.table</c>). Only the text rule: a looked-up name over the
    /// length limit is not refused (the owner decides that, ORML-376).
    /// </summary>
    internal static void Names(Node node)
    {
        foreach (var (kind, name) in Looked(node)) Text(node.Name + "." + kind, name);
        var count = Written(node, out var first, out var second);
        if (count > 0) Text(node.Name + "." + first.Kind, first.Name);
        if (count > 1) Text(node.Name + "." + second.Kind, second.Name);
    }

    // The names a node only looks up, which the server finds again by the same text.
    private static IEnumerable<(string Kind, string Name)> Looked(Node node) => node switch
    {
        DropTable n => [("table", n.Table)],
        AddColumn n => [("table", n.Table)],
        DropColumn n => [("table", n.Table), ("column", n.Column)],
        RenameColumn n => [("table", n.Table), ("column", n.From)],
        CreateIndex n => [("table", n.Table)],
        DropIndex n => [("index", n.Index)],
        DropView n => [("view", n.View)],
        DropForeignKey n => [("table", n.Table)],
        DropConstraint n => [("table", n.Table)],
        AddConstraint n => [("table", n.Table)],
        DropTrigger n => [("table", n.Table), ("trigger", n.Trigger)],
        DropFunction n => [("function", n.Function)],
        AlterColumn n => [("table", n.Table), ("column", n.Column)],
        _ => [],
    };
}
