using Microsoft.CodeAnalysis;

namespace Neemle.OrmLite.Tests.Unit.Gaps.GeneratorIndexToTableName;

// ORML-341 slice 4: where the reports about an entity type are placed, whether it is attributed or mapped from outside.
public sealed class ShapeReportTests
{
    internal static string SeveralKeys(string type, string count, string keys) =>
        "'" + type + "' declares " + count + " key properties (" + keys + "). Orm.Lite supports one key per entity: a "
        + "get, update or delete by key on several keys would act on every row that shares the first, so none is "
        + "generated for '" + type + "'. Keep one [Key] (a property named Id is a key even without [Key]: remove the "
        + "other [Key], or rename the Id property and keep its column with [Column]), declare no key to insert and "
        + "query only, address rows by their columns through Query().Where(...), or make the keys one composite key by "
        + "numbering every part with [Key(Order = n)] from 1.";

    private static string Duplicate(string source, string before, string spanned, string type, string table,
        string names) => IndexRun.Error(
        IndexRun.At(source, before, spanned), "ORMLITE027",
        "Table '" + table + "' is mapped with Managed = true by " + names + ", so the generated baseline would create "
        + "it more than once. Keep one of them Managed and declare the others with Managed = false, or give each its "
        + "own table name. Reported for '" + type + "'.");

    private static string External(string declarations) =>
        "using Neemle.OrmLite;\nusing System;\nnamespace Fixture;\n" + declarations;

    private static string Marker(string marker, string model, string table, params string[] keys) =>
        "[ExternalMapping(typeof(" + model + "), \"" + table + "\")] "
        + string.Concat(keys.Select(k => "[ExternalColumn(\"" + k + "\", \"" + k.ToLowerInvariant() + "\", Key = true)] "))
        + "public static partial class " + marker + ";\n";

    [Fact]
    public void Two_managed_tables_of_one_name_are_reported_on_both()
    {
        var source = IndexRun.Usings + "[Table(\"note\")] public class Note { public Guid Id { get; set; } }\n"
            + "[Table(\"note\")] public class Memo { public Guid Id { get; set; } }";

        var run = IndexRun.Generate(source);

        run.Reports(
            Duplicate(source, "class ", "Note", "Note", "note", "'Fixture.Memo', 'Fixture.Note'"),
            Duplicate(source, "class ", "Memo", "Memo", "note", "'Fixture.Memo', 'Fixture.Note'"));
    }

    [Theory]
    [InlineData("[Table(\"note\", Managed = false)] public class Memo")]
    [InlineData("[View(\"note\")] public class Memo")]
    [InlineData("[Table(\"memo\")] public class Memo")]
    public void A_table_one_managed_entity_creates_is_accepted(string second)
    {
        var run = IndexRun.Generate(IndexRun.Usings
            + "[Table(\"note\")] public class Note { public Guid Id { get; set; } }\n"
            + second + " { public Guid Id { get; set; } }");

        run.Reports();
    }

    [Fact]
    public void Two_mapped_models_of_one_table_are_reported_at_their_markers()
    {
        var source = External("public class Note { public Guid Id { get; set; } }\n"
            + "public class Memo { public Guid Id { get; set; } }\n"
            + Marker("NoteMap", "Note", "note", "Id") + Marker("MemoMap", "Memo", "note", "Id"));

        var run = IndexRun.Generate(source);

        run.Reports(
            Duplicate(source, "partial class ", "NoteMap", "Note", "note", "'Fixture.Memo', 'Fixture.Note'"),
            Duplicate(source, "partial class ", "MemoMap", "Memo", "note", "'Fixture.Memo', 'Fixture.Note'"));
    }

    [Fact]
    public void Two_keys_of_an_attributed_entity_are_reported_at_the_class()
    {
        var source = IndexRun.Usings
            + "[Table(\"note\")] public class Note { [Key] public Guid Id { get; set; } [Key] public Guid Code { get; set; } }";

        var run = IndexRun.Generate(source);

        run.Reports(IndexRun.Error(
            IndexRun.At(source, "class ", "Note"), "ORMLITE022", SeveralKeys("Note", "2", "Id, Code")));
    }

    [Fact]
    public void Two_keys_of_a_mapped_model_are_reported_at_its_marker()
    {
        var source = External("public class Note { public Guid Id { get; set; } public Guid Code { get; set; } }\n"
            + Marker("NoteMap", "Note", "note", "Id", "Code"));

        var run = IndexRun.Generate(source);

        run.Reports(IndexRun.Error(
            IndexRun.At(source, "partial class ", "NoteMap"), "ORMLITE022", SeveralKeys("Note", "2", "Id, Code")));
    }

    [Fact]
    public void A_mapped_abstract_model_is_reported_at_its_marker()
    {
        var source = External("public abstract class Note { public Guid Id { get; set; } }\n"
            + Marker("NoteMap", "Note", "note", "Id"));

        var run = IndexRun.Generate(source);

        run.Reports(IndexRun.Error(
            IndexRun.At(source, "partial class ", "NoteMap"), "ORMLITE024",
            "Entity 'Note' cannot be built by the generated code: it is abstract, so no row can be turned into an "
            + "instance and its Map throws NotSupportedException. Make the class concrete"));
    }

    [Fact]
    public void A_mapped_navigation_to_a_keyless_entity_is_reported_at_the_marker()
    {
        var source = External("[Table(\"team\")] public class Team { public string Name { get; set; } = \"\"; }\n"
            + "public class Note { public Guid Id { get; set; } public Guid TeamId { get; set; } "
            + "public Team? Team { get; set; } }\n"
            + "[ExternalMapping(typeof(Note), \"note\")] [ExternalColumn(\"Id\", \"id\", Key = true)] "
            + "[ExternalColumn(\"TeamId\", \"team_id\")] [ExternalColumn(\"Team\", \"team\")] "
            + "public static partial class NoteMap;\n");

        var run = IndexRun.Generate(source);

        run.Reports(IndexRun.Error(
            IndexRun.At(source, "partial class ", "NoteMap"), "ORMLITE026",
            "Navigation 'Note.Team' cannot be loaded: 'Team' has no key property, so there is no get by key to load it "
            + "with. No LoadTeamAsync is generated for it."));
    }

    private static MetadataReference Library(string source)
    {
        var compilation = IndexRun.Compilation(
            "using Neemle.OrmLite; using System; namespace Shelf; " + source, assembly: "Shelf");
        using var image = new MemoryStream();
        var emitted = compilation.Emit(image);
        Assert.True(emitted.Success, string.Join("\n", emitted.Diagnostics));
        return MetadataReference.CreateFromImage(image.ToArray());
    }

    private static string Unmapped(string where) => IndexRun.Error(where, "ORMLITE001",
        "Orm.Lite has no column mapping for property 'Note.Payload' of type 'object'. Use a supported type (string, "
        + "int, long, bool, double, decimal, Guid, DateTime, DateOnly or an enum, each also nullable), type the "
        + "property as Neemle.OrmLite.Jsonb to store it as a jsonb column, or mark it [NotAColumn] to leave it out. "
        + "The generator no longer falls back to a text column, so this property is not emitted.");

    [Fact]
    public void A_member_of_a_referenced_class_is_reported_at_the_entity()
    {
        var library = Library("public class Stamped { public Guid Id { get; set; } "
            + "public object Payload { get; set; } = new(); }");
        const string source = "using Neemle.OrmLite;\nnamespace Fixture;\n"
            + "[Table(\"note\")] public class Note : Shelf.Stamped { }";

        var run = IndexRun.Generate(IndexRun.Compilation(source, [library]));

        run.Reports(Unmapped(IndexRun.At(source, "class ", "Note")));
    }

    [Fact]
    public void A_member_written_in_the_entity_is_reported_at_the_member()
    {
        var source = IndexRun.Usings
            + "[Table(\"note\")] public class Note { public Guid Id { get; set; } public object Payload { get; set; } = new(); }";

        var run = IndexRun.Generate(source);

        run.Reports(Unmapped(IndexRun.At(source, "object ", "Payload")));
    }
}
