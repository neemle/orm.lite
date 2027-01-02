namespace Neemle.OrmLite.Tests.Unit.Gaps.GeneratorIndexToTableName;

// ORML-341 slice 4: what a single-table family keeps of the members its variant declares.
public sealed class FamilyMemberTests
{
    private const string Address = "public class Address { public string City { get; set; } = \"\"; }\n";

    private static string Source(string variant, string root = "") => IndexRun.Usings + Address
        + "[SingleTable(\"vehicle\", \"kind\")] public abstract class Vehicle { public Guid Id { get; set; } "
        + "public string ModelName { get; set; } = \"\"; " + root + "}\n"
        + "[Variant(\"car\")] public sealed class Car : Vehicle { " + variant + " }";

    private const string Embedded = "[Embedded(\"addr\")] public Address Home { get; set; } = new(); ";

    private static string Unsupported(string source, string what) => IndexRun.Error(
        IndexRun.At(source, "class ", "Car"), "ORMLITE055",
        "'Car' is part of a single-table family and " + what + ".");

    private static string Again(string source, string member) => Unsupported(source,
        "declares '" + member + "' again, which its root 'Vehicle' already maps or declares. A variant only adds "
        + "members of its own: remove '" + member + "' from the variant, or give it another name");

    private static string Unmapped(string source, string before, string member, string type) => IndexRun.Error(
        IndexRun.At(source, before, member), "ORMLITE001",
        "Orm.Lite has no column mapping for property 'Car." + member + "' of type '" + type + "'. Use a supported type "
        + "(string, int, long, bool, double, decimal, Guid, DateTime, DateOnly or an enum, each also nullable), type "
        + "the property as Neemle.OrmLite.Jsonb to store it as a jsonb column, or mark it [NotAColumn] to leave it "
        + "out. The generator no longer falls back to a text column, so this property is not emitted.");

    private static string Property(string name, string column, string type, bool nullable, bool key) =>
        "Property (\"" + name + "\", \"" + column + "\", Nodes.ColumnType." + type + ", "
        + (nullable ? "true" : "false") + ", " + (key ? "true" : "false") + ")";

    [Fact]
    public void A_column_of_the_variant_is_nullable_in_the_root_and_required_in_the_variant()
    {
        var run = IndexRun.Generate(Source("public int SeatCount { get; set; }"));

        run.Reports();
        var id = Property("Id", "id", "Uuid", false, true);
        var name = Property("ModelName", "model_name", "Text", false, false);
        IndexRun.InOrder(
            new[]
            {
                id, name, Property("SeatCount", "seat_count", "Int32", true, false),
                id, name, Property("SeatCount", "seat_count", "Int32", false, false),
            }.Select(IndexRun.Flat),
            run.Calls("Property").Select(IndexRun.Flat));
    }

    [Fact]
    public void An_unmapped_member_of_the_variant_keeps_its_report()
    {
        var source = Source("public object TrimLevel { get; set; } = new();", Embedded);

        var run = IndexRun.Generate(source);

        run.Reports(Unmapped(source, "object ", "TrimLevel", "object"));
    }

    [Fact]
    public void An_unmapped_redeclaration_of_a_column_keeps_its_report()
    {
        var source = Source("public new object ModelName { get; set; } = new();", Embedded);

        var run = IndexRun.Generate(source);

        run.Reports(Again(source, "ModelName"), Unmapped(source, "new object ", "ModelName", "object"));
    }

    [Fact]
    public void A_redeclared_embedded_member_is_reported_once()
    {
        var source = Source("public new object Home { get; set; } = new();", Embedded);

        var run = IndexRun.Generate(source);

        run.Reports(Again(source, "Home"));
    }

    [Fact]
    public void A_generated_column_that_is_no_key_keeps_its_report()
    {
        var source = Source("[DatabaseGenerated] public int SerialNumber { get; set; }");

        var run = IndexRun.Generate(source);

        run.Reports(IndexRun.Error(
            IndexRun.At(source, "class ", "Car"), "ORMLITE041",
            "[DatabaseGenerated] on 'Car' is not supported: it must mark the one and only key. The key is written as "
            + "an ordinary key."));
    }

    [Fact]
    public void A_generated_key_of_the_variant_is_reported_by_the_family_alone()
    {
        var source = Source("[Key, DatabaseGenerated] public int SerialNumber { get; set; }");

        var run = IndexRun.Generate(source);

        run.Reports(Unsupported(source,
            "has a key of its own, 'SerialNumber', marked [DatabaseGenerated]. The root's key, and whether the "
            + "database generates it, is that of every row of the family: declare [Key, DatabaseGenerated] on the "
            + "root 'Vehicle', or drop both"));
    }
}
