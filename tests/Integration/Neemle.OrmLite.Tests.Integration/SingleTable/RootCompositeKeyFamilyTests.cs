using Neemle.OrmLite.Tests.Integration.Mapping;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.SingleTable;

// ORML-297 (ORML-477, leaf B3): a [SingleTable] root's two-part composite key is the composite key of every variant, on both
// providers. The same two key parts addressed through the WRONG variant read null and update and delete 0 rows, and a call
// with only one correct part touches nothing.
public sealed class RootCompositeKeyFamilyTests
{
    private const string Model = """
        using System.Collections.Generic;
        using System.Linq;
        using System.Threading.Tasks;
        using Neemle.OrmLite.Generated;

        [SingleTable("m297_lines", "kind")]
        public abstract class Line
        {
            [Key(Order = 1)] public Guid Tenant { get; set; }
            [Key(Order = 2)] public int No { get; set; }
            public string Text { get; set; } = "";
        }

        [Variant("charge")] public sealed class Charge : Line { public int Cents { get; set; } }

        [Variant("credit")] public sealed class Credit : Line { public string Reason { get; set; } = ""; }

        public static class Scenario
        {
            private static Guid Id(int n) => new Guid(n, 0, 0, new byte[8]);

            private static string Show(Line? l) => l switch
            {
                Charge c => "charge " + c.No + " " + c.Text + " " + c.Cents,
                Credit c => "credit " + c.No + " " + c.Text + " " + c.Reason,
                _ => "none",
            };

            public static async Task<IReadOnlyList<string>> RunAsync(OrmContext db)
            {
                var lines = new List<string>();
                await ChargeOrm.InsertAsync(db, new Charge { Tenant = Id(1), No = 1, Text = "c", Cents = 500 });
                await LineOrm.InsertAsync(db, new Credit { Tenant = Id(1), No = 2, Text = "k", Reason = "late" });
                lines.Add("root read: " + Show(await LineOrm.GetAsync(db, Id(1), 1)) + ", " + Show(await LineOrm.GetAsync(db, Id(1), 2)));
                lines.Add("own get: " + Show(await ChargeOrm.GetAsync(db, Id(1), 1)) + ", " + Show(await CreditOrm.GetAsync(db, Id(1), 2)));
                lines.Add("wrong-variant get: " + Show(await CreditOrm.GetAsync(db, Id(1), 1)) + ", " + Show(await ChargeOrm.GetAsync(db, Id(1), 2)));
                lines.Add("one correct part: " + Show(await ChargeOrm.GetAsync(db, Id(1), 2)) + ", " + Show(await ChargeOrm.GetAsync(db, Id(2), 1)));

                lines.Add("own update: " + await ChargeOrm.UpdateAsync(db, new Charge { Tenant = Id(1), No = 1, Text = "c2", Cents = 600 }));
                lines.Add("wrong-variant update: " + await CreditOrm.UpdateAsync(db, new Credit { Tenant = Id(1), No = 1, Text = "hijack", Reason = "x" })
                    + ", root wrong update: " + await LineOrm.UpdateAsync(db, new Credit { Tenant = Id(1), No = 1, Text = "hijack", Reason = "x" }));
                lines.Add("one-part update: " + await ChargeOrm.UpdateAsync(db, new Charge { Tenant = Id(2), No = 1, Text = "other", Cents = 1 })
                    + ", " + await ChargeOrm.UpdateAsync(db, new Charge { Tenant = Id(1), No = 3, Text = "other", Cents = 1 }));
                lines.Add("after the writes: " + Show(await ChargeOrm.GetAsync(db, Id(1), 1)) + ", " + Show(await CreditOrm.GetAsync(db, Id(1), 2)));

                lines.Add("wrong-variant delete: " + await CreditOrm.DeleteAsync(db, Id(1), 1) + ", " + await ChargeOrm.DeleteAsync(db, Id(1), 2));
                lines.Add("one-part delete: " + await ChargeOrm.DeleteAsync(db, Id(2), 1) + ", " + await ChargeOrm.DeleteAsync(db, Id(1), 3));
                lines.Add("still: " + await LineOrm.Query(db).CountAsync());
                lines.Add("own delete: " + await ChargeOrm.DeleteAsync(db, Id(1), 1) + ", left: " + await LineOrm.Query(db).CountAsync()
                    + " " + Show(await LineOrm.GetAsync(db, Id(1), 2)));
                return lines;
            }
        }
        """;

    [Theory(DisplayName = "a family root's two-part composite key serves every variant on a real engine, and the same parts through the wrong variant touch nothing")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task A_root_composite_key_serves_every_variant(string provider)
    {
        await using var engine = await MappingEngine.OpenAsync(provider);

        var lines = await MappingGenerator.Run(Model).ScenarioAsync(engine.Db);

        Assert.Equal(
            [
                "root read: charge 1 c 500, credit 2 k late",
                "own get: charge 1 c 500, credit 2 k late",
                "wrong-variant get: none, none",
                "one correct part: none, none",
                "own update: 1",
                "wrong-variant update: 0, root wrong update: 0",
                "one-part update: 0, 0",
                "after the writes: charge 1 c2 600, credit 2 k late",
                "wrong-variant delete: 0, 0",
                "one-part delete: 0, 0",
                "still: 2",
                "own delete: 1, left: 1 credit 2 k late",
            ],
            lines);
    }
}
