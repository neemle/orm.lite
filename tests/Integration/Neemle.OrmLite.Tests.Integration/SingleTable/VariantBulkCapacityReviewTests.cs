// Provenance (§3.3): ORML-123, FULL pass, round 2 (fresh FULL pass at a4ce5f6); reviewer-authored, placed unchanged.
using System.Threading.Tasks;
using Neemle.OrmLite.Tests.Integration.Mapping;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.SingleTable;

public sealed class VariantBulkCapacityReviewTests
{
    [Theory]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task Chunking_counts_the_discriminator_parameter(
        string provider)
    {
        const string source = """
            using System.Collections.Generic;
            using System.Threading.Tasks;
            using Neemle.OrmLite.Generated;

            [SingleTable("review_variant_bulk_capacity", "kind")]
            public abstract class R
            {
                public Guid Id { get; set; }
            }

            [Variant("a")]
            public sealed class A : R { }

            public static class Scenario
            {
                public static async Task<IReadOnlyList<string>> RunAsync(
                    OrmContext db)
                {
                    var count = db.Provider.MaxBindParameters / 2 + 1;
                    var rows = new List<Row<A>>(count);

                    for (var i = 1; i <= count; i++)
                    {
                        var id = new Guid(i, 0, 0, new byte[8]);
                        rows.Add(new Row<A>().With(x => x.Id, id));
                    }

                    var written = await AOrm.Query(db)
                        .InsertManyAsync(rows);
                    var stored = await AOrm.Query(db).CountAsync();

                    return new[]
                    {
                        written.ToString(),
                        stored.ToString()
                    };
                }
            }
            """;

        await using var engine = await MappingEngine.OpenAsync(provider);
        var expected =
            (engine.Db.Provider.MaxBindParameters / 2 + 1).ToString();

        var actual = await MappingGenerator.Run(source)
            .ScenarioAsync(engine.Db);

        Assert.Equal(new[] { expected, expected }, actual);
    }
}
