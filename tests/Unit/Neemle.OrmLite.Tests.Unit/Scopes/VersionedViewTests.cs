using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Unit.Scopes;

public sealed class VersionedViewTests
{
    private static CreateView Over(string table) =>
        new("view_of_" + table, new Select([new ColumnRef("id"), new ColumnRef("name")], new TableRef(table)));

    [Theory(DisplayName = "AC-37 the text of a view over an Orm table carries the current-version term and the live term, and over a plain table neither")]
    [MemberData(nameof(Providers))]
    public void A_view_text_is_written_by_the_scope_pass(string provider)
    {
        var versioned = ViewDefinitions.Text(ScopeModel.Provider(provider), Over("scope_versioned"));
        var plain = ViewDefinitions.Text(ScopeModel.Provider(provider), Over("scope_plain"));

        Assert.Contains("\"_cur\" = 1", versioned, StringComparison.Ordinal);
        Assert.Contains("\"deleted_at\" IS NULL", versioned, StringComparison.Ordinal);
        Assert.DoesNotContain("_cur", plain, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "AC-37 the PostgreSQL migration rendering of a view over an Orm table carries the current-version term")]
    public void A_rendered_postgres_view_carries_the_terms()
    {
        var rendered = DdlCompiler.Render([Over("scope_versioned")], ScopeModel.Provider(nameof(Postgres.PostgresProvider)));

        Assert.Contains(rendered, sql => sql.Contains("\"_cur\" = 1", StringComparison.Ordinal));
    }

    [Theory(DisplayName = "AC-37 the marker of a view is the hash of the text that is created, so a change of history mode changes it")]
    [MemberData(nameof(Providers))]
    public void A_view_marker_follows_the_created_text(string provider)
    {
        var target = ScopeModel.Provider(provider);
        var node = Over("scope_versioned");

        var marker = ViewDefinitions.Marker(target, node);

        Assert.Equal(OrmSchema.StableHash([ViewDefinitions.Text(target, node)]), marker);
        Assert.NotEqual(OrmSchema.StableHash([target.CreateSerializer().Serialize(node).Text]), marker);
        Assert.Equal(marker, new ViewDefinition(node.View, node.Query).Marker(target));
    }

    public static IEnumerable<object[]> Providers() => ScopeModel.Providers();
}
