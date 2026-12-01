// §803 reviewer test of ORML-126 (FULL, round 1), admitted as written; the only edits are this header.
// Witness: F3: PostgresCatalog.ViewAsync returned null for a created materialized view (Assert.NotNull).
using System.Threading.Tasks;
using Neemle.OrmLite;
using Neemle.OrmLite.Nodes;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration;

public sealed class MaterializedCatalogDiscoveryTests
{
    [SkippableFact]
    public async Task Catalog_finds_a_created_materialized_view_and_its_marker()
    {
        await using var scratch = await Scratch.OpenAsync("postgres");

        await scratch.ExecuteAsync(
            "CREATE TABLE review_catalog_source (n integer NOT NULL)");

        var definition = new ViewDefinition(
            "review_catalog_snapshot",
            new Select(
                [new ColumnRef("n")],
                new TableRef("review_catalog_source")))
        {
            Materialized = true
        };

        var builder = new MigrationBuilder(scratch.Db.Provider)
            .CreateView(definition);

        await MigrationRunner.ApplyAsync(
            scratch.Db.DataSource,
            scratch.Db.Provider,
            builder.Nodes);

        Assert.Equal("m", await scratch.ScalarAsync(
            "SELECT relkind::text FROM pg_catalog.pg_class " +
            "WHERE oid = 'review_catalog_snapshot'::regclass"));

        await using var connection =
            await scratch.Db.DataSource.OpenConnectionAsync();

        var catalog = scratch.Db.Provider.CreateCatalog(connection);
        var found = await catalog.ViewAsync(definition.View);

        Assert.NotNull(found);
        Assert.Equal(definition.View, found!.Name);
        Assert.Equal(definition.Marker(scratch.Db.Provider), found.Marker);
    }
}
