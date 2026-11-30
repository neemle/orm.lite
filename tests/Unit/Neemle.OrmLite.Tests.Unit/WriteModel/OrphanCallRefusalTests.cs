using Neemle.OrmLite.Generator;

namespace Neemle.OrmLite.Tests.Unit.WriteModel;

/// <summary>
/// ORML-120/121, fresh §803 pass 2 R2-F2 (ORML-249): an orphan-collection replacement writes the keys it is given and
/// checks no version, so an OrphanCollections.BeginAsync call whose parent or child has a database-generated key or a
/// row version is ORMLITE043 at build time, as a GraphSave.SaveAsync of such an entity is.
/// </summary>
public sealed class OrphanCallRefusalTests
{
    private const string Entities = """
        [Table("tickets")] public class Ticket { [Key, DatabaseGenerated] public long Id { get; set; } public string Title { get; set; } = ""; }
        [Table("docs")] public class Doc { [Key] public long Id { get; set; } [Version] public long Version { get; set; } public string Title { get; set; } = ""; }
        [Table("notes")] public class Note { [Key] public long Id { get; set; } public string Title { get; set; } = ""; }
        public abstract class Versioned { [Version] public long Version { get; set; } }
        [Table("revisions")] public class Revision : Versioned { [Key] public long Id { get; set; } public string Title { get; set; } = ""; }
        """;

    private static IEnumerable<Microsoft.CodeAnalysis.Diagnostic> Begin(string parent, string child) =>
        Generate.Analyze(new GraphSaveWriteModelAnalyzer(), Entities + """
            public static class Calls
            {
                public static System.Threading.Tasks.Task<OrphanReplacement<
            """ + child + ", long>> Begin(OrmContext db, OwnedCollection<" + parent + ", " + child
            + ", long, long> relation, OrphanOptions options) => OrphanCollections.BeginAsync(db, relation, 1L, options);\n}");

    [Theory(DisplayName = "AC-120/121 OrphanCollections.BeginAsync with a generated-key or versioned parent or child is ORMLITE043 naming the property (R2-F2)")]
    [InlineData("Note", "Ticket", "'Ticket'", "'Id' is [DatabaseGenerated]")]
    [InlineData("Note", "Doc", "'Doc'", "'Version' is [Version]")]
    [InlineData("Note", "Revision", "'Revision'", "'Version' is [Version]")]
    [InlineData("Doc", "Note", "'Doc'", "'Version' is [Version]")]
    [InlineData("Ticket", "Doc", "'Ticket'", "'Id' is [DatabaseGenerated]")]
    public void An_orphan_replacement_of_the_write_model_is_refused(string parent, string child, string entity, string reason)
    {
        var error = Assert.Single(Begin(parent, child));

        Assert.Equal("ORMLITE043", error.Id);
        Assert.Equal(Microsoft.CodeAnalysis.DiagnosticSeverity.Error, error.Severity);
        Assert.Contains("OrphanCollections.BeginAsync", error.GetMessage());
        Assert.Contains(entity, error.GetMessage());
        Assert.Contains(reason, error.GetMessage());
    }

    [Fact(DisplayName = "AC-120/121 an orphan replacement of ordinary entities, a generic one and the Relation lookup are left alone")]
    public void Other_orphan_calls_are_left_alone()
    {
        Assert.Empty(Begin("Note", "Note"));
        Assert.Empty(Generate.Analyze(new GraphSaveWriteModelAnalyzer(), Entities + """
            public static class Calls
            {
                public static System.Threading.Tasks.Task<OrphanReplacement<C, long>> Begin<P, C>(
                    OrmContext db, OwnedCollection<P, C, long, long> relation, OrphanOptions options)
                    where P : class where C : class => OrphanCollections.BeginAsync(db, relation, 1L, options);
                public static OwnedCollection<Note, Doc, long, long> Lookup() =>
                    OrphanCollections.Relation<Note, Doc, long, long>("Docs");
            }
            """));
    }
}
