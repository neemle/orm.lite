using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite;

public sealed partial record Statement
{
    // The one place a Statement is stamped. The text is written here, by the provider it is given, from the tree it is
    // given: a caller of this member (the compiler, the run members that inspected the tree already and hand the shape on so
    // it is not read again, or an assembly the Runtime grants InternalsVisibleTo) cannot hand it text. The stamp is the provider's own dialect, so a provider written elsewhere compiles a statement with no stamp.
    internal static Statement Compiled(Node tree, ISqlProvider provider, StatementKind kind, string? table, StatementShape.Shape shape)
    {
        StatementCompiler.RequireCapabilities(tree, provider, table);
        var written = provider.CreateSerializer().Serialize(provider.Lower(tree));
        return new Statement(written.Text, StatementCompiler.Ordered(written.Parameters), kind)
        {
            Classifier = kind == StatementKind.Write ? provider : null,
            Dialect = shape.Runs(kind) ? provider.Dialect : null,
            PrimaryOnly = shape.NeedsPrimary,
        };
    }
}
