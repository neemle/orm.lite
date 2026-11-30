using Neemle.OrmLite.Tests.Integration.Mapping;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.ExternalMapping;

public sealed class ExternalMappingRoundTripTests
{
    private const string Model = """
        using System.Collections.Generic;
        using System.Linq;
        using System.Threading.Tasks;
        using Neemle.OrmLite.Generated;

        public class Contact
        {
            public Guid ContactId { get; set; }
            public Guid Id { get; set; }
            public string Name { get; set; } = "";
            public int? Age { get; set; }
            public string Note { get; set; } = "not stored";
        }

        [ExternalMapping(typeof(Contact), "m2_contacts")]
        [ExternalColumn(nameof(Contact.ContactId), "contact_id", Key = true)]
        [ExternalColumn(nameof(Contact.Id), "legacy_id")]
        [ExternalColumn(nameof(Contact.Name), "full_name")]
        [ExternalColumn(nameof(Contact.Age), "age")]
        public static partial class ContactMap { }

        public static class Scenario
        {
            private static Guid Id(int n) => new Guid(n, 0, 0, new byte[8]);

            public static async Task<IReadOnlyList<string>> RunAsync(OrmContext db)
            {
                var lines = new List<string>();
                await ContactMap.InsertAsync(db, new Contact { ContactId = Id(1), Id = Id(7), Name = "Ann", Age = 30, Note = "x" });
                await using (var conn = await db.DataSource.OpenConnectionAsync())
                    await ContactMap.InsertAsync(db, conn, new Contact { ContactId = Id(2), Name = "Bob" });
                var ann = (await ContactMap.GetAsync(db, Id(1)))!;
                lines.Add(ann.Name + " " + ann.Age + " legacy=" + (ann.Id == Id(7)) + " note=" + ann.Note);
                var adults = await ContactMap.Query(db).Where(c => c.Age >= 18).OrderBy(c => c.Name).ToListAsync();
                lines.Add("adults: " + string.Join(",", adults.Select(c => c.Name)));
                ann.Name = "Anna";
                await ContactMap.UpdateAsync(db, ann);
                lines.Add("renamed: " + (await ContactMap.GetAsync(db, Id(1)))!.Name);
                await using (var conn = await db.DataSource.OpenConnectionAsync())
                {
                    var bob = (await ContactMap.GetAsync(db, conn, Id(2)))!;
                    bob.Age = 9;
                    await ContactMap.UpdateAsync(db, conn, bob);
                    lines.Add("bob " + (await ContactMap.GetAsync(db, Id(2)))!.Age + " via " + ContactMap.Column("Name")
                        + " of " + ContactMap.Table + ", same descriptor: " + ReferenceEquals(ContactMap.Descriptor, ContactOrm.Descriptor));
                    lines.Add("deleted over conn: " + await ContactMap.DeleteAsync(db, conn, Id(2)));
                }
                lines.Add("deleted: " + await ContactMap.DeleteAsync(db, Id(1)) + ", left: " + await ContactMap.Query(db).CountAsync());
                return lines;
            }
        }
        """;

    [Theory(DisplayName = "an externally mapped model round-trips CRUD and a normal query on a real engine")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task External_models_round_trip(string provider)
    {
        await using var engine = await MappingEngine.OpenAsync(provider);

        var run = MappingGenerator.Run(Model);
        var lines = await run.ScenarioAsync(engine.Db);

        Assert.Equal(
            [
                "Ann 30 legacy=True note=not stored", "adults: Ann", "renamed: Anna",
                "bob 9 via full_name of m2_contacts, same descriptor: True", "deleted over conn: 1", "deleted: 1, left: 0",
            ],
            lines);
        Assert.Equal((5, 0), (run.Declarations("ContactMap"), run.Declarations("Contact")));
    }

    [Fact(DisplayName = "the external table holds exactly the mapped columns under their declared names")]
    public async Task The_catalog_holds_the_mapped_columns()
    {
        await using var engine = await MappingEngine.OpenAsync("postgres");
        await MappingGenerator.Run(Model).ScenarioAsync(engine.Db);

        Assert.Equal(["age:YES", "contact_id:NO", "full_name:NO", "legacy_id:NO"], await Catalog.ColumnsAsync(engine, "m2_contacts"));
    }

    [Theory(DisplayName = "a global-namespace marker of an internal keyless model, and a key-only model's marker, round-trip")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task Keyless_and_key_only_markers_round_trip(string provider)
    {
        await using var engine = await MappingEngine.OpenAsync(provider);
        var run = MappingGenerator.WithGlobal("""
            using System.Collections.Generic;
            using System.Linq;
            using System.Threading.Tasks;

            internal class Note { public string Text { get; set; } = ""; }
            public class Tag { public Guid Id { get; set; } }

            [ExternalMapping(typeof(Tag), "m2_tags")] [ExternalColumn(nameof(Tag.Id), "id", Key = true)]
            public static partial class TagMap { }

            public static class Scenario
            {
                public static async Task<IReadOnlyList<string>> RunAsync(OrmContext db)
                {
                    await global::NoteMap.InsertAsync(db, new Note { Text = "a" });
                    await using (var conn = await db.DataSource.OpenConnectionAsync())
                        await global::NoteMap.InsertAsync(db, conn, new Note { Text = "b" });
                    var notes = await global::NoteMap.Query(db).OrderBy(n => n.Text).ToListAsync();
                    await TagMap.InsertAsync(db, new Tag { Id = Guid.Empty });
                    return
                    [
                        "notes: " + string.Join(",", notes.Select(n => n.Text)) + " in " + global::NoteMap.Table,
                        "tag: " + ((await TagMap.GetAsync(db, Guid.Empty)) is not null) + ", deleted " + await TagMap.DeleteAsync(db, Guid.Empty),
                    ];
                }
            }
            """,
            "[ExternalMapping(typeof(Fixture.Note), \"m2_notes\")] [ExternalColumn(nameof(Fixture.Note.Text), \"text\")] public static partial class NoteMap { }");

        Assert.Equal(["notes: a,b in m2_notes", "tag: True, deleted 1"], await run.ScenarioAsync(engine.Db));
    }
}
