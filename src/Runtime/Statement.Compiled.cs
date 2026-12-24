using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite;

public sealed partial record Statement
{
    // The one place a Statement is stamped. The text is written here, by the provider it is given, from the tree it is
    // given: a caller of this member (the compiler, the run members that inspected the tree already and hand the shape on so
    // it is not read again, or an assembly the Runtime grants InternalsVisibleTo) cannot hand it text. The stamp is the provider's own dialect, so a provider written elsewhere compiles a statement with no stamp.
    internal static Statement Compiled(Node tree, ISqlProvider provider, StatementKind kind, string? table, StatementShape.Shape shape,
        QueryScope? scope = null, bool lead = false, VersionAccess? access = null)
    {
        StatementCompiler.RequireCapabilities(tree, provider, table);
        var written = Written(provider, tree, kind, scope, lead, access ?? new VersionAccess(VersionedGuard.ByHand), out var uses);
        return new Statement(written.Text, StatementCompiler.Ordered(written.Parameters), kind)
        {
            Classifier = kind == StatementKind.Write ? provider : null,
            Dialect = shape.Runs(kind) ? provider.Dialect : null,
            PrimaryOnly = shape.NeedsPrimary,
            Uses = uses,
        };
    }

    private static SerializedStatement Written(ISqlProvider provider, Node tree, StatementKind kind, QueryScope? scope, bool lead,
        VersionAccess access, out IReadOnlyList<VersionedUse> uses)
    {
        var serializer = provider.CreateSerializer();
        var lowered = provider.Lower(tree);
        uses = [];
        if (serializer is not IScopedSerializer pass)
        {
            VersionedGuard.RefuseUnscoped(lowered);
            return serializer.Serialize(lowered);
        }
        var mode = kind is StatementKind.Read or StatementKind.Write ? ScopeMode.Run
            : tree is CreateView ? ScopeMode.View : ScopeMode.Migration;
        var scopes = new TableScopes(scope ?? QueryScope.None, lead, mode, access);
        var written = pass.Serialize(lowered, scopes);
        uses = scopes.Uses;
        return written;
    }
}
