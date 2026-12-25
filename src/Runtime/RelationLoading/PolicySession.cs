using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite;

internal sealed class PolicySession<T>(GraphQueryState<T> state, GraphLimits limits) : IPolicySession where T : class
{
    public GraphLimits Limits { get; } = limits;

    private readonly List<PolicyKnownEntity> _known = [];

    public IPolicyOperation Operation(GraphReadContext context)
    {
        if (ReadsNamedRead()) RefuseNamedRead();
        return new PolicyOperation<T>(context, GraphPlanner.Build(state, new GraphRequest<T>(context.Limits)));
    }

    private bool ReadsNamedRead() => state.Root.With is { } with
        && with.Tables.OfType<CommonTable>().Any(t => t.Table == state.Root.From?.Table);

    private static void RefuseNamedRead()
    {
        GraphModel.Find(typeof(T));
        throw new GraphRequestException(GraphRequestError.UnsupportedShape, reason:
            $"A named read (CTE) cannot be read as {typeof(T).Name} entities, because a relation-loading policy or "
            + "relation scope does not work inside a named read. Where the named read only filters, apply those "
            + "filters to a query over the entity's own table.");
    }

    public void Remember(object entity, IGraphEntityBinding binding) => _known.Add(new PolicyKnownEntity(entity, binding
            ));

    public void Seed(GraphReadContext context)
    {
        foreach (var known in _known) known.Seed(context);
    }
}
