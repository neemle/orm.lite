using System.Threading.Tasks;
using Neemle.OrmLite.Tests.Integration.Mapping;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.SingleTable;

// One bound-column list renders a bulk insert and sizes its chunks (ORML-123, TL ruling 901ddc0f D3): a variant binds its
// discriminator on every row, an ordinary entity binds its values only, and an empty bulk insert writes nothing.
public sealed class VariantBulkInsertTests
{
    [Theory]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task Bulk_inserts_bind_the_columns_they_render(string provider)
    {
        const string source = """
            using System.Collections.Generic;
            using System.Threading.Tasks;
            using Neemle.OrmLite.Generated;

            [Table("bulk_plain")]
            public class P
            {
                public Guid Id { get; set; }
                public string Text { get; set; } = "";
            }

            [SingleTable("bulk_family", "kind")]
            public abstract class R
            {
                public Guid Id { get; set; }
                public string Text { get; set; } = "";
            }

            [Variant("a")] public sealed class A : R { public int Size { get; set; } }
            [Variant("b")] public sealed class B : R { }

            public static class Scenario
            {
                public static async Task<IReadOnlyList<string>> RunAsync(OrmContext db)
                {
                    var plain = new List<Row<P>>();
                    var variants = new List<Row<A>>();
                    for (var i = 1; i <= 3; i++)
                    {
                        plain.Add(new Row<P>().With(x => x.Id, new Guid(i, 0, 0, new byte[8])).With(x => x.Text, "p" + i));
                        variants.Add(new Row<A>().With(x => x.Id, new Guid(10 + i, 0, 0, new byte[8]))
                            .With(x => x.Text, "a" + i).With(x => x.Size, i));
                    }

                    var written = await POrm.Query(db).InsertManyAsync(plain) + await AOrm.Query(db).InsertManyAsync(variants);
                    string empty;
                    try { await AOrm.Query(db).InsertManyAsync([]); empty = "written"; }
                    catch (InvalidOperationException e) { empty = e.Message; }
                    var kinds = new List<string>();
                    foreach (var row in await ROrm.Query(db).OrderBy(x => x.Text).ToListAsync())
                        kinds.Add(row.GetType().Name + " " + row.Text);

                    return [written.ToString(), empty, await POrm.Query(db).CountAsync() + "", await BOrm.Query(db).CountAsync() + "",
                        string.Join(", ", kinds)];
                }
            }
            """;

        await using var engine = await MappingEngine.OpenAsync(provider);
        var actual = await MappingGenerator.Run(source).ScenarioAsync(engine.Db);

        Assert.Equal(new[] { "6", "InsertManyAsync needs at least one row.", "3", "0", "A a1, A a2, A a3" }, actual);
    }
}
