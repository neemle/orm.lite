namespace Neemle.OrmLite.Tests.Integration.ConsumerBuild;

// ORML-352 (AC-1, AC-2): the graph-save analyzer of the packed generator (GraphSaveWriteModelAnalyzer, ORMLITE043) runs in
// the compiler of a real consumer build. A GraphSave.SaveAsync or an OrphanCollections.BeginAsync of an entity with a
// database-generated key or a row version, declared or inherited, is a build error at the call, and every other call
// shape (an ordinary entity, a generic call, a method of the same name on another type) is left alone. The entities'
// [Version] and [DatabaseGenerated] marks also pass through the entity scan of the same build, which is what both sides
// of its mark tests need. The Unit tier asserts the same refusals as Diagnostic objects of an in-memory analyzer run;
// this tier measures the shipped analyzer in the consumer's compile.
public sealed class GraphSaveWriteModelBuildTests
{
    private const string Id = "ORMLITE043";

    private const string Source = """
        [Table("tickets")] public class Ticket { [Key, DatabaseGenerated] public long Id { get; set; } public string Title { get; set; } = ""; }

        [Table("docs")] public class Doc { [Key] public long Id { get; set; } [Version] public long Version { get; set; } public string Title { get; set; } = ""; }

        [Table("notes")] public class Note { [Key] public long Id { get; set; } public string Title { get; set; } = ""; }

        public abstract class Versioned { [Version] public long Version { get; set; } }

        [Table("revisions")] public class Revision : Versioned { [Key] public long Id { get; set; } public string Title { get; set; } = ""; }

        public abstract class Produced { [Key, DatabaseGenerated] public long Id { get; set; } }

        [Table("entries")] public class Entry : Produced { public string Title { get; set; } = ""; }

        public static class Calls
        {
            public static Task<GraphSaveResult> SaveTicket(OrmContext db, GraphSaveRequest<Ticket> request) => /*@*/GraphSave.SaveAsync(db, request);

            public static Task<GraphSaveResult> SaveDoc(OrmContext db, GraphSaveRequest<Doc> request) => /*@*/GraphSave.SaveAsync(db, request);

            public static Task<GraphSaveResult> SaveRevision(OrmContext db, GraphSaveRequest<Revision> request) => /*@*/GraphSave.SaveAsync(db, request);

            public static Task<GraphSaveResult> SaveEntry(OrmContext db, GraphSaveRequest<Entry> request) => /*@*/GraphSave.SaveAsync(db, request);

            public static Task<GraphSaveResult> SaveNote(OrmContext db, GraphSaveRequest<Note> request) => GraphSave.SaveAsync(db, request);

            public static Task<GraphSaveResult> SaveAny<T>(OrmContext db, GraphSaveRequest<T> request) where T : class => GraphSave.SaveAsync(db, request);

            public static Task SaveAsync<T>(T value) => Task.CompletedTask;

            public static Task SaveOther(Ticket ticket) => SaveAsync(ticket);

            public static Task<OrphanReplacement<Note, long>> BeginTicketParent(OrmContext db, OwnedCollection<Ticket, Note, long, long> relation, OrphanOptions options) =>
                /*@*/OrphanCollections.BeginAsync(db, relation, 1L, options);

            public static Task<OrphanReplacement<Ticket, long>> BeginTicketChild(OrmContext db, OwnedCollection<Note, Ticket, long, long> relation, OrphanOptions options) =>
                /*@*/OrphanCollections.BeginAsync(db, relation, 1L, options);

            public static Task<OrphanReplacement<Note, long>> BeginDocParent(OrmContext db, OwnedCollection<Doc, Note, long, long> relation, OrphanOptions options) =>
                /*@*/OrphanCollections.BeginAsync(db, relation, 1L, options);

            public static Task<OrphanReplacement<Revision, long>> BeginRevisionChild(OrmContext db, OwnedCollection<Note, Revision, long, long> relation, OrphanOptions options) =>
                /*@*/OrphanCollections.BeginAsync(db, relation, 1L, options);

            public static Task<OrphanReplacement<Note, long>> BeginNotes(OrmContext db, OwnedCollection<Note, Note, long, long> relation, OrphanOptions options) =>
                OrphanCollections.BeginAsync(db, relation, 1L, options);

            public static Task<OrphanReplacement<C, long>> BeginAny<P, C>(OrmContext db, OwnedCollection<P, C, long, long> relation, OrphanOptions options)
                where P : class where C : class => OrphanCollections.BeginAsync(db, relation, 1L, options);

            public static Task<UnitOfWork> BeginUnit(OrmContext db) => UnitOfWork.BeginAsync(db);
        }
        """;

    [SkippableFact(DisplayName = "ORML-352 AC-1 a graph save or an orphan replacement of an entity with a generated key or a row version fails the consumer build with ORMLITE043 at the call, and no other call does")]
    public void The_write_model_calls_are_refused_in_the_consumer_compile()
    {
        Skip.IfNot(ConsumerBuild.Available, ConsumerBuild.PackagesVariable + " is not set");

        var result = ConsumerBuild.Build(Source);

        result.AssertRefused(
            Id,
            "GraphSave.SaveAsync of 'Ticket' is not supported: 'Id' is [DatabaseGenerated]",
            "GraphSave.SaveAsync of 'Doc' is not supported: 'Version' is [Version]",
            "GraphSave.SaveAsync of 'Revision' is not supported: 'Version' is [Version]",
            "GraphSave.SaveAsync of 'Entry' is not supported: 'Id' is [DatabaseGenerated]",
            "OrphanCollections.BeginAsync with 'Ticket' is not supported: 'Id' is [DatabaseGenerated]",
            "OrphanCollections.BeginAsync with 'Ticket' is not supported: 'Id' is [DatabaseGenerated]",
            "OrphanCollections.BeginAsync with 'Doc' is not supported: 'Version' is [Version]",
            "OrphanCollections.BeginAsync with 'Revision' is not supported: 'Version' is [Version]");

        // The marks the entity scan read also withhold the graph and orphan bindings of those entities (the formatter may
        // break a long line inside a type name, so the text is compared without whitespace).
        var generated = System.Text.RegularExpressions.Regex.Replace(result.ReadGeneratedSources(), @"\s+", "");
        foreach (var marked in new[] { "Ticket", "Doc", "Revision", "Entry" })
        {
            Assert.DoesNotContain("GraphSaveEntityBinding<global::Consumer." + marked, generated);
            Assert.DoesNotContain("OrphanEntityBinding<global::Consumer." + marked, generated);
        }
        Assert.Contains("GraphSaveEntityBinding<global::Consumer.Note", generated);
        Assert.Contains("OrphanEntityBinding<global::Consumer.Note", generated);
    }
}
