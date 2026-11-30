using Neemle.OrmLite.Tests.Integration.Mapping;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.Embedded;

public sealed class EmbeddedRoundTripTests
{
    private const string Model = """
        using System.Collections.Generic;
        using System.Linq;
        using System.Threading.Tasks;
        using Neemle.OrmLite.Generated;

        public class Address
        {
            public string Street { get; set; } = "";
            public string? City { get; set; }
            public int Zip { get; set; }
        }

        [Table("m2_customers")]
        [Index("Home.City", "Name", Unique = true)]
        public class Customer
        {
            [Key] public Guid Id { get; set; }
            public string Name { get; set; } = "";
            [Embedded("home")] public Address Home { get; set; } = new();
            [Embedded("work")] public Address? Work { get; set; }
        }

        public class Money
        {
            public decimal Amount { get; set; }
            public string Currency { get; set; } = "";
        }

        [Table("m2_prices")]
        public class Price
        {
            public Guid Id { get; init; }
            [Embedded("net")] public required Money Net { get; init; }
            [Embedded("gross")] public required Money Gross { get; set; }
        }

        [Table("m2_taxes")]
        public class Tax
        {
            [System.Diagnostics.CodeAnalysis.SetsRequiredMembers] public Tax() { }
            public Guid Id { get; set; }
            [Embedded("due")] public required Money Due { get; set; } = new();
        }

        public static class Scenario
        {
            private static readonly Guid A = Guid.Parse("00000000-0000-0000-0000-00000000000a");
            private static readonly Guid B = Guid.Parse("00000000-0000-0000-0000-00000000000b");

            public static async Task<IReadOnlyList<string>> RunAsync(OrmContext db)
            {
                var lines = new List<string>();
                await CustomerOrm.InsertAsync(db, new Customer
                {
                    Id = A, Name = "a", Home = new Address { Street = "Main 1", City = "Kyiv", Zip = 1 },
                    Work = new Address { Street = "Side 2", City = "Lviv", Zip = 2 },
                });
                await CustomerOrm.InsertAsync(db, new Customer
                {
                    Id = B, Name = "b", Home = new Address { Street = "Main 3", City = null, Zip = 3 }, Work = null,
                });
                lines.Add(Show(await CustomerOrm.GetAsync(db, A)));
                lines.Add(Show(await CustomerOrm.GetAsync(db, B)));
                var city = "Lviv";
                var byWork = await CustomerOrm.Query(db).Where(c => c.Work!.City == city).ToListAsync();
                lines.Add("work in Lviv: " + string.Join(",", byWork.Select(c => c.Name)));
                var byHome = await CustomerOrm.Query(db).Where(c => c.Home.Zip >= 3).OrderBy(c => c.Home.Street).ToListAsync();
                lines.Add("home zip >= 3: " + string.Join(",", byHome.Select(c => c.Name)));
                var a = (await CustomerOrm.GetAsync(db, A))!;
                a.Work = null;
                a.Home.City = "Odesa";
                await CustomerOrm.UpdateAsync(db, a);
                lines.Add(Show(await CustomerOrm.GetAsync(db, A)));
                lines.Add("cleared work rows: " + await CustomerOrm.Query(db).Where(c => c.Work!.Street == null).CountAsync());
                var masked = await CustomerOrm.Query(db).Redact(c => c.Home.City).Where(c => c.Name == "a").ToListAsync();
                lines.Add("masked city: " + (masked.Single().Home.City ?? "null") + " street=" + masked.Single().Home.Street);
                var scalar = await CustomerOrm.Query(db).Redact(c => c.Home.City).Where(c => c.Name == "a").ScalarAsync<string?>(c => c.Home.City);
                lines.Add("masked scalar: " + (scalar ?? "null"));
                await PriceOrm.InsertAsync(db, new Price
                {
                    Id = A, Net = new Money { Amount = 12.5m, Currency = "EUR" }, Gross = new Money { Amount = 15m, Currency = "EUR" },
                });
                var price = (await PriceOrm.GetAsync(db, A))!;
                lines.Add("price " + Amount(price.Net) + " gross " + Amount(price.Gross));
                await TaxOrm.InsertAsync(db, new Tax { Id = A, Due = new Money { Amount = 2m, Currency = "UAH" } });
                lines.Add("tax " + Amount((await TaxOrm.GetAsync(db, A))!.Due));
                try
                {
                    await CustomerOrm.InsertAsync(db, new Customer { Id = Guid.NewGuid(), Name = "c", Home = null! });
                    lines.Add("null home: written");
                }
                catch (ArgumentException e) { lines.Add("null home: refused, " + e.ParamName); }
                lines.Add("customers: " + await CustomerOrm.Query(db).CountAsync());
                return lines;
            }

            private static string Amount(Money m) =>
                m.Amount.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + " " + m.Currency;

            private static string Show(Customer? c) =>
                c!.Name + " home=" + c.Home.Street + "/" + (c.Home.City ?? "null") + "/" + c.Home.Zip
                + " work=" + (c.Work is null ? "null" : c.Work.Street + "/" + c.Work.City + "/" + c.Work.Zip);
        }
        """;

    [Theory(DisplayName = "embedded objects round-trip through generated insert, get, update and a leaf query")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task Embedded_objects_round_trip(string provider)
    {
        await using var engine = await MappingEngine.OpenAsync(provider);

        var run = MappingGenerator.Run(Model);
        var lines = await run.ScenarioAsync(engine.Db);

        Assert.Equal(
            [
                "a home=Main 1/Kyiv/1 work=Side 2/Lviv/2",
                "b home=Main 3/null/3 work=null",
                "work in Lviv: a",
                "home zip >= 3: b",
                "a home=Main 1/Odesa/1 work=null",
                "cleared work rows: 2",
                "masked city: null street=Main 1",
                "masked scalar: null",
                "price 12.50 EUR gross 15.00 EUR",
                "tax 2.00 UAH",
                "null home: refused, Home",
                "customers: 2",
            ],
            lines);
        Assert.Equal(1, run.Declarations("Customer", "Home"));
    }

    [Fact(DisplayName = "an entity-level [Index] over an embedded leaf is a real index on the prefixed column")]
    public async Task Leaf_indexes_reach_the_catalog()
    {
        await using var engine = await MappingEngine.OpenAsync("postgres");
        await MappingGenerator.Run(Model).ScenarioAsync(engine.Db);

        Assert.Equal(
            ["CREATE UNIQUE INDEX ix_m2_customers_home_city_name ON public.m2_customers USING btree (home_city, name)"],
            await Catalog.IndexesAsync(engine, "m2_customers"));
    }
}
