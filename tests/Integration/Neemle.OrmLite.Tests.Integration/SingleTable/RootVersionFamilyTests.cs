using Neemle.OrmLite.Tests.Integration.Mapping;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.SingleTable;

// ORML-297 (ORML-475, leaf B1): a [SingleTable] root's [Version] is the row version of every variant, on both providers.
// A write of a versioned family that matches no row (a stale version, an absent key, or the key addressed through the
// WRONG variant) throws OptimisticConcurrencyException and changes nothing; a read through the wrong variant is null.
public sealed class RootVersionFamilyTests
{
    private const string Model = """
        using System.Collections.Generic;
        using System.Linq;
        using System.Threading.Tasks;
        using Neemle.OrmLite.Generated;

        [SingleTable("m297_versioned", "kind")]
        public abstract class Doc
        {
            [Key] public Guid Id { get; set; }
            [Version] public long Rev { get; set; }
            public string Title { get; set; } = "";
        }

        [Variant("memo")] public sealed class Memo : Doc { public string Author { get; set; } = ""; }

        [Variant("note")] public sealed class Note : Doc { public int Pages { get; set; } }

        public static class Scenario
        {
            private static Guid Id(int n) => new Guid(n, 0, 0, new byte[8]);

            private static async Task<string> TryAsync(Func<Task<int>> write)
            {
                try { return "ok " + await write(); }
                catch (OptimisticConcurrencyException) { return "concurrency"; }
            }

            private static async Task<string> TryAsync(Func<Task> write)
            {
                try { await write(); return "ok"; }
                catch (OptimisticConcurrencyException) { return "concurrency"; }
            }

            private static string Show(Doc? d) => d switch
            {
                Memo m => "memo " + m.Title + " " + m.Author + " v" + m.Rev,
                Note n => "note " + n.Title + " " + n.Pages + " v" + n.Rev,
                _ => "none",
            };

            public static async Task<IReadOnlyList<string>> RunAsync(OrmContext db)
            {
                var lines = new List<string>();
                var memo = new Memo { Id = Id(1), Rev = 41, Title = "m", Author = "a" };
                var note = new Note { Id = Id(2), Title = "n", Pages = 3 };
                await MemoOrm.InsertAsync(db, memo);
                await DocOrm.InsertAsync(db, note);
                lines.Add("insert: memo v" + memo.Rev + ", note v" + note.Rev);

                memo.Title = "m2";
                await MemoOrm.UpdateAsync(db, memo);
                note.Title = "n2";
                await DocOrm.UpdateAsync(db, note);
                lines.Add("update: memo v" + memo.Rev + ", note v" + note.Rev);

                lines.Add("memo get: " + Show(await MemoOrm.GetAsync(db, Id(1))));
                lines.Add("note get of the memo key: " + Show(await NoteOrm.GetAsync(db, Id(1))));
                lines.Add("root get of the memo key: " + Show(await DocOrm.GetAsync(db, Id(1))));

                var stale = new Memo { Id = Id(1), Rev = 1, Title = "stale", Author = "s" };
                lines.Add("stale update: " + await TryAsync(() => MemoOrm.UpdateAsync(db, stale)));
                lines.Add("stale delete: " + await TryAsync(() => MemoOrm.DeleteAsync(db, Id(1), 1)));
                lines.Add("absent update: " + await TryAsync(() => MemoOrm.UpdateAsync(db, new Memo { Id = Id(99), Rev = 1 })));
                lines.Add("absent delete: " + await TryAsync(() => MemoOrm.DeleteAsync(db, Id(99), 1)));

                var wrong = new Note { Id = Id(1), Rev = memo.Rev, Title = "hijack", Pages = 9 };
                lines.Add("wrong-variant update: " + await TryAsync(() => NoteOrm.UpdateAsync(db, wrong)));
                lines.Add("wrong-variant root update: " + await TryAsync(() => DocOrm.UpdateAsync(db, wrong)));
                lines.Add("wrong-variant delete: " + await TryAsync(() => NoteOrm.DeleteAsync(db, Id(1), memo.Rev)));
                lines.Add("memo after the refused writes: " + Show(await MemoOrm.GetAsync(db, Id(1))));
                lines.Add("note after the refused writes: " + Show(await NoteOrm.GetAsync(db, Id(2))));

                lines.Add("memo delete: " + await TryAsync(() => MemoOrm.DeleteAsync(db, Id(1), memo.Rev)));
                lines.Add("left: " + await DocOrm.Query(db).CountAsync() + ", " + Show(await DocOrm.GetAsync(db, Id(2))));
                lines.Add("root delete of the note: " + await TryAsync(() => DocOrm.DeleteAsync(db, Id(2), note.Rev)));
                lines.Add("left: " + await DocOrm.Query(db).CountAsync());
                return lines;
            }
        }
        """;

    [Theory(DisplayName = "a family root's [Version] guards every variant on a real engine: stale, absent and wrong-variant writes throw and change nothing")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task A_root_version_guards_every_variant(string provider)
    {
        await using var engine = await MappingEngine.OpenAsync(provider);

        var lines = await MappingGenerator.Run(Model).ScenarioAsync(engine.Db);

        Assert.Equal(
            [
                "insert: memo v1, note v1",
                "update: memo v2, note v2",
                "memo get: memo m2 a v2",
                "note get of the memo key: none",
                "root get of the memo key: memo m2 a v2",
                "stale update: concurrency",
                "stale delete: concurrency",
                "absent update: concurrency",
                "absent delete: concurrency",
                "wrong-variant update: concurrency",
                "wrong-variant root update: concurrency",
                "wrong-variant delete: concurrency",
                "memo after the refused writes: memo m2 a v2",
                "note after the refused writes: note n2 3 v2",
                "memo delete: ok 1",
                "left: 1, note n2 3 v2",
                "root delete of the note: ok 1",
                "left: 0",
            ],
            lines);
    }
}
