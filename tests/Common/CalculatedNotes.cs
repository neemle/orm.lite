using System.Reflection;
using Xunit;
using static Neemle.OrmLite.Tests.MigrationReversibility.MigrationGeneratorRun;

namespace Neemle.OrmLite.Tests;

internal static class CalculatedNotes
{
    private const string Source = """
        using System.Linq;
        using System.Threading.Tasks;
        using System.Collections.Generic;
        using Neemle.OrmLite.Generated;
        [Table("calculated_notes")]
        public class Note
        {
            [Key] public Guid Id { get; set; }
            public string? Label { get; set; }
            [CalculatedLower(nameof(Label))] public string? LowerLabel { get; set; }
            public List<Child> Children { get; set; } = new();
            [ManyToMany("calculated_tags", "note_id", "tag_id")]
            public List<Tag> Tags { get; set; } = new();
        }
        [Table("calculated_children")]
        public class Child
        {
            [Key] public Guid Id { get; set; }
            public Guid NoteId { get; set; }
            public Note? Note { get; set; }
            public string Title { get; set; } = "";
            [CalculatedLower(nameof(Title))] public string LowerTitle { get; set; } = "";
        }
        [Table("calculated_tag_rows")]
        public class Tag
        {
            [Key] public Guid Id { get; set; }
            public string Label { get; set; } = "";
            [CalculatedLower(nameof(Label))] public string LowerLabel { get; set; } = "";
        }
        public static class Ops
        {
            public static Task Add(OrmContext db, Guid id, string? label) =>
                NoteOrm.InsertAsync(db, new Note { Id = id, Label = label, LowerLabel = "must not persist" });
            public static Task Change(OrmContext db, Guid id) =>
                NoteOrm.UpdateAsync(db, new Note { Id = id, Label = "CHANGED", LowerLabel = "must not persist" });
            public static async Task<string?> Key(OrmContext db, Guid id) =>
                (await NoteOrm.GetAsync(db, id))?.LowerLabel;
            public static async Task<string?[]> List(OrmContext db) =>
                (await NoteOrm.Query(db).OrderBy(n => n.Id).ToListAsync()).Select(n => n.LowerLabel).ToArray();
            public static Task Mask(OrmContext db) => NoteOrm.Query(db).Redact(n => n.Label).ToListAsync();
            public static Task MaskWhen(OrmContext db) =>
                NoteOrm.Query(db).RedactWhen(n => n.Label, n => n.Id != Guid.Empty).ToListAsync();
            public static string Filter(OrmContext db) =>
                NoteOrm.Query(db).Where(n => n.LowerLabel == "x").RenderSelect();
            public static async Task<string?[]> Relations(OrmContext db, Guid id)
            {
                await ChildOrm.InsertAsync(db, new Child { Id = id, NoteId = id, Title = "CHILD" });
                await TagOrm.InsertAsync(db, new Tag { Id = id, Label = "TAG" });
                await using var conn = await db.DataSource.OpenConnectionAsync();
                await NoteOrm.AddTagAsync(db, conn, id, id);
                var child = (await ChildOrm.GetAsync(db, id))!;
                await ChildOrm.LoadNoteAsync(db, conn, child);
                var note = child.Note!;
                await NoteOrm.LoadChildrenAsync(db, note);
                await NoteOrm.LoadTagsAsync(db, conn, note);
                return new[] { note.LowerLabel, note.Children.Single().LowerTitle, note.Tags.Single().LowerLabel };
            }
        }
        """;

    internal static readonly GeneratedModel Model = Build();

    private static GeneratedModel Build()
    {
        var (diagnostics, _, output) = Run(Source);
        Assert.Empty(diagnostics);
        return GeneratedModel.Of(output);
    }

    internal static object? Call(string method, params object?[] args)
    {
        var type = Model.Class("NoteOrm").Assembly.GetType("Fixture.Ops", true)!;
        try { return type.GetMethod(method)!.Invoke(null, args); }
        catch (TargetInvocationException error) { throw error.InnerException!; }
    }
}
