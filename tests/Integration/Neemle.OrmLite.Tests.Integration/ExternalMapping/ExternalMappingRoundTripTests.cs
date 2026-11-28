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
                await ContactOrm.InsertAsync(db, new Contact { ContactId = Id(1), Id = Id(7), Name = "Ann", Age = 30, Note = "x" });
                await ContactOrm.InsertAsync(db, new Contact { ContactId = Id(2), Name = "Bob" });
                var ann = (await ContactOrm.GetAsync(db, Id(1)))!;
                lines.Add(ann.Name + " " + ann.Age + " legacy=" + (ann.Id == Id(7)) + " note=" + ann.Note);
                var adults = await ContactOrm.Query(db).Where(c => c.Age >= 18).OrderBy(c => c.Name).ToListAsync();
                lines.Add("adults: " + string.Join(",", adults.Select(c => c.Name)));
                ann.Name = "Anna";
                await ContactOrm.UpdateAsync(db, ann);
                lines.Add("renamed: " + (await ContactOrm.GetAsync(db, Id(1)))!.Name);
                lines.Add("deleted: " + await ContactOrm.DeleteAsync(db, Id(2)) + ", left: " + await ContactOrm.Query(db).CountAsync());
                return lines;
            }
        }
        """;

    [Theory(DisplayName = "an externally mapped model round-trips CRUD and a normal query on a real engine")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task External_models_round_trip(string provider)
    {
        await using var engine = await Engine.OpenAsync(provider);

        var run = MappingGenerator.Run(Model);
        var lines = await run.ScenarioAsync(engine.Db);

        Assert.Equal(["Ann 30 legacy=True note=not stored", "adults: Ann", "renamed: Anna", "deleted: 1, left: 1"], lines);
        Assert.Equal((5, 0), (run.Declarations("ContactMap"), run.Declarations("Contact")));
    }

    [Fact(DisplayName = "the external table holds exactly the mapped columns under their declared names")]
    public async Task The_catalog_holds_the_mapped_columns()
    {
        await using var engine = await Engine.OpenAsync("postgres");
        await MappingGenerator.Run(Model).ScenarioAsync(engine.Db);

        Assert.Equal(["age:YES", "contact_id:NO", "full_name:NO", "legacy_id:NO"], await Catalog.ColumnsAsync(engine, "m2_contacts"));
    }

    [Theory(DisplayName = "a model in another assembly that the mapping's assembly cannot reach stops the build")]
    [InlineData("public class M { public Guid Id { get; protected internal set; } }", "ORMLITE023")]
    [InlineData("public class M { protected internal M() { } public Guid Id { get; set; } }", "ORMLITE053")]
    [InlineData("public class M { internal M() { } public Guid Id { get; set; } }", "ORMLITE024")]
    [InlineData("public class M { public M(int a) { } public Guid Id { get; set; } }", "ORMLITE024")]
    public void Unreachable_referenced_models_stop_the_build(string library, string id)
    {
        var run = MappingGenerator.Run(
            "[ExternalMapping(typeof(Library.M), \"m\")] [ExternalColumn(nameof(Library.M.Id), \"id\", Key = true)] public static partial class MMap { }",
            library);

        Assert.Contains(id, run.Ids);
    }

    [Theory(DisplayName = "a mapping the generated code cannot honour stops the build with ORMLITE053 before any database")]
    [InlineData("public class M { public Guid Id { get; set; } } [ExternalMapping(typeof(M), \"m\")] [ExternalColumn(\"Missing\", \"x\")] [ExternalColumn(nameof(M.Id), \"a\")] [ExternalColumn(nameof(M.Id), \"b\")] public static partial class MMap { }")]
    [InlineData("public static class Outer { private class M { public Guid Id { get; set; } } [ExternalMapping(typeof(M), \"m\")] public static partial class MMap { } }")]
    [InlineData("[ExternalMapping(typeof(int[]), \"m\")] public static partial class MMap { }")]
    [InlineData("public class M { public Guid Id { get; set; } } [ExternalMapping(typeof(M), null!)] [ExternalColumn(null!, null!)] public static partial class MMap { }")]
    [InlineData("public class M { public Guid Id { get; set; } } [ExternalMapping(typeof(M), \"a\")] public static partial class A { } [ExternalMapping(typeof(M), \"b\")] public static partial class B { }")]
    [InlineData("[Table(\"m\")] public class M { public Guid Id { get; set; } } [ExternalMapping(typeof(M), \"x\")] public static partial class MMap { }")]
    public void Unusable_mappings_stop_the_build(string source)
    {
        Assert.Contains("ORMLITE053", MappingGenerator.Run(source).Ids);
    }
}
