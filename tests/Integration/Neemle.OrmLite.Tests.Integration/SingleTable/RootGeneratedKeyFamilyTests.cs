using Neemle.OrmLite.Tests.Integration.Mapping;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.SingleTable;

// ORML-297 (ORML-476, leaf B2): a [SingleTable] root's [Key, DatabaseGenerated] key is the generated key of every variant, for an
// int and a long key, on both providers. The key is never supplied, is set on the entity, and the discriminator is still
// written; an UNVERSIONED family addressed through the WRONG variant reads null, changes no row on update (a sole key's UpdateAsync
// returns no count) and deletes 0 rows.
public sealed class RootGeneratedKeyFamilyTests
{
    private const string Model = """
        using System.Collections.Generic;
        using System.Linq;
        using System.Threading.Tasks;
        using Neemle.OrmLite.Generated;

        [SingleTable("m297_tickets", "kind")]
        public abstract class Ticket
        {
            [Key, DatabaseGenerated] public long Id { get; set; }
            public string Title { get; set; } = "";
        }

        [Variant("bug")] public sealed class Bug : Ticket { public int Severity { get; set; } }

        [Variant("chore")] public sealed class Chore : Ticket { public int Points { get; set; } }

        [SingleTable("m297_slips", "kind")]
        public abstract class Slip
        {
            [Key, DatabaseGenerated] public int Id { get; set; }
            public string Title { get; set; } = "";
        }

        [Variant("red")] public sealed class Red : Slip { public int Level { get; set; } }

        [Variant("blue")] public sealed class Blue : Slip { public int Depth { get; set; } }

        public static class Scenario
        {
            private static string Show(Ticket? t) => t switch
            {
                Bug b => "bug " + b.Title + " " + b.Severity,
                Chore c => "chore " + c.Title + " " + c.Points,
                _ => "none",
            };

            private static string Show(Slip? s) => s switch
            {
                Red r => "red " + r.Title + " " + r.Level,
                Blue b => "blue " + b.Title + " " + b.Depth,
                _ => "none",
            };

            public static async Task<IReadOnlyList<string>> RunAsync(OrmContext db)
            {
                var lines = new List<string>();
                var bug = new Bug { Title = "b1", Severity = 2 };
                var chore = new Chore { Title = "c1", Points = 5 };
                await BugOrm.InsertAsync(db, bug);
                await TicketOrm.InsertAsync(db, chore);
                lines.Add("long keys: " + (bug.Id > 0) + ", " + (chore.Id > bug.Id));
                lines.Add("long root read: " + Show(await TicketOrm.GetAsync(db, bug.Id)) + ", " + Show(await TicketOrm.GetAsync(db, chore.Id)));
                lines.Add("long own get: " + Show(await BugOrm.GetAsync(db, bug.Id)) + ", wrong get: " + Show(await ChoreOrm.GetAsync(db, bug.Id)));
                bug.Title = "b2";
                await BugOrm.UpdateAsync(db, bug);
                lines.Add("long own update: " + Show(await BugOrm.GetAsync(db, bug.Id)));
                await ChoreOrm.UpdateAsync(db, new Chore { Id = bug.Id, Title = "hijack", Points = 9 });
                await TicketOrm.UpdateAsync(db, new Chore { Id = bug.Id, Title = "hijack", Points = 9 });
                lines.Add("long after the wrong-variant updates: " + Show(await TicketOrm.GetAsync(db, bug.Id)));
                lines.Add("long wrong delete: " + await ChoreOrm.DeleteAsync(db, bug.Id) + ", still: " + Show(await BugOrm.GetAsync(db, bug.Id)));
                lines.Add("long own delete: " + await BugOrm.DeleteAsync(db, bug.Id) + ", left: " + await TicketOrm.Query(db).CountAsync()
                    + " " + Show(await TicketOrm.GetAsync(db, chore.Id)));

                var red = new Red { Title = "r1", Level = 1 };
                var blue = new Blue { Title = "u1", Depth = 4 };
                await RedOrm.InsertAsync(db, red);
                await SlipOrm.InsertAsync(db, blue);
                lines.Add("int keys: " + (red.Id > 0) + ", " + (blue.Id > red.Id));
                lines.Add("int root read: " + Show(await SlipOrm.GetAsync(db, red.Id)) + ", " + Show(await SlipOrm.GetAsync(db, blue.Id)));
                lines.Add("int own get: " + Show(await RedOrm.GetAsync(db, red.Id)) + ", wrong get: " + Show(await BlueOrm.GetAsync(db, red.Id)));
                red.Title = "r2";
                await RedOrm.UpdateAsync(db, red);
                lines.Add("int own update: " + Show(await RedOrm.GetAsync(db, red.Id)));
                await BlueOrm.UpdateAsync(db, new Blue { Id = red.Id, Title = "hijack", Depth = 9 });
                await SlipOrm.UpdateAsync(db, new Blue { Id = red.Id, Title = "hijack", Depth = 9 });
                lines.Add("int after the wrong-variant updates: " + Show(await SlipOrm.GetAsync(db, red.Id)));
                lines.Add("int wrong delete: " + await BlueOrm.DeleteAsync(db, red.Id) + ", still: " + Show(await RedOrm.GetAsync(db, red.Id)));
                lines.Add("int own delete: " + await RedOrm.DeleteAsync(db, red.Id) + ", left: " + await SlipOrm.Query(db).CountAsync()
                    + " " + Show(await SlipOrm.GetAsync(db, blue.Id)));
                return lines;
            }
        }
        """;

    [Theory(DisplayName = "a family root's generated int or long key is generated for every variant on a real engine, and a wrong-variant key reads null and changes no row")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task A_root_generated_key_serves_every_variant(string provider)
    {
        await using var engine = await MappingEngine.OpenAsync(provider);

        var lines = await MappingGenerator.Run(Model).ScenarioAsync(engine.Db);

        Assert.Equal(
            [
                "long keys: True, True",
                "long root read: bug b1 2, chore c1 5",
                "long own get: bug b1 2, wrong get: none",
                "long own update: bug b2 2",
                "long after the wrong-variant updates: bug b2 2",
                "long wrong delete: 0, still: bug b2 2",
                "long own delete: 1, left: 1 chore c1 5",
                "int keys: True, True",
                "int root read: red r1 1, blue u1 4",
                "int own get: red r1 1, wrong get: none",
                "int own update: red r2 1",
                "int after the wrong-variant updates: red r2 1",
                "int wrong delete: 0, still: red r2 1",
                "int own delete: 1, left: 1 blue u1 4",
            ],
            lines);
    }
}
