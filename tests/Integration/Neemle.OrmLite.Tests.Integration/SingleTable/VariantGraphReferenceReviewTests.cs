// Provenance (§3.3): ORML-123, FULL pass, round 2; reviewer-authored, placed unchanged.
using System.Threading.Tasks;
using Neemle.OrmLite.Tests.Integration.Mapping;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.SingleTable;

public sealed class VariantGraphReferenceReviewTests
{
    [Theory]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task Graph_reference_does_not_read_a_sibling(string provider)
    {
        const string source = """
            using System.Collections.Generic;
            using System.Threading.Tasks;
            using Neemle.OrmLite.Generated;

            [SingleTable("review_graph_family", "kind")]
            public abstract class R
            {
                public Guid Id { get; set; }
                public string Text { get; set; } = "";
            }

            [Variant("a")] public sealed class A : R { }
            [Variant("b")] public sealed class B : R { }

            [Table("review_graph_holders")]
            public class Holder
            {
                public Guid Id { get; set; }
                public Guid BId { get; set; }
                [Reference(nameof(BId))]
                public B? Target { get; set; }
            }

            public static class Scenario
            {
                public static async Task<IReadOnlyList<string>> RunAsync(OrmContext db)
                {
                    var id = new Guid(1, 0, 0, new byte[8]);
                    await AOrm.InsertAsync(db,
                        new A { Id = id, Text = "A-only" });
                    await HolderOrm.InsertAsync(db,
                        new Holder { Id = id, BId = id });

                    var direct = await BOrm.GetAsync(db, id);

                    var request = new GraphRequest<Holder>(
                        new GraphLimits(
                            new GraphTraversalLimits(1, 1, 1),
                            new GraphWorkLimits(10, 10, 10)),
                        HolderOrm.Paths.Target);

                    var holders = await HolderOrm.Query(db)
                        .ToGraphListAsync(request);
                    var target = holders[0].Target;

                    return [
                        direct is null ? "null" : direct.GetType().Name,
                        target is null
                            ? "null"
                            : target.GetType().Name + ":" + target.Text
                    ];
                }
            }
            """;

        await using var engine = await MappingEngine.OpenAsync(provider);
        var actual = await MappingGenerator.Run(source).ScenarioAsync(engine.Db);

        Assert.Equal(new[] { "null", "null" }, actual);
    }
}
