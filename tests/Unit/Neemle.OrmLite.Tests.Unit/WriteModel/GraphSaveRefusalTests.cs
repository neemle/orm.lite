using Neemle.OrmLite.Generator;

namespace Neemle.OrmLite.Tests.Unit.WriteModel;

/// <summary>
/// ORML-120/121: a graph save writes the key it is given and checks no version, so an entity with a database-generated
/// key or a row version gets no graph binding, and a GraphSave.SaveAsync of it is ORMLITE043 at build time.
/// </summary>
public sealed class GraphSaveRefusalTests
{
    private const string Entities = """
        [Table("tickets")] public class Ticket { [Key, DatabaseGenerated] public long Id { get; set; } public string Title { get; set; } = ""; }
        [Table("docs")] public class Doc { [Key] public Guid Id { get; set; } [Version] public long Version { get; set; } public string Title { get; set; } = ""; }
        [Table("notes")] public class Note { [Key] public long Id { get; set; } public string Title { get; set; } = ""; }
        public abstract class Versioned { [Version] public long Version { get; set; } }
        [Table("revisions")] public class Revision : Versioned { [Key] public Guid Id { get; set; } public string Title { get; set; } = ""; }
        public abstract class Produced { [Key, DatabaseGenerated] public long Id { get; set; } }
        [Table("entries")] public class Entry : Produced { public string Title { get; set; } = ""; }
        """;

    [Fact(DisplayName = "AC-120/121 an entity with a generated key or a row version gets no graph binding; an ordinary one keeps it")]
    public void No_graph_binding_for_the_write_model()
    {
        var result = Generate.Run(Entities);

        // The formatter may break a long line inside a type name, so the text is compared without whitespace.
        var dense = System.Text.RegularExpressions.Regex.Replace(result.Text, @"\s+", "");

        Assert.Empty(result.Diagnostics);
        Assert.DoesNotContain("GraphSaveEntityBinding<global::Fixture.Ticket", dense);
        Assert.DoesNotContain("GraphSaveEntityBinding<global::Fixture.Doc", dense);
        Assert.DoesNotContain("GraphSaveEntityBinding<global::Fixture.Revision", dense);
        Assert.DoesNotContain("GraphSaveEntityBinding<global::Fixture.Entry", dense);
        Assert.Contains("GraphSaveEntityBinding<global::Fixture.Note", dense);
    }

    [Fact(DisplayName = "AC-120/121 an entity with a generated key or a row version gets no orphan binding; an ordinary one keeps it (fresh pass R1-F1)")]
    public void No_orphan_binding_for_the_write_model()
    {
        var dense = System.Text.RegularExpressions.Regex.Replace(Generate.Run(Entities).Text, @"\s+", "");

        Assert.DoesNotContain("OrphanEntityBinding<global::Fixture.Ticket", dense);
        Assert.DoesNotContain("OrphanEntityBinding<global::Fixture.Doc", dense);
        Assert.Contains("OrphanEntityBinding<global::Fixture.Note", dense);
    }

    private static IEnumerable<Microsoft.CodeAnalysis.Diagnostic> Calls(string type) =>
        Generate.Analyze(new GraphSaveWriteModelAnalyzer(), Entities + """
            public static class Calls
            {
                public static System.Threading.Tasks.Task<GraphSaveResult> Save(OrmContext db, GraphSaveRequest<
            """ + type + "> request) => GraphSave.SaveAsync(db, request);\n}");

    [Theory(DisplayName = "AC-120/121 GraphSave.SaveAsync of such an entity is ORMLITE043 naming the property, an inherited one too (QA round 3, F23)")]
    [InlineData("Ticket", "'Id' is [DatabaseGenerated]")]
    [InlineData("Doc", "'Version' is [Version]")]
    [InlineData("Revision", "'Version' is [Version]")]
    [InlineData("Entry", "'Id' is [DatabaseGenerated]")]
    public void A_graph_save_of_the_write_model_is_refused(string type, string reason)
    {
        var error = Assert.Single(Calls(type));

        Assert.Equal("ORMLITE043", error.Id);
        Assert.Equal(Microsoft.CodeAnalysis.DiagnosticSeverity.Error, error.Severity);
        Assert.Contains(reason, error.GetMessage());
    }

    [Fact(DisplayName = "AC-120/121 a graph save of an ordinary entity, a generic one and other SaveAsync calls are left alone")]
    public void Other_calls_are_left_alone()
    {
        Assert.Empty(Calls("Note"));
        Assert.Empty(Generate.Analyze(new GraphSaveWriteModelAnalyzer(), Entities + """
            public static class Calls
            {
                public static System.Threading.Tasks.Task<GraphSaveResult> Save<T>(OrmContext db, GraphSaveRequest<T> request)
                    where T : class => GraphSave.SaveAsync(db, request);
                public static System.Threading.Tasks.Task SaveAsync<T>(T value) => System.Threading.Tasks.Task.CompletedTask;
                public static System.Threading.Tasks.Task Other(Ticket t) => SaveAsync(t);
                public static string Name(Ticket t) => t.ToString()!;
            }
            """));
    }
}
