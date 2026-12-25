using System.Data;
using Neemle.OrmLite.Tests.Unit.Doubles;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.RelationLoading;

[Collection("GraphRegistry")]
public sealed class NamedReadPolicyTests
{
    private const string Refusal =
        "Graph request refused: UnsupportedShape. A named read (CTE) cannot be read as Governed entities, because a "
        + "relation-loading policy or relation scope does not work inside a named read. Where the named read only "
        + "filters, apply those filters to a query over the entity's own table.";

    private sealed record Unmapped(long Id);

    static NamedReadPolicyTests() => OrmMeta.Register<Unmapped>("unmapped", _ => "id", ["id"]);

    [Fact]
    public async Task A_named_read_of_a_policy_entity_is_refused_with_its_reason_before_any_statement()
    {
        var database = new StatementDatabase();
        var context = database.Context();
        var named = Governance.Query(context).Where(g => g.Id > 1).AsCte("named");

        var error = await Assert.ThrowsAsync<GraphRequestException>(() => context.Query(named).ToListAsync());

        Assert.Equal(GraphRequestError.UnsupportedShape, error.Error);
        Assert.Equal(Refusal, error.Message);
        Assert.Empty(database.Commands);
    }

    [Fact]
    public async Task A_query_that_only_filters_by_a_named_read_still_reads_through_the_policy()
    {
        var rows = new DataTable();
        rows.Columns.Add("id", typeof(long));
        rows.Columns.Add("parent_id", typeof(long));
        rows.Rows.Add(2L, 1L);
        var database = new StatementDatabase().Answer(rows);
        var context = database.Context();
        var named = Governance.Query(context).Where(g => g.Id > 1).AsCte("named");

        var read = await Governance.Query(context).WhereIn(g => g.Id, named).ToListAsync();

        Assert.Equal([new Governed(2, 1)], read);
        Assert.StartsWith("WITH \"named\" AS", Assert.Single(database.Commands).Text);
    }

    [Fact]
    public async Task An_entity_that_is_not_in_the_graph_model_is_still_reported_as_unregistered()
    {
        var database = new StatementDatabase();
        var context = database.Context();
        var named = new Query<Unmapped>(context, r => new(r.GetInt64(0))).AsCte("named");
        var limits = new GraphLimits(new GraphTraversalLimits(1, 1, 1), new GraphWorkLimits(1, 1, 1));
        await using var scope = await LoadingScope.OpenAsync(context,
            new LoadingScopeOptions(limits, 1, TimeSpan.FromMinutes(1)));

        var error = await Assert.ThrowsAsync<GraphRequestException>(() =>
            context.Query(named).ToListAsync(new RelationReadOptions(Scope: scope)));

        Assert.Equal(GraphRequestError.UnregisteredEntity, error.Error);
        Assert.Empty(database.Commands);
    }
}
