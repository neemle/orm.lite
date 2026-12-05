using System.Text;
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite;

/// <summary>
/// The one length rule of the names a statement writes (ORML-376): a name over what the provider keeps (63 UTF-8 bytes
/// on PostgreSQL) would be cut by the server and address another object that starts with the same bytes, so it is
/// refused by name, never cut and never rewritten. The migration check (<see cref="DeclaredIdentifiers"/>) and the
/// typed data statements (<see cref="StatementShape"/>, one walk) both refuse through <see cref="Length"/>, with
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
    /// Refuses the longest name a typed data statement holds when it is over the limit. A statement the library lowers
    /// from DDL (<see cref="StatementKind.Ddl"/>) is checked by <see cref="DdlCompiler"/> and is not read here.
    /// </summary>
    internal static void Refuse(ISqlProvider provider, StatementKind kind, StatementShape.Shape shape)
    {
        if (kind != StatementKind.Ddl && shape.Longest is { } longest) Length(provider, longest.Kind, longest.Name);
    }

    /// <summary>
    /// The names a node of a typed data statement writes quoted: what the server would cut at the limit.
    /// </summary>
    internal static IEnumerable<(string Kind, string Name)> Written(Node node) => node switch
    {
        TableRef n => n.Alias is null ? [("table", n.Table)] : [("table", n.Table), ("alias", n.Alias)],
        ColumnRef n => [("column", n.Column)],
        AliasRef n => [("alias", n.Alias)],
        Aliased n => [("alias", n.Alias)],
        CommonTable n => [("common table expression", n.Table)],
        _ => WrittenBeside(node),
    };

    // The rest of the nodes that name an object: the qualifier of a star, a collation, the target of a data write.
    private static IEnumerable<(string Kind, string Name)> WrittenBeside(Node node) => node switch
    {
        Star { Qualifier: { } qualifier } => [("alias", qualifier)],
        OrderTerm { Collation: { } collation } => [("collation", collation)],
        InsertData n => [("table", n.Table)],
        DeleteData n => [("table", n.Table), ("column", n.Column)],
        _ => [],
    };
}
