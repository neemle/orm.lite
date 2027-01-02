namespace Neemle.OrmLite.Tests.Unit.Gaps.GeneratorIndexToTableName;

// ORML-341 slice 4: the column name and the column lists of a [SoftDelete] declaration.
public sealed class SoftDeleteListTests
{
    private const string Platform = "Tenant = SoftDeleteAttribute.Platform";

    private static string Declared(string list) => "SoftDelete(" + Platform + list + ")";

    private static string Source(string attribute) => IndexRun.Usings + "[" + attribute + "] "
        + "[Table(\"note\")] public class Note { public Guid Id { get; set; } public DateTime? DeletedAt { get; set; } "
        + "public DateTime? RemovedAt { get; set; } public string NoteTitle { get; set; } = \"\"; "
        + "public string OwnerName { get; set; } = \"\"; }";

    private static void Describes(IndexOutcome run, params string[] calls) => IndexRun.InOrder(
        calls.Select(IndexRun.Flat),
        run.Calls("SoftDelete", "Unversioned", "Owners", "Pinned", "StatusColumns").Select(IndexRun.Flat));

    private const string Deleted = "SoftDelete (\"DeletedAt\", \"deleted_at\", \"note\")";

    private const string Both = "new[] { \"NoteTitle\", \"OwnerName\", \"NoteTitle\" }";

    [Theory]
    [InlineData("Owners")]
    [InlineData("Pinned")]
    [InlineData("StatusColumns")]
    public void A_column_named_twice_is_listed_once_at_its_first_place(string list)
    {
        var run = IndexRun.Generate(Source(Declared(", " + list + " = " + Both)));

        run.Reports();
        Describes(run, Deleted, list + " (\"note_title\", \"owner_name\")");
    }

    [Fact]
    public void Unversioned_columns_are_listed_in_the_written_order()
    {
        var run = IndexRun.Generate(
            Source(Declared(", Unversioned = new[] { \"OwnerName\", \"NoteTitle\" }")));

        run.Reports();
        Describes(run, Deleted, "Unversioned (\"owner_name\", \"note_title\")");
    }

    [Theory]
    [InlineData("")]
    [InlineData(", Owners = new string[0]")]
    public void A_declaration_without_a_listed_column_writes_no_list(string list)
    {
        var run = IndexRun.Generate(Source(Declared(list)));

        run.Reports();
        Describes(run, Deleted);
    }

    private static string Unknown(string list, string name) => list switch
    {
        "Unversioned" => "ORMLITE009 | [SoftDelete] on 'Note' lists '" + name + "' in Unversioned, which is not a mapped "
            + "property of the entity. A misspelled name would leave the column in the history rows.",
        "Owners" => "ORMLITE010 | [SoftDelete] on 'Note' names '" + name + "' in Owners, which is not a mapped "
            + "property of the entity",
        _ => "ORMLITE012 | [SoftDelete] on 'Note' names '" + name + "' in " + list + ", which is not a mapped property "
            + "of the entity",
    };

    [Theory]
    [InlineData("Unversioned", "\"MissingColumn\"", "MissingColumn")]
    [InlineData("Owners", "\"MissingColumn\"", "MissingColumn")]
    [InlineData("Pinned", "\"MissingColumn\"", "MissingColumn")]
    [InlineData("StatusColumns", "\"MissingColumn\"", "MissingColumn")]
    [InlineData("Unversioned", "null!", "")]
    [InlineData("Owners", "null!", "")]
    [InlineData("Pinned", "null!", "")]
    [InlineData("StatusColumns", "null!", "")]
    public void A_name_that_is_no_column_is_reported(string list, string element, string name)
    {
        var attribute = Declared(", " + list + " = new string[] { " + element + " }");
        var source = Source(attribute);

        var run = IndexRun.Generate(source);

        var report = Unknown(list, name).Split(" | ");
        run.Reports(IndexRun.Error(IndexRun.At(source, "[", attribute), report[0], report[1]));
        Describes(run, Deleted);
    }

    [Fact]
    public void A_null_column_name_takes_DeletedAt()
    {
        var run = IndexRun.Generate(Source("SoftDelete(null!, " + Platform + ")"));

        run.Reports();
        Describes(run, Deleted);
    }

    [Fact]
    public void A_declaration_with_unbindable_arguments_takes_DeletedAt()
    {
        var run = IndexRun.Generate(
            Source("SoftDelete(\"first\", \"second\")").Replace("{ public Guid Id", "{ public Guid TenantId "
                + "{ get; set; } public Guid Id"),
            "CS1729");

        run.Reports();
        Describes(run, Deleted);
    }

    [Fact]
    public void A_named_column_replaces_DeletedAt()
    {
        var run = IndexRun.Generate(Source("SoftDelete(\"RemovedAt\", " + Platform + ")"));

        run.Reports();
        Describes(run, "SoftDelete (\"RemovedAt\", \"removed_at\", \"note\")");
    }
}
