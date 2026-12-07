namespace Neemle.OrmLite.Tests.Integration.SingleTable;

// ORML-521 (delta after the s803 review F-7): the root [Version] combined with the key shapes the first combinations
// did not reach: a composite key of THREE and of FOUR parts (the version parameter sits after the key parameters), a
// composite key inherited from an abstract base with its parts declared against their Order, and a generated INT key.
// Declarations only, appended to the one fixture compile by RootFamilyFixture.Model(); the text starts with a newline
// because the raw string it follows ends without one. Every expected line is listed by hand in RootFamilyDeltaTests
// from docs/entities.md ("A family's [Version], its generated key and its composite key") and never captured from a
// run.
internal static class RootFamilyDeepKeysModel
{
    internal const string Text = """

        [SingleTable("m521d_folios", "kind")]
        public abstract class Folio
        {
            [Key(Order = 1)] public Guid Tenant { get; set; }
            [Key(Order = 2)] public int Year { get; set; }
            [Key(Order = 3)] public string Code { get; set; } = "";
            [Version] public long Rev { get; set; }
            public string Label { get; set; } = "";
        }

        [Variant("book")] public sealed class FolioBook : Folio { public int Pages { get; set; } }

        [Variant("tape")] public sealed class FolioTape : Folio { public int Minutes { get; set; } }

        public static class ThreePartVersionScenario
        {
            private static Guid Id(int n) => new Guid(n, 0, 0, new byte[8]);

            private static string Show(Folio? f) => f switch
            {
                FolioBook b => "book " + b.Code + " " + b.Label + " " + b.Pages + " v" + b.Rev,
                FolioTape t => "tape " + t.Code + " " + t.Label + " " + t.Minutes + " v" + t.Rev,
                _ => "none",
            };

            public static async Task<IReadOnlyList<string>> RunAsync(OrmContext db)
            {
                var lines = new List<string>();
                var book = new FolioBook
                    { Tenant = Id(1), Year = 2020, Code = "x", Rev = 41, Label = "b", Pages = 300 };
                var tape = new FolioTape { Tenant = Id(1), Year = 2020, Code = "y", Label = "t", Minutes = 60 };
                await FolioBookOrm.InsertAsync(db, book);
                await FolioOrm.InsertAsync(db, tape);
                lines.Add("insert: book v" + book.Rev + ", tape v" + tape.Rev);

                book.Label = "b2";
                var bookCount = await FolioBookOrm.UpdateAsync(db, book);
                tape.Label = "t2";
                var tapeCount = await FolioOrm.UpdateAsync(db, tape);
                lines.Add("update: book " + bookCount + " v" + book.Rev + ", tape through the root " + tapeCount
                    + " v" + tape.Rev);
                lines.Add("reads: " + Show(await FolioOrm.GetAsync(db, Id(1), 2020, "x"))
                    + ", " + Show(await FolioBookOrm.GetAsync(db, Id(1), 2020, "x"))
                    + ", " + Show(await FolioTapeOrm.GetAsync(db, Id(1), 2020, "x")));

                var staleBook = new FolioBook
                    { Tenant = Id(1), Year = 2020, Code = "x", Rev = 1, Label = "stale", Pages = 0 };
                var staleTape = new FolioTape
                    { Tenant = Id(1), Year = 2020, Code = "y", Rev = 1, Label = "stale", Minutes = 0 };
                lines.Add("stale update: " + await Attempt.UpdateAsync(() => FolioBookOrm.UpdateAsync(db, staleBook))
                    + ", through the root " + await Attempt.UpdateAsync(() => FolioOrm.UpdateAsync(db, staleTape))
                    + ", entities v" + staleBook.Rev + " v" + staleTape.Rev);
                lines.Add("stale delete: "
                    + await Attempt.DeleteAsync(() => FolioBookOrm.DeleteAsync(db, Id(1), 2020, "x", 1))
                    + ", through the root "
                    + await Attempt.DeleteAsync(() => FolioOrm.DeleteAsync(db, Id(1), 2020, "y", 1)));
                var wrong = new FolioTape
                    { Tenant = Id(1), Year = 2020, Code = "x", Rev = book.Rev, Label = "hijack", Minutes = 1 };
                lines.Add("wrong-variant update: "
                    + await Attempt.UpdateAsync(() => FolioTapeOrm.UpdateAsync(db, wrong))
                    + ", through the root " + await Attempt.UpdateAsync(() => FolioOrm.UpdateAsync(db, wrong))
                    + ", entity v" + wrong.Rev);
                lines.Add("wrong-variant delete: "
                    + await Attempt.DeleteAsync(() => FolioTapeOrm.DeleteAsync(db, Id(1), 2020, "x", book.Rev)));
                lines.Add("one-part update: "
                    + await Attempt.UpdateAsync(() => FolioBookOrm.UpdateAsync(db, new FolioBook
                        { Tenant = Id(2), Year = 2020, Code = "x", Rev = book.Rev, Label = "o", Pages = 1 }))
                    + ", " + await Attempt.UpdateAsync(() => FolioBookOrm.UpdateAsync(db, new FolioBook
                        { Tenant = Id(1), Year = 2021, Code = "x", Rev = book.Rev, Label = "o", Pages = 1 }))
                    + ", " + await Attempt.UpdateAsync(() => FolioBookOrm.UpdateAsync(db, new FolioBook
                        { Tenant = Id(1), Year = 2020, Code = "z", Rev = book.Rev, Label = "o", Pages = 1 })));
                lines.Add("one-part delete: "
                    + await Attempt.DeleteAsync(() => FolioBookOrm.DeleteAsync(db, Id(2), 2020, "x", book.Rev))
                    + ", " + await Attempt.DeleteAsync(() => FolioBookOrm.DeleteAsync(db, Id(1), 2021, "x", book.Rev))
                    + ", " + await Attempt.DeleteAsync(() => FolioBookOrm.DeleteAsync(db, Id(1), 2020, "z", book.Rev)));
                lines.Add("after the refused writes: " + Show(await FolioBookOrm.GetAsync(db, Id(1), 2020, "x"))
                    + ", " + Show(await FolioTapeOrm.GetAsync(db, Id(1), 2020, "y")));
                lines.Add("duplicate key: other variant "
                    + await DeltaProbe.KindAsync(() => FolioTapeOrm.InsertAsync(db,
                        new FolioTape { Tenant = Id(1), Year = 2020, Code = "x", Label = "t", Minutes = 1 }))
                    + ", same variant " + await DeltaProbe.KindAsync(() => FolioBookOrm.InsertAsync(db,
                        new FolioBook { Tenant = Id(1), Year = 2020, Code = "x", Label = "b", Pages = 1 })));

                lines.Add("own delete: "
                    + await Attempt.DeleteAsync(() => FolioBookOrm.DeleteAsync(db, Id(1), 2020, "x", book.Rev))
                    + ", left: " + await FolioOrm.Query(db).CountAsync()
                    + " " + Show(await FolioOrm.GetAsync(db, Id(1), 2020, "y")));
                lines.Add("root delete of the tape: "
                    + await Attempt.DeleteAsync(() => FolioOrm.DeleteAsync(db, Id(1), 2020, "y", tape.Rev))
                    + ", left: " + await FolioOrm.Query(db).CountAsync());
                return lines;
            }
        }

        [SingleTable("m521d_bins", "kind")]
        public abstract class Bin
        {
            [Key(Order = 1)] public Guid Tenant { get; set; }
            [Key(Order = 2)] public int Year { get; set; }
            [Key(Order = 3)] public string Code { get; set; } = "";
            [Key(Order = 4)] public long Seq { get; set; }
            [Version] public long Rev { get; set; }
            public string Label { get; set; } = "";
        }

        [Variant("food")] public sealed class BinFood : Bin { public int Kilos { get; set; } }

        [Variant("tool")] public sealed class BinTool : Bin { public int Items { get; set; } }

        public static class FourPartVersionScenario
        {
            private static Guid Id(int n) => new Guid(n, 0, 0, new byte[8]);

            private static string Show(Bin? b) => b switch
            {
                BinFood f => "food " + f.Seq + " " + f.Label + " " + f.Kilos + " v" + f.Rev,
                BinTool t => "tool " + t.Seq + " " + t.Label + " " + t.Items + " v" + t.Rev,
                _ => "none",
            };

            public static async Task<IReadOnlyList<string>> RunAsync(OrmContext db)
            {
                var lines = new List<string>();
                var food = new BinFood
                    { Tenant = Id(1), Year = 2020, Code = "x", Seq = 5, Rev = 41, Label = "f", Kilos = 9 };
                var tool = new BinTool { Tenant = Id(1), Year = 2020, Code = "x", Seq = 6, Label = "t", Items = 4 };
                await BinFoodOrm.InsertAsync(db, food);
                await BinOrm.InsertAsync(db, tool);
                lines.Add("insert: food v" + food.Rev + ", tool v" + tool.Rev);

                food.Label = "f2";
                var foodCount = await BinFoodOrm.UpdateAsync(db, food);
                tool.Label = "t2";
                var toolCount = await BinOrm.UpdateAsync(db, tool);
                lines.Add("update: food " + foodCount + " v" + food.Rev + ", tool through the root " + toolCount
                    + " v" + tool.Rev);
                lines.Add("reads: " + Show(await BinOrm.GetAsync(db, Id(1), 2020, "x", 5))
                    + ", " + Show(await BinFoodOrm.GetAsync(db, Id(1), 2020, "x", 5))
                    + ", " + Show(await BinToolOrm.GetAsync(db, Id(1), 2020, "x", 5)));

                var staleFood = new BinFood
                    { Tenant = Id(1), Year = 2020, Code = "x", Seq = 5, Rev = 1, Label = "stale", Kilos = 0 };
                var staleTool = new BinTool
                    { Tenant = Id(1), Year = 2020, Code = "x", Seq = 6, Rev = 1, Label = "stale", Items = 0 };
                lines.Add("stale update: " + await Attempt.UpdateAsync(() => BinFoodOrm.UpdateAsync(db, staleFood))
                    + ", through the root " + await Attempt.UpdateAsync(() => BinOrm.UpdateAsync(db, staleTool))
                    + ", entities v" + staleFood.Rev + " v" + staleTool.Rev);
                lines.Add("stale delete: "
                    + await Attempt.DeleteAsync(() => BinFoodOrm.DeleteAsync(db, Id(1), 2020, "x", 5, 1))
                    + ", through the root "
                    + await Attempt.DeleteAsync(() => BinOrm.DeleteAsync(db, Id(1), 2020, "x", 6, 1)));
                var wrong = new BinTool
                    { Tenant = Id(1), Year = 2020, Code = "x", Seq = 5, Rev = food.Rev, Label = "hijack", Items = 1 };
                lines.Add("wrong-variant update: " + await Attempt.UpdateAsync(() => BinToolOrm.UpdateAsync(db, wrong))
                    + ", through the root " + await Attempt.UpdateAsync(() => BinOrm.UpdateAsync(db, wrong))
                    + ", entity v" + wrong.Rev);
                lines.Add("wrong-variant delete: "
                    + await Attempt.DeleteAsync(() => BinToolOrm.DeleteAsync(db, Id(1), 2020, "x", 5, food.Rev)));
                lines.Add("one-part update: "
                    + await Attempt.UpdateAsync(() => BinFoodOrm.UpdateAsync(db, new BinFood
                        { Tenant = Id(2), Year = 2020, Code = "x", Seq = 5, Rev = food.Rev, Label = "o", Kilos = 1 }))
                    + ", " + await Attempt.UpdateAsync(() => BinFoodOrm.UpdateAsync(db, new BinFood
                        { Tenant = Id(1), Year = 2021, Code = "x", Seq = 5, Rev = food.Rev, Label = "o", Kilos = 1 }))
                    + ", " + await Attempt.UpdateAsync(() => BinFoodOrm.UpdateAsync(db, new BinFood
                        { Tenant = Id(1), Year = 2020, Code = "z", Seq = 5, Rev = food.Rev, Label = "o", Kilos = 1 }))
                    + ", " + await Attempt.UpdateAsync(() => BinFoodOrm.UpdateAsync(db, new BinFood
                        { Tenant = Id(1), Year = 2020, Code = "x", Seq = 7, Rev = food.Rev, Label = "o", Kilos = 1 })));
                lines.Add("one-part delete: "
                    + await Attempt.DeleteAsync(() => BinFoodOrm.DeleteAsync(db, Id(2), 2020, "x", 5, food.Rev))
                    + ", " + await Attempt.DeleteAsync(() => BinFoodOrm.DeleteAsync(db, Id(1), 2021, "x", 5, food.Rev))
                    + ", " + await Attempt.DeleteAsync(() => BinFoodOrm.DeleteAsync(db, Id(1), 2020, "z", 5, food.Rev))
                    + ", "
                    + await Attempt.DeleteAsync(() => BinFoodOrm.DeleteAsync(db, Id(1), 2020, "x", 7, food.Rev)));
                lines.Add("after the refused writes: " + Show(await BinFoodOrm.GetAsync(db, Id(1), 2020, "x", 5))
                    + ", " + Show(await BinToolOrm.GetAsync(db, Id(1), 2020, "x", 6)));
                lines.Add("duplicate key: other variant " + await DeltaProbe.KindAsync(() => BinToolOrm.InsertAsync(db,
                        new BinTool { Tenant = Id(1), Year = 2020, Code = "x", Seq = 5, Label = "t", Items = 1 }))
                    + ", same variant " + await DeltaProbe.KindAsync(() => BinFoodOrm.InsertAsync(db,
                        new BinFood { Tenant = Id(1), Year = 2020, Code = "x", Seq = 5, Label = "f", Kilos = 1 })));

                lines.Add("own delete: "
                    + await Attempt.DeleteAsync(() => BinFoodOrm.DeleteAsync(db, Id(1), 2020, "x", 5, food.Rev))
                    + ", left: " + await BinOrm.Query(db).CountAsync()
                    + " " + Show(await BinOrm.GetAsync(db, Id(1), 2020, "x", 6)));
                lines.Add("root delete of the tool: "
                    + await Attempt.DeleteAsync(() => BinOrm.DeleteAsync(db, Id(1), 2020, "x", 6, tool.Rev))
                    + ", left: " + await BinOrm.Query(db).CountAsync());
                return lines;
            }
        }

        public abstract class Stamped
        {
            [Key(Order = 2)] public int No { get; set; }
            [Key(Order = 1)] public Guid Tenant { get; set; }
            [Version] public long Rev { get; set; }
        }

        [SingleTable("m521d_entries", "kind")]
        public abstract class Entry : Stamped
        {
            public string Text { get; set; } = "";
        }

        [Variant("memo")] public sealed class EntryMemo : Entry { public string Author { get; set; } = ""; }

        [Variant("note")] public sealed class EntryNote : Entry { public int Pages { get; set; } }

        public static class InheritedCompositeVersionScenario
        {
            private static Guid Id(int n) => new Guid(n, 0, 0, new byte[8]);

            private static string Show(Entry? e) => e switch
            {
                EntryMemo m => "memo " + m.No + " " + m.Text + " " + m.Author + " v" + m.Rev,
                EntryNote n => "note " + n.No + " " + n.Text + " " + n.Pages + " v" + n.Rev,
                _ => "none",
            };

            public static async Task<IReadOnlyList<string>> RunAsync(OrmContext db)
            {
                var lines = new List<string>();
                var memo = new EntryMemo { Tenant = Id(1), No = 1, Rev = 41, Text = "m", Author = "a" };
                var note = new EntryNote { Tenant = Id(1), No = 2, Text = "n", Pages = 3 };
                await EntryMemoOrm.InsertAsync(db, memo);
                await EntryOrm.InsertAsync(db, note);
                lines.Add("insert: memo v" + memo.Rev + ", note v" + note.Rev);

                memo.Text = "m2";
                var memoCount = await EntryMemoOrm.UpdateAsync(db, memo);
                note.Text = "n2";
                var noteCount = await EntryOrm.UpdateAsync(db, note);
                lines.Add("update: memo " + memoCount + " v" + memo.Rev + ", note through the root " + noteCount
                    + " v" + note.Rev);
                lines.Add("reads: " + Show(await EntryOrm.GetAsync(db, Id(1), 1)) + ", "
                    + Show(await EntryMemoOrm.GetAsync(db, Id(1), 1)) + ", "
                    + Show(await EntryNoteOrm.GetAsync(db, Id(1), 1)));

                var staleMemo = new EntryMemo { Tenant = Id(1), No = 1, Rev = 1, Text = "stale", Author = "x" };
                var staleNote = new EntryNote { Tenant = Id(1), No = 2, Rev = 1, Text = "stale", Pages = 0 };
                lines.Add("stale update: " + await Attempt.UpdateAsync(() => EntryMemoOrm.UpdateAsync(db, staleMemo))
                    + ", through the root " + await Attempt.UpdateAsync(() => EntryOrm.UpdateAsync(db, staleNote))
                    + ", entities v" + staleMemo.Rev + " v" + staleNote.Rev);
                lines.Add("stale delete: "
                    + await Attempt.DeleteAsync(() => EntryMemoOrm.DeleteAsync(db, Id(1), 1, 1))
                    + ", through the root " + await Attempt.DeleteAsync(() => EntryOrm.DeleteAsync(db, Id(1), 2, 1)));
                var wrong = new EntryNote { Tenant = Id(1), No = 1, Rev = memo.Rev, Text = "hijack", Pages = 1 };
                lines.Add("wrong-variant update: "
                    + await Attempt.UpdateAsync(() => EntryNoteOrm.UpdateAsync(db, wrong))
                    + ", through the root " + await Attempt.UpdateAsync(() => EntryOrm.UpdateAsync(db, wrong))
                    + ", entity v" + wrong.Rev);
                lines.Add("wrong-variant delete: "
                    + await Attempt.DeleteAsync(() => EntryNoteOrm.DeleteAsync(db, Id(1), 1, memo.Rev)));
                lines.Add("one-part update: "
                    + await Attempt.UpdateAsync(() => EntryMemoOrm.UpdateAsync(db, new EntryMemo
                        { Tenant = Id(2), No = 1, Rev = memo.Rev, Text = "o", Author = "x" }))
                    + ", " + await Attempt.UpdateAsync(() => EntryMemoOrm.UpdateAsync(db, new EntryMemo
                        { Tenant = Id(1), No = 3, Rev = memo.Rev, Text = "o", Author = "x" })));
                lines.Add("one-part delete: "
                    + await Attempt.DeleteAsync(() => EntryMemoOrm.DeleteAsync(db, Id(2), 1, memo.Rev))
                    + ", " + await Attempt.DeleteAsync(() => EntryMemoOrm.DeleteAsync(db, Id(1), 3, memo.Rev)));
                lines.Add("after the refused writes: " + Show(await EntryMemoOrm.GetAsync(db, Id(1), 1))
                    + ", " + Show(await EntryNoteOrm.GetAsync(db, Id(1), 2)));
                lines.Add("duplicate key: other variant "
                    + await DeltaProbe.KindAsync(() => EntryNoteOrm.InsertAsync(db,
                        new EntryNote { Tenant = Id(1), No = 1, Text = "n", Pages = 1 }))
                    + ", same variant " + await DeltaProbe.KindAsync(() => EntryMemoOrm.InsertAsync(db,
                        new EntryMemo { Tenant = Id(1), No = 1, Text = "m", Author = "x" })));

                lines.Add("own delete: "
                    + await Attempt.DeleteAsync(() => EntryMemoOrm.DeleteAsync(db, Id(1), 1, memo.Rev))
                    + ", left: " + await EntryOrm.Query(db).CountAsync()
                    + " " + Show(await EntryOrm.GetAsync(db, Id(1), 2)));
                lines.Add("root delete of the note: "
                    + await Attempt.DeleteAsync(() => EntryOrm.DeleteAsync(db, Id(1), 2, note.Rev))
                    + ", left: " + await EntryOrm.Query(db).CountAsync());
                return lines;
            }
        }

        [SingleTable("m521d_slots", "kind")]
        public abstract class Slot
        {
            [Key, DatabaseGenerated] public int Id { get; set; }
            [Version] public long Rev { get; set; }
            public string Title { get; set; } = "";
        }

        [Variant("red")] public sealed class SlotRed : Slot { public int Level { get; set; } }

        [Variant("blue")] public sealed class SlotBlue : Slot { public int Depth { get; set; } }

        public static class IntGeneratedVersionScenario
        {
            private static string Show(Slot? s) => s switch
            {
                SlotRed r => "red " + r.Title + " " + r.Level + " v" + r.Rev,
                SlotBlue b => "blue " + b.Title + " " + b.Depth + " v" + b.Rev,
                _ => "none",
            };

            public static async Task<IReadOnlyList<string>> RunAsync(OrmContext db)
            {
                var lines = new List<string>();
                var red = new SlotRed { Rev = 41, Title = "r", Level = 1 };
                var blue = new SlotBlue { Title = "b", Depth = 4 };
                await SlotRedOrm.InsertAsync(db, red);
                await SlotOrm.InsertAsync(db, blue);
                lines.Add("insert: red v" + red.Rev + " key " + (red.Id > 0) + ", blue v" + blue.Rev
                    + " key " + (blue.Id > 0) + ", distinct " + (red.Id != blue.Id));

                red.Title = "r2";
                await SlotRedOrm.UpdateAsync(db, red);
                blue.Title = "b2";
                await SlotOrm.UpdateAsync(db, blue);
                lines.Add("update: red v" + red.Rev + ", blue v" + blue.Rev);
                lines.Add("reads: " + Show(await SlotRedOrm.GetAsync(db, red.Id))
                    + ", " + Show(await SlotOrm.GetAsync(db, blue.Id))
                    + ", wrong " + Show(await SlotBlueOrm.GetAsync(db, red.Id)));

                var staleRed = new SlotRed { Id = red.Id, Rev = 1, Title = "stale", Level = 0 };
                var staleBlue = new SlotBlue { Id = blue.Id, Rev = 1, Title = "stale", Depth = 0 };
                lines.Add("stale update: " + await Attempt.UpdateAsync(() => SlotRedOrm.UpdateAsync(db, staleRed))
                    + ", through the root " + await Attempt.UpdateAsync(() => SlotOrm.UpdateAsync(db, staleBlue))
                    + ", entities v" + staleRed.Rev + " v" + staleBlue.Rev);
                lines.Add("stale delete: " + await Attempt.DeleteAsync(() => SlotRedOrm.DeleteAsync(db, red.Id, 1))
                    + ", through the root " + await Attempt.DeleteAsync(() => SlotOrm.DeleteAsync(db, blue.Id, 1)));
                var wrong = new SlotBlue { Id = red.Id, Rev = red.Rev, Title = "hijack", Depth = 9 };
                lines.Add("wrong-variant update: " + await Attempt.UpdateAsync(() => SlotBlueOrm.UpdateAsync(db, wrong))
                    + ", through the root " + await Attempt.UpdateAsync(() => SlotOrm.UpdateAsync(db, wrong))
                    + ", entity v" + wrong.Rev);
                lines.Add("wrong-variant delete: "
                    + await Attempt.DeleteAsync(() => SlotBlueOrm.DeleteAsync(db, red.Id, red.Rev)));
                lines.Add("absent: " + await Attempt.UpdateAsync(() => SlotRedOrm.UpdateAsync(db,
                        new SlotRed { Id = 9999, Rev = 1, Title = "x", Level = 1 }))
                    + ", " + await Attempt.DeleteAsync(() => SlotRedOrm.DeleteAsync(db, 9999, 1)));
                lines.Add("after the refused writes: " + Show(await SlotRedOrm.GetAsync(db, red.Id))
                    + ", " + Show(await SlotOrm.GetAsync(db, blue.Id)));

                lines.Add("own delete: " + await Attempt.DeleteAsync(() => SlotRedOrm.DeleteAsync(db, red.Id, red.Rev))
                    + ", left: " + await SlotOrm.Query(db).CountAsync()
                    + " " + Show(await SlotOrm.GetAsync(db, blue.Id)));
                lines.Add("root delete of the blue: "
                    + await Attempt.DeleteAsync(() => SlotOrm.DeleteAsync(db, blue.Id, blue.Rev))
                    + ", left: " + await SlotOrm.Query(db).CountAsync());
                return lines;
            }
        }
        """;
}
