using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Neemle.OrmLite.Tests.Unit.Gaps.GeneratorAccessToIdentifiers;

public sealed class GraphBindingTests
{
    [Fact(DisplayName = "a collection binding reads its inverse key as the key's type, whether it is nullable or not")]
    public void The_inverse_key_is_read_by_its_kind()
    {
        var run = Slice.Generate(Slice.Usings + """
            [Table("regions")] public class Region
            {
                public string Id { get; set; } = "";
                [Reference("RegionCode")] public System.Collections.Generic.List<Shop> Shops { get; set; } = new();
                [Reference("HomeCode")] public System.Collections.Generic.List<Depot> Depots { get; set; } = new();
            }
            [Table("shops")] public class Shop { public System.Guid Id { get; set; } public string? RegionCode { get; set; } }
            [Table("depots")] public class Depot { public System.Guid Id { get; set; } public string HomeCode { get; set; } = ""; }
            [Table("floors")] public class Floor
            {
                public int Id { get; set; }
                public System.Collections.Generic.List<Room> Rooms { get; set; } = new();
            }
            [Table("rooms")] public class Room { public System.Guid Id { get; set; } public int? FloorId { get; set; } }
            """);

        Slice.Same([], run.Diagnostics);
        Slice.InOrder(
            [
                Binding("Region", "Shop", "string", "Shops", "region_code",
                    "e.RegionCode != null, e.RegionCode switch { null => \"\", var key => key }"),
                Binding("Region", "Depot", "string", "Depots", "home_code", "true, e.HomeCode"),
            ],
            Collections(run, "RegionOrm"));
        Slice.InOrder(
            [
                Binding("Floor", "Room", "int", "Rooms", "floor_id",
                    "e.FloorId != null, e.FloorId.GetValueOrDefault()"),
            ],
            Collections(run, "FloorOrm"));
    }

    [Fact(DisplayName = "a reference binding is present only with a foreign key, read as the key's type")]
    public void The_foreign_key_is_read_by_its_kind()
    {
        var run = Slice.Generate(Slice.Usings + """
            [Table("areas")] public class Area { public string Id { get; set; } = ""; }
            [Table("zones")] public class Zone { public int Id { get; set; } }
            [Table("stalls")] public class Stall
            {
                public System.Guid Id { get; set; }
                public string? AreaId { get; set; }
                public int? ZoneId { get; set; }
                public string HomeCode { get; set; } = "";
                public Area? Area { get; set; }
                public Zone? Zone { get; set; }
                [Reference("HomeCode")] public Area Home { get; set; } = null!;
            }
            """);

        Slice.Same([], run.Diagnostics);
        Slice.InOrder(
            [
                Reference("Stall", "Area", "string", "Area", "area_id",
                    "e.AreaId != null, e.AreaId switch { null => \"\", var key => key }"),
                Reference("Stall", "Zone", "int", "Zone", "zone_id",
                    "e.ZoneId != null, e.ZoneId.GetValueOrDefault()"),
                Reference("Stall", "Area", "string", "Home", "home_code", "true, e.HomeCode"),
            ],
            Bindings(run, "StallOrm", "GraphReferenceBinding"));
    }

    [Fact(DisplayName = "a soft-delete entity with a tenant, a label, owners or listed columns gets no save binding")]
    public void Scoped_soft_delete_entities_get_no_save_binding()
    {
        var run = Slice.Generate(Slice.Usings + """
            [Table("plain_rows")] public class Plain { public System.Guid Id { get; set; } public string Title { get; set; } = ""; }
            [Table("tenant_rows")] [SoftDelete]
            public class Tenanted
            {
                public System.Guid Id { get; set; }
                public System.Guid TenantId { get; set; }
                public System.DateTime? DeletedAt { get; set; }
            }
            [Table("labelled_rows")] [SoftDelete(Tenant = SoftDeleteAttribute.Platform, Label = "Title")]
            public class Labelled
            {
                public System.Guid Id { get; set; }
                public string Title { get; set; } = "";
                public System.DateTime? DeletedAt { get; set; }
            }
            [Table("owned_rows")] [SoftDelete(Tenant = SoftDeleteAttribute.Platform, Owners = new[] { "OwnerId" })]
            public class Possessed
            {
                public System.Guid Id { get; set; }
                public System.Guid OwnerId { get; set; }
                public System.DateTime? DeletedAt { get; set; }
            }
            [Table("pinned_rows")] [SoftDelete(Tenant = SoftDeleteAttribute.Platform, Pinned = new[] { "Title" })]
            public class Pinning
            {
                public System.Guid Id { get; set; }
                public string Title { get; set; } = "";
                public System.DateTime? DeletedAt { get; set; }
            }
            [Table("status_rows")] [SoftDelete(Tenant = SoftDeleteAttribute.Platform, StatusColumns = new[] { "Title" })]
            public class Stateful
            {
                public System.Guid Id { get; set; }
                public string Title { get; set; } = "";
                public System.DateTime? DeletedAt { get; set; }
            }
            [Table("noted_rows")] [SoftDelete(Tenant = SoftDeleteAttribute.Platform, Unversioned = new[] { "Title" })]
            public class Unkept
            {
                public System.Guid Id { get; set; }
                public string Title { get; set; } = "";
                public System.DateTime? DeletedAt { get; set; }
            }
            """);

        Slice.Same([], run.Diagnostics);
        Slice.Same(["PlainOrm"], run.ClassesWith("RegisterSave"));
    }

    [Fact(DisplayName = "the property a positional record declares is a safe one, and a computed accessor is not")]
    public void A_positional_record_property_is_safe_to_save()
    {
        var run = Slice.Generate(Slice.Usings + """
            [Table("notes")] public record Note(string Title)
            {
                public Note() : this("") { }
                public System.Guid Id { get; set; }
            }
            [Table("memos")] public record Memo(string Title)
            {
                private string _title = Title;
                public string Title { get => _title; init => _title = value; }
                public Memo() : this("") { }
                public System.Guid Id { get; set; }
            }
            """);

        Slice.Same([], run.Diagnostics);
        Slice.Same(["NoteOrm"], run.ClassesWith("RegisterSave"));
    }

    [Fact(DisplayName = "a computed one-to-one navigation is refused on both sides and gets no loader")]
    public void A_computed_one_to_one_is_refused()
    {
        const string source = Slice.Usings + """
            [Table("people")] public class Person
            {
                public System.Guid Id { get; set; }
                [InverseOneToOne("Person")] public Passport? Passport { get; set; }
            }
            [Table("passports")] public class Passport
            {
                public System.Guid Id { get; set; }
                public System.Guid PersonId { get; set; }
                [OneToOne("PersonId", "Passport")]
                [ForeignKey("fk_passport_person", ReferentialAction.Cascade)]
                [OneToOneUnique("uq_passport_person")]
                public Person? Person => null;
            }
            """;

        var run = Slice.Generate(source);

        Slice.Same(
            [
                Slice.Error(
                    Slice.At(source, "Person? ", "Person"), "ORMLITE036",
                    "One-to-one navigation 'Passport.Person': InvalidNullability. The generated schema baseline is "
                    + "withheld."),
                Slice.Error(
                    Slice.At(source, "Passport? ", "Passport"), "ORMLITE036",
                    "One-to-one navigation 'Person.Passport': InvalidInverse. The generated schema baseline is "
                    + "withheld."),
            ],
            run.Diagnostics);
        Slice.InOrder([], run.ClassesWith("LoadPersonAsync"));
        Slice.InOrder([], run.ClassesWith("LoadPassportAsync"));
        Assert.False(run.Declares("FixtureSchema"));
    }

    private static string Binding(
        string source, string target, string key, string navigation, string column, string read) => Slice.Flat(
        "new global::Neemle.OrmLite.GraphCollectionBinding<global::Fixture." + source + ", global::Fixture." + target
        + ", " + key + ">(\"" + navigation + "\", \"" + column + "\", e => e.Id, e => new global::Neemle.OrmLite.GraphKey<"
        + key + ">(" + read + "), (e, value) => e." + navigation + " = value)");

    private static string Reference(
        string source, string target, string key, string navigation, string column, string read) => Slice.Flat(
        "new global::Neemle.OrmLite.GraphReferenceBinding<global::Fixture." + source + ", global::Fixture." + target
        + ", " + key + ">(\"" + navigation + "\", \"" + column + "\", e => new global::Neemle.OrmLite.GraphKey<"
        + key + ">(" + read + "), (e, value) => e." + navigation + " = value)");

    private static IEnumerable<string> Collections(Outcome run, string type) =>
        Bindings(run, type, "GraphCollectionBinding");

    private static IEnumerable<string> Bindings(Outcome run, string type, string binding) => run.Methods(type)
        .Single(m => m.Identifier.Text == "RegisterGraph")
        .DescendantNodes().OfType<ObjectCreationExpressionSyntax>()
        .Where(c => c.Type.DescendantNodesAndSelf().OfType<GenericNameSyntax>().First().Identifier.Text == binding)
        .Select(c => Slice.Flat(c));
}
