using Microsoft.CodeAnalysis;

namespace Neemle.OrmLite.Tests.Unit.Gaps.GeneratorAccessToIdentifiers;

// ORMLITE034: the names of a table, a view, a column, an index, a join table and a constraint, against the one
// provider of three that states a limit. The key columns of a join table are not covered here.
public sealed class IdentifierLimitNameTests
{
    private const string Constraint = "fk_entry_owner_limit";

    private const string Source = Slice.Usings + """
        [Table("owners")] public class Owner { public System.Guid Id { get; set; } }
        [Table("entries")]
        public class Entry
        {
            public System.Guid Id { get; set; }
            public System.Guid OwnerId { get; set; }
            [ForeignKey("fk_entry_owner_limit", ReferentialAction.Cascade)]
            public Owner Owner { get; set; } = null!;
        }
        """;

    private const string Long = Slice.Usings + """
        [Table("owners")] public class Owner { public System.Guid Id { get; set; } }
        [View("a_view_name_past_limit_ü")] public class Glance
        {
            public System.Guid Id { get; set; }
            [Column("a_column_name_past_limit")] public int Total { get; set; }
        }
        [Table("a_table_name_past_limit")]
        [Index("Code", Name = "an_index_name_past_limit")]
        public class Entry
        {
            public System.Guid Id { get; set; }
            public string Code { get; set; } = "";
            public System.Guid OwnerId { get; set; }
            [ForeignKey("fk_a_constraint_name_past_limit", ReferentialAction.Cascade)]
            public Owner Owner { get; set; } = null!;
            [ManyToMany("a_join_table_past_the_limit", "entry_id", "owner_id")]
            public System.Collections.Generic.List<Owner> Owners { get; set; } = new();
        }
        """;

    [Fact(DisplayName = "a table, view, column, index, join table or constraint name past the limit is reported with its "
        + "bytes, and a long constraint name withholds the schema")]
    public void Every_long_name_is_reported()
    {
        var run = Generate(Long);

        var glance = Slice.At(Long, "class ", "Glance");
        var entry = Slice.At(Long, "class ", "Entry");
        Slice.Same(
            [
                NoManifest,
                TooLong(glance, "Glance", "view", "a_view_name_past_limit_ü", 25),
                TooLong(glance, "Glance", "column", "a_column_name_past_limit", 24),
                TooLong(entry, "Entry", "table", "a_table_name_past_limit", 23),
                TooLong(
                    Slice.At(Long, "[", "Index(\"Code\", Name = \"an_index_name_past_limit\")"), "Entry", "index",
                    "an_index_name_past_limit", 24),
                TooLong(entry, "Entry", "join table", "a_join_table_past_the_limit", 27),
                TooLong(
                    Slice.At(Long, "[", "ForeignKey(\"fk_a_constraint_name_past_limit\", ReferentialAction.Cascade)"),
                    "Entry", "constraint", "fk_a_constraint_name_past_limit", 31),
            ],
            run.Diagnostics);
        Slice.InOrder([], run.Calls("ForeignKey"));
        Assert.False(run.Declares("FixtureSchema"));
    }

    [Fact(DisplayName = "a constraint name of exactly the limit fits, and the schema keeps it")]
    public void A_name_of_the_limit_fits()
    {
        var run = Generate(Source);

        Slice.Same([NoManifest], run.Diagnostics);
        Slice.InOrder(
            [ForeignKeyFixture.Key("EntryOrm", Constraint, "owner_id", "owners", "Cascade")], run.Calls("ForeignKey"));
        Assert.True(run.Declares("FixtureSchema"));
    }

    private static string NoManifest => Slice.Line(
        Slice.Nowhere, "ORMLITE019", DiagnosticSeverity.Warning,
        "Provider 'ghost' is named in OrmLiteProviders but no ormlite.capabilities.ghost.txt file was supplied as an "
        + "additional file, so no declaration is checked against it");

    private static Outcome Generate(string source) => Slice.Generate(
        Slice.Compilation(source),
        [
            Slice.Manifest("open"),
            Slice.Text("ormlite.capabilities.tight.txt", Slice.Levels() + "MaxIdentifierBytes=20\n"),
        ],
        [("OrmLiteProviders", "ghost;open;tight")]);

    private static string TooLong(string at, string entity, string kind, string name, int bytes) => Slice.Error(
        at, "ORMLITE034",
        "'" + entity + "': the " + kind + " name '" + name + "' is " + bytes + " bytes in UTF-8 and provider 'tight' "
        + "keeps at most 20; it would be cut there and could end up the same as another name. Give it a shorter name.");
}
