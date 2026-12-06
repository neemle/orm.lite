using Neemle.OrmLite.Tests.Integration.Mapping;

namespace Neemle.OrmLite.Tests.Integration.SingleTable;

// The root write shapes of a single-table family (ORML-297, ORML-521): a root [Version], a root generated key and a
// root composite key, each with its own tables and its own scenario, and the marks combined (ORML-521, with its delta
// scenarios and families in RootFamilyDeltaModel and RootFamilyDeepKeysModel), compiled and
// loaded ONCE for all of them and for both providers. Every load of a fixture runs its module constructor and
// registers its migrations for the rest of the process, so the migration history of the shared engine database (which
// the schema diff tests list in a recipe of limited size) grows with each load; one load for every case keeps this
// tier's share of it small.
internal static class RootFamilyFixture
{
    private static readonly MappingGenerator Fixture = MappingGenerator.Run(Model());

    // The scenario class `scenario` of the fixture, run on a fresh database of the engine after the fixture's own baseline.
    internal static async Task<IReadOnlyList<string>> RunAsync(string scenario, OrmContext db)
    {
        var assembly = await Fixture.MigrateAsync(db);
        var run = assembly.GetType("Fixture." + scenario, throwOnError: true)!.GetMethod("RunAsync")!;
        return await (Task<IReadOnlyList<string>>)run.Invoke(null, [db])!;
    }

    private static string Model() => """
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

        public static class VersionScenario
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

        [SingleTable("m297_tickets", "kind")]
        public abstract class Ticket
        {
            [Key, DatabaseGenerated] public long Id { get; set; }
            public string Title { get; set; } = "";
        }

        [Variant("bug")] public sealed class Bug : Ticket { public int Severity { get; set; } }

        [Variant("chore")] public sealed class Chore : Ticket { public int Points { get; set; } }

        [SingleTable("m297_slips", "kind")]
        public abstract class Slip
        {
            [Key, DatabaseGenerated] public int Id { get; set; }
            public string Title { get; set; } = "";
        }

        [Variant("red")] public sealed class Red : Slip { public int Level { get; set; } }

        [Variant("blue")] public sealed class Blue : Slip { public int Depth { get; set; } }

        public static class GeneratedKeyScenario
        {
            private static string Show(Ticket? t) => t switch
            {
                Bug b => "bug " + b.Title + " " + b.Severity,
                Chore c => "chore " + c.Title + " " + c.Points,
                _ => "none",
            };

            private static string Show(Slip? s) => s switch
            {
                Red r => "red " + r.Title + " " + r.Level,
                Blue b => "blue " + b.Title + " " + b.Depth,
                _ => "none",
            };

            public static async Task<IReadOnlyList<string>> RunAsync(OrmContext db)
            {
                var lines = new List<string>();
                var bug = new Bug { Title = "b1", Severity = 2 };
                var chore = new Chore { Title = "c1", Points = 5 };
                await BugOrm.InsertAsync(db, bug);
                await TicketOrm.InsertAsync(db, chore);
                lines.Add("long keys: " + (bug.Id > 0) + ", " + (chore.Id > bug.Id));
                lines.Add("long root read: " + Show(await TicketOrm.GetAsync(db, bug.Id)) + ", " + Show(await TicketOrm.GetAsync(db, chore.Id)));
                lines.Add("long own get: " + Show(await BugOrm.GetAsync(db, bug.Id)) + ", wrong get: " + Show(await ChoreOrm.GetAsync(db, bug.Id)));
                bug.Title = "b2";
                await BugOrm.UpdateAsync(db, bug);
                lines.Add("long own update: " + Show(await BugOrm.GetAsync(db, bug.Id)));
                await ChoreOrm.UpdateAsync(db, new Chore { Id = bug.Id, Title = "hijack", Points = 9 });
                await TicketOrm.UpdateAsync(db, new Chore { Id = bug.Id, Title = "hijack", Points = 9 });
                lines.Add("long after the wrong-variant updates: " + Show(await TicketOrm.GetAsync(db, bug.Id)));
                lines.Add("long wrong delete: " + await ChoreOrm.DeleteAsync(db, bug.Id) + ", still: " + Show(await BugOrm.GetAsync(db, bug.Id)));
                lines.Add("long own delete: " + await BugOrm.DeleteAsync(db, bug.Id) + ", left: " + await TicketOrm.Query(db).CountAsync()
                    + " " + Show(await TicketOrm.GetAsync(db, chore.Id)));

                var red = new Red { Title = "r1", Level = 1 };
                var blue = new Blue { Title = "u1", Depth = 4 };
                await RedOrm.InsertAsync(db, red);
                await SlipOrm.InsertAsync(db, blue);
                lines.Add("int keys: " + (red.Id > 0) + ", " + (blue.Id > red.Id));
                lines.Add("int root read: " + Show(await SlipOrm.GetAsync(db, red.Id)) + ", " + Show(await SlipOrm.GetAsync(db, blue.Id)));
                lines.Add("int own get: " + Show(await RedOrm.GetAsync(db, red.Id)) + ", wrong get: " + Show(await BlueOrm.GetAsync(db, red.Id)));
                red.Title = "r2";
                await RedOrm.UpdateAsync(db, red);
                lines.Add("int own update: " + Show(await RedOrm.GetAsync(db, red.Id)));
                await BlueOrm.UpdateAsync(db, new Blue { Id = red.Id, Title = "hijack", Depth = 9 });
                await SlipOrm.UpdateAsync(db, new Blue { Id = red.Id, Title = "hijack", Depth = 9 });
                lines.Add("int after the wrong-variant updates: " + Show(await SlipOrm.GetAsync(db, red.Id)));
                lines.Add("int wrong delete: " + await BlueOrm.DeleteAsync(db, red.Id) + ", still: " + Show(await RedOrm.GetAsync(db, red.Id)));
                lines.Add("int own delete: " + await RedOrm.DeleteAsync(db, red.Id) + ", left: " + await SlipOrm.Query(db).CountAsync()
                    + " " + Show(await SlipOrm.GetAsync(db, blue.Id)));
                return lines;
            }
        }

        [SingleTable("m297_lines", "kind")]
        public abstract class Line
        {
            [Key(Order = 1)] public Guid Tenant { get; set; }
            [Key(Order = 2)] public int No { get; set; }
            public string Text { get; set; } = "";
        }

        [Variant("charge")] public sealed class Charge : Line { public int Cents { get; set; } }

        [Variant("credit")] public sealed class Credit : Line { public string Reason { get; set; } = ""; }

        public static class CompositeKeyScenario
        {
            private static Guid Id(int n) => new Guid(n, 0, 0, new byte[8]);

            private static string Show(Line? l) => l switch
            {
                Charge c => "charge " + c.No + " " + c.Text + " " + c.Cents,
                Credit c => "credit " + c.No + " " + c.Text + " " + c.Reason,
                _ => "none",
            };

            public static async Task<IReadOnlyList<string>> RunAsync(OrmContext db)
            {
                var lines = new List<string>();
                await ChargeOrm.InsertAsync(db, new Charge { Tenant = Id(1), No = 1, Text = "c", Cents = 500 });
                await LineOrm.InsertAsync(db, new Credit { Tenant = Id(1), No = 2, Text = "k", Reason = "late" });
                lines.Add("root read: " + Show(await LineOrm.GetAsync(db, Id(1), 1)) + ", " + Show(await LineOrm.GetAsync(db, Id(1), 2)));
                lines.Add("own get: " + Show(await ChargeOrm.GetAsync(db, Id(1), 1)) + ", " + Show(await CreditOrm.GetAsync(db, Id(1), 2)));
                lines.Add("wrong-variant get: " + Show(await CreditOrm.GetAsync(db, Id(1), 1)) + ", " + Show(await ChargeOrm.GetAsync(db, Id(1), 2)));
                lines.Add("one correct part: " + Show(await ChargeOrm.GetAsync(db, Id(1), 2)) + ", " + Show(await ChargeOrm.GetAsync(db, Id(2), 1)));

                lines.Add("own update: " + await ChargeOrm.UpdateAsync(db, new Charge { Tenant = Id(1), No = 1, Text = "c2", Cents = 600 }));
                lines.Add("wrong-variant update: " + await CreditOrm.UpdateAsync(db, new Credit { Tenant = Id(1), No = 1, Text = "hijack", Reason = "x" })
                    + ", root wrong update: " + await LineOrm.UpdateAsync(db, new Credit { Tenant = Id(1), No = 1, Text = "hijack", Reason = "x" }));
                lines.Add("one-part update: " + await ChargeOrm.UpdateAsync(db, new Charge { Tenant = Id(2), No = 1, Text = "other", Cents = 1 })
                    + ", " + await ChargeOrm.UpdateAsync(db, new Charge { Tenant = Id(1), No = 3, Text = "other", Cents = 1 }));
                lines.Add("after the writes: " + Show(await ChargeOrm.GetAsync(db, Id(1), 1)) + ", " + Show(await CreditOrm.GetAsync(db, Id(1), 2)));

                lines.Add("wrong-variant delete: " + await CreditOrm.DeleteAsync(db, Id(1), 1) + ", " + await ChargeOrm.DeleteAsync(db, Id(1), 2));
                lines.Add("one-part delete: " + await ChargeOrm.DeleteAsync(db, Id(2), 1) + ", " + await ChargeOrm.DeleteAsync(db, Id(1), 3));
                lines.Add("still: " + await LineOrm.Query(db).CountAsync());
                lines.Add("own delete: " + await ChargeOrm.DeleteAsync(db, Id(1), 1) + ", left: " + await LineOrm.Query(db).CountAsync()
                    + " " + Show(await LineOrm.GetAsync(db, Id(1), 2)));
                return lines;
            }
        }
        """ + RootFamilyMarksModel.Text + RootFamilyKeyPartsModel.Text
        + RootFamilyWriteModel.Text + RootFamilyDeltaModel.Text + RootFamilyDeepKeysModel.Text;
}
