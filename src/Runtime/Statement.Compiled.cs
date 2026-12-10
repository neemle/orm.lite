using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite;

public sealed partial record Statement
{
    // The one place a Statement is stamped. The text is written here, by the provider it is given, from the tree it is
    // given: a caller of this member (the compiler, the run members that inspected the tree already and hand the shape on so
    // it is not read again, or an assembly the Runtime grants InternalsVisibleTo) cannot hand it text. The stamp is the provider's own dialect, so a provider written elsewhere compiles a statement with no stamp.
    internal static Statement Compiled(Node tree, ISqlProvider provider, StatementKind kind, string? table, StatementShape.Shape shape,
        QueryScope? scope = null, bool lead = false)
    {
        StatementCompiler.RequireCapabilities(tree, provider, table);
        var written = Written(provider, tree, kind, scope, lead);
        return new Statement(written.Text, StatementCompiler.Ordered(written.Parameters), kind)
        {
            Classifier = kind == StatementKind.Write ? provider : null,
            Dialect = shape.Runs(kind) ? provider.Dialect : null,
            PrimaryOnly = shape.NeedsPrimary,
        };
    }

    private static SerializedStatement Written(ISqlProvider provider, Node tree, StatementKind kind, QueryScope? scope, bool lead)
    {
        var serializer = provider.CreateSerializer();
        var lowered = provider.Lower(tree);
        var scoped = kind is StatementKind.Read or StatementKind.Write || tree is CreateView;
        return scope is { } wanted && scoped && serializer is IScopedSerializer pass
            ? pass.Serialize(lowered, TableScopes.Of(wanted, lead))
            : serializer.Serialize(lowered);
    }
}
