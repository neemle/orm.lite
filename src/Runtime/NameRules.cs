using System.Text;
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite;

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

    internal static void Refuse(ISqlProvider provider, Node tree, StatementShape.Shape shape)
    {
        if (provider.Capabilities.MaxIdentifierBytes is not { } limit) return;
        if (shape.Kind is null) Over(provider, tree, limit);
        else if (shape.Longest is { } longest && longest.Bytes > limit)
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

    internal static void Check(ISqlProvider provider, Node node)
    {
        foreach (var (kind, name) in Held(node)) Name(provider, kind, node.Name + "." + kind, name);
    }

    private static void Over(ISqlProvider provider, Node node, int limit)
    {
        foreach (var (kind, name) in Held(node))
            if (name is not null && Encoding.UTF8.GetByteCount(name) > limit)
                Name(provider, kind, node.Name + "." + kind, name);
        foreach (var child in node.Children())
            if (child is not null) Over(provider, child, limit);
    }

    private static IEnumerable<(string Kind, string Name)> Held(Node node)
    {
        foreach (var held in DeclaredIdentifiers.Declared(node)) yield return held;
        var count = Written(node, out var first, out var second);
        if (count > 0) yield return first;
        if (count > 1) yield return second;
        if (node is INamesHeld holder)
            foreach (var held in holder.NamesHeld()) yield return held;
    }
}
