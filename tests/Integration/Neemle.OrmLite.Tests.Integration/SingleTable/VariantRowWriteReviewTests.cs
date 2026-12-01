// Provenance (§3.3): ORML-123, FULL pass, round 2; reviewer-authored, placed unchanged.
using System.Threading.Tasks;
using Neemle.OrmLite.Tests.Integration.Mapping;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.SingleTable;

public sealed class VariantRowWriteReviewTests
{
    [Theory]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task Row_writes_preserve_family_boundaries(string provider)
    {
        const string source = """
            using System.Collections.Generic;
            using System.Threading.Tasks;
            using Neemle.OrmLite.Generated;

            [SingleTable("review_row_family", "kind")]
            public abstract class R
            {
                public Guid Id { get; set; }
                public string Text { get; set; } = "";
            }

            [Variant("a")] public sealed class A : R { }
            [Variant("b")] public sealed class B : R { }

            public static class Scenario
            {
                public static async Task<IReadOnlyList<string>> RunAsync(OrmContext db)
                {
                    var first = new Guid(1, 0, 0, new byte[8]);
                    var second = new Guid(2, 0, 0, new byte[8]);

                    await AOrm.InsertAsync(db,
                        new A { Id = first, Text = "original" });

                    await BOrm.Query(db).UpsertAsync(
                        new Row<B>()
                            .With(x => x.Id, first)
                            .With(x => x.Text, "overwritten"),
                        [x => x.Id],
                        OnConflict.DoUpdate,
                        [UpsertSet<B>.Inserted(x => x.Text)]);

                    var text = (await AOrm.GetAsync(db, first))!.Text;

                    await BOrm.Query(db).InsertManyAsync(
                        [new Row<B>()
                            .With(x => x.Id, second)
                            .With(x => x.Text, "inserted")]);

                    var count = await BOrm.Query(db)
                        .Where(x => x.Id == second).CountAsync();

                    string kind;
                    try
                    {
                        kind = (await ROrm.GetAsync(db, second))
                            ?.GetType().Name ?? "null";
                    }
                    catch (InvalidOperationException e)
                        when (e.Message.Contains("no declared [Variant]"))
                    {
                        kind = "unknown";
                    }

                    return [text, count.ToString(), kind];
                }
            }
            """;

        await using var engine = await MappingEngine.OpenAsync(provider);
        var actual = await MappingGenerator.Run(source).ScenarioAsync(engine.Db);

        Assert.Equal(new[] { "original", "1", "B" }, actual);
    }
}
