namespace Neemle.OrmLite.Tests.Integration.SingleTable;

// ORML-521 (delta after the s803 review F-1 to F-5 and F-8): scenarios on the families the fixture already declares.
// A family root's stale update and delete (and the version of a refused entity), the count a versioned composite
// UpdateAsync returns, a duplicate key written through another variant, the root's refused Row<T> writes, and the
// INSERT path of a variant's upsert and its bulk insert. Declarations only, appended to the one fixture compile by
// RootFamilyFixture.Model(); the text starts with a newline because the raw string it follows ends without one. Every
// expected line is listed by hand in RootFamilyDeltaTests from docs/entities.md and never captured from a run.
internal static class RootFamilyDeltaModel
{
    internal const string Text = """

        public static class DeltaProbe
        {
            public static async Task<string> KindAsync(Func<Task> write)
            {
                try { await write(); return "written"; }
                catch (ConstraintViolationException e) { return e.Kind.ToString(); }
            }

            public static async Task<string> RefusedAsync(Func<Task> write)
            {
                try { await write(); return "written"; }
                catch (InvalidOperationException e)
                {
                    return e.Message.Contains("names no variant") ? "refused" : "other: " + e.Message;
                }
            }
        }

        public static class RootStaleScenario
        {
            private static Guid Id(int n) => new Guid(n, 0, 0, new byte[8]);

            public static async Task<IReadOnlyList<string>> RunAsync(OrmContext db)
            {
                var lines = new List<string>();
                await GeneratedAsync(db, lines);
                await CompositeAsync(db, lines);
                await InheritedAsync(db, lines);
                await StringAsync(db, lines);
                return lines;
            }

            private static async Task GeneratedAsync(OrmContext db, List<string> lines)
            {
                var air = new ParcelAir { Title = "a", Legs = 3 };
                var road = new ParcelRoad { Title = "r", Km = 5 };
                await ParcelAirOrm.InsertAsync(db, air);
                await ParcelOrm.InsertAsync(db, road);
                air.Title = "a2";
                await ParcelAirOrm.UpdateAsync(db, air);
                road.Title = "r2";
                await ParcelOrm.UpdateAsync(db, road);

                var staleRoad = new ParcelRoad { Id = road.Id, Rev = 1, Title = "stale", Km = 0 };
                lines.Add("parcel root stale update: "
                    + await Attempt.UpdateAsync(() => ParcelOrm.UpdateAsync(db, staleRoad))
                    + ", entity v" + staleRoad.Rev);
                lines.Add("parcel root stale delete: "
                    + await Attempt.DeleteAsync(() => ParcelOrm.DeleteAsync(db, road.Id, 1))
                    + ", of the air row: " + await Attempt.DeleteAsync(() => ParcelOrm.DeleteAsync(db, air.Id, 1)));
                var staleAir = new ParcelAir { Id = air.Id, Rev = 1, Title = "stale", Legs = 0 };
                lines.Add("parcel variant stale update: "
                    + await Attempt.UpdateAsync(() => ParcelAirOrm.UpdateAsync(db, staleAir))
                    + ", entity v" + staleAir.Rev);
                var wrong = new ParcelRoad { Id = air.Id, Rev = air.Rev, Title = "hijack", Km = 9 };
                lines.Add("parcel wrong-variant update: "
                    + await Attempt.UpdateAsync(() => ParcelRoadOrm.UpdateAsync(db, wrong)) + ", entity v" + wrong.Rev);
                var a = await ParcelAirOrm.GetAsync(db, air.Id);
                var r = await ParcelRoadOrm.GetAsync(db, road.Id);
                lines.Add("parcel rows after: air " + a?.Title + " v" + a?.Rev + ", road " + r?.Title + " v" + r?.Rev
                    + ", count " + await ParcelOrm.Query(db).CountAsync());
            }

            private static async Task CompositeAsync(OrmContext db, List<string> lines)
            {
                var debit = new LedgerDebit { Tenant = Id(1), No = 1, Text = "d", Cents = 500 };
                var refund = new LedgerRefund { Tenant = Id(1), No = 2, Text = "f", Reason = "late" };
                await LedgerDebitOrm.InsertAsync(db, debit);
                await LedgerOrm.InsertAsync(db, refund);
                debit.Text = "d2";
                var debitCount = await LedgerDebitOrm.UpdateAsync(db, debit);
                refund.Text = "f2";
                var refundCount = await LedgerOrm.UpdateAsync(db, refund);
                lines.Add("ledger update counts: debit " + debitCount + ", refund through the root " + refundCount
                    + ", versions v" + debit.Rev + " v" + refund.Rev);

                var staleRefund = new LedgerRefund { Tenant = Id(1), No = 2, Rev = 1, Text = "stale", Reason = "x" };
                lines.Add("ledger root stale update: "
                    + await Attempt.UpdateAsync(() => LedgerOrm.UpdateAsync(db, staleRefund))
                    + ", entity v" + staleRefund.Rev);
                lines.Add("ledger root stale delete: "
                    + await Attempt.DeleteAsync(() => LedgerOrm.DeleteAsync(db, Id(1), 2, 1))
                    + ", of the debit row: " + await Attempt.DeleteAsync(() => LedgerOrm.DeleteAsync(db, Id(1), 1, 1)));
                var staleDebit = new LedgerDebit { Tenant = Id(1), No = 1, Rev = 1, Text = "stale", Cents = 1 };
                lines.Add("ledger variant stale update: "
                    + await Attempt.UpdateAsync(() => LedgerDebitOrm.UpdateAsync(db, staleDebit))
                    + ", entity v" + staleDebit.Rev);
                var wrong = new LedgerRefund { Tenant = Id(1), No = 1, Rev = debit.Rev, Text = "hijack", Reason = "x" };
                lines.Add("ledger wrong-variant update: "
                    + await Attempt.UpdateAsync(() => LedgerRefundOrm.UpdateAsync(db, wrong))
                    + ", entity v" + wrong.Rev);
                var d = await LedgerDebitOrm.GetAsync(db, Id(1), 1);
                var f = await LedgerRefundOrm.GetAsync(db, Id(1), 2);
                lines.Add("ledger rows after: debit " + d?.Text + " v" + d?.Rev + ", refund " + f?.Text + " v" + f?.Rev
                    + ", count " + await LedgerOrm.Query(db).CountAsync());
            }

            private static async Task InheritedAsync(OrmContext db, List<string> lines)
            {
                var savings = new AccountSavings { Id = Id(1), Owner = "s", Rate = 2 };
                var checking = new AccountChecking { Id = Id(2), Owner = "c", Fee = 7 };
                await AccountSavingsOrm.InsertAsync(db, savings);
                await AccountOrm.InsertAsync(db, checking);
                savings.Owner = "s2";
                await AccountSavingsOrm.UpdateAsync(db, savings);
                checking.Owner = "c2";
                await AccountOrm.UpdateAsync(db, checking);

                var staleChecking = new AccountChecking { Id = Id(2), Rev = 1, Owner = "stale", Fee = 0 };
                lines.Add("account root stale update: "
                    + await Attempt.UpdateAsync(() => AccountOrm.UpdateAsync(db, staleChecking))
                    + ", entity v" + staleChecking.Rev);
                lines.Add("account root stale delete: "
                    + await Attempt.DeleteAsync(() => AccountOrm.DeleteAsync(db, Id(2), 1))
                    + ", of the savings row: " + await Attempt.DeleteAsync(() => AccountOrm.DeleteAsync(db, Id(1), 1)));
                var staleSavings = new AccountSavings { Id = Id(1), Rev = 1, Owner = "stale", Rate = 0 };
                lines.Add("account variant stale update: "
                    + await Attempt.UpdateAsync(() => AccountSavingsOrm.UpdateAsync(db, staleSavings))
                    + ", entity v" + staleSavings.Rev);
                var wrong = new AccountChecking { Id = Id(1), Rev = savings.Rev, Owner = "hijack", Fee = 9 };
                lines.Add("account wrong-variant update: "
                    + await Attempt.UpdateAsync(() => AccountCheckingOrm.UpdateAsync(db, wrong))
                    + ", entity v" + wrong.Rev);
                var s = await AccountSavingsOrm.GetAsync(db, Id(1));
                var c = await AccountCheckingOrm.GetAsync(db, Id(2));
                lines.Add("account rows after: savings " + s?.Owner + " v" + s?.Rev
                    + ", checking " + c?.Owner + " v" + c?.Rev + ", count " + await AccountOrm.Query(db).CountAsync());
            }

            private static async Task StringAsync(OrmContext db, List<string> lines)
            {
                var gold = new BadgeGold { Code = "g1", Title = "g", Stars = 3 };
                var silver = new BadgeSilver { Code = "s1", Title = "s", Motto = "m" };
                await BadgeGoldOrm.InsertAsync(db, gold);
                await BadgeOrm.InsertAsync(db, silver);
                gold.Title = "g2";
                await BadgeGoldOrm.UpdateAsync(db, gold);
                silver.Title = "s2";
                await BadgeOrm.UpdateAsync(db, silver);

                var staleSilver = new BadgeSilver { Code = "s1", Rev = 1, Title = "stale", Motto = "x" };
                lines.Add("badge root stale update: "
                    + await Attempt.UpdateAsync(() => BadgeOrm.UpdateAsync(db, staleSilver))
                    + ", entity v" + staleSilver.Rev);
                lines.Add("badge root stale delete: "
                    + await Attempt.DeleteAsync(() => BadgeOrm.DeleteAsync(db, "s1", 1))
                    + ", of the gold row: " + await Attempt.DeleteAsync(() => BadgeOrm.DeleteAsync(db, "g1", 1)));
                var staleGold = new BadgeGold { Code = "g1", Rev = 1, Title = "stale", Stars = 0 };
                lines.Add("badge variant stale update: "
                    + await Attempt.UpdateAsync(() => BadgeGoldOrm.UpdateAsync(db, staleGold))
                    + ", entity v" + staleGold.Rev);
                var wrong = new BadgeSilver { Code = "g1", Rev = gold.Rev, Title = "hijack", Motto = "x" };
                lines.Add("badge wrong-variant update: "
                    + await Attempt.UpdateAsync(() => BadgeSilverOrm.UpdateAsync(db, wrong))
                    + ", entity v" + wrong.Rev);
                lines.Add("badge near keys: " + (await BadgeGoldOrm.GetAsync(db, "G1") is null ? "none" : "found")
                    + ", " + (await BadgeGoldOrm.GetAsync(db, "g1 ") is null ? "none" : "found")
                    + ", " + (await BadgeGoldOrm.GetAsync(db, "g_") is null ? "none" : "found")
                    + ", " + (await BadgeGoldOrm.GetAsync(db, "g%") is null ? "none" : "found"));
                var g = await BadgeGoldOrm.GetAsync(db, "g1");
                var s = await BadgeSilverOrm.GetAsync(db, "s1");
                lines.Add("badge rows after: gold " + g?.Title + " v" + g?.Rev + ", silver " + s?.Title + " v" + s?.Rev
                    + ", count " + await BadgeOrm.Query(db).CountAsync());
            }
        }

        public static class DuplicateKeyScenario
        {
            private static Guid Id(int n) => new Guid(n, 0, 0, new byte[8]);

            public static async Task<IReadOnlyList<string>> RunAsync(OrmContext db)
            {
                var lines = new List<string>();

                await ChargeOrm.InsertAsync(db, new Charge { Tenant = Id(1), No = 1, Text = "c", Cents = 1 });
                lines.Add("two parts: other variant "
                    + await DeltaProbe.KindAsync(() => CreditOrm.InsertAsync(db,
                        new Credit { Tenant = Id(1), No = 1, Text = "k", Reason = "r" }))
                    + ", same variant "
                    + await DeltaProbe.KindAsync(() => ChargeOrm.InsertAsync(db,
                        new Charge { Tenant = Id(1), No = 1, Text = "c", Cents = 2 }))
                    + ", other number " + await DeltaProbe.KindAsync(() => CreditOrm.InsertAsync(db,
                        new Credit { Tenant = Id(1), No = 2, Text = "k", Reason = "r" }))
                    + ", other tenant " + await DeltaProbe.KindAsync(() => CreditOrm.InsertAsync(db,
                        new Credit { Tenant = Id(2), No = 1, Text = "k", Reason = "r" }))
                    + ", rows " + await LineOrm.Query(db).CountAsync());

                await ShelfBookOrm.InsertAsync(db,
                    new ShelfBook { Tenant = Id(1), Year = 2020, Code = "x", Label = "b", Pages = 1 });
                lines.Add("three parts: other variant "
                    + await DeltaProbe.KindAsync(() => ShelfTapeOrm.InsertAsync(db,
                        new ShelfTape { Tenant = Id(1), Year = 2020, Code = "x", Label = "t", Minutes = 1 }))
                    + ", same variant "
                    + await DeltaProbe.KindAsync(() => ShelfBookOrm.InsertAsync(db,
                        new ShelfBook { Tenant = Id(1), Year = 2020, Code = "x", Label = "b", Pages = 2 }))
                    + ", other code " + await DeltaProbe.KindAsync(() => ShelfTapeOrm.InsertAsync(db,
                        new ShelfTape { Tenant = Id(1), Year = 2020, Code = "y", Label = "t", Minutes = 1 }))
                    + ", rows " + await ShelfOrm.Query(db).CountAsync());

                await CrateFoodOrm.InsertAsync(db,
                    new CrateFood { Tenant = Id(1), Year = 2020, Code = "x", Seq = 5, Label = "f", Kilos = 1 });
                lines.Add("four parts: other variant "
                    + await DeltaProbe.KindAsync(() => CrateToolOrm.InsertAsync(db,
                        new CrateTool { Tenant = Id(1), Year = 2020, Code = "x", Seq = 5, Label = "t", Items = 1 }))
                    + ", same variant "
                    + await DeltaProbe.KindAsync(() => CrateFoodOrm.InsertAsync(db,
                        new CrateFood { Tenant = Id(1), Year = 2020, Code = "x", Seq = 5, Label = "f", Kilos = 2 }))
                    + ", other sequence " + await DeltaProbe.KindAsync(() => CrateToolOrm.InsertAsync(db,
                        new CrateTool { Tenant = Id(1), Year = 2020, Code = "x", Seq = 6, Label = "t", Items = 1 }))
                    + ", rows " + await CrateOrm.Query(db).CountAsync());

                await LedgerDebitOrm.InsertAsync(db, new LedgerDebit { Tenant = Id(1), No = 1, Text = "d", Cents = 1 });
                lines.Add("two parts with a version: other variant "
                    + await DeltaProbe.KindAsync(() => LedgerRefundOrm.InsertAsync(db,
                        new LedgerRefund { Tenant = Id(1), No = 1, Text = "f", Reason = "r" }))
                    + ", other number " + await DeltaProbe.KindAsync(() => LedgerRefundOrm.InsertAsync(db,
                        new LedgerRefund { Tenant = Id(1), No = 2, Text = "f", Reason = "r" }))
                    + ", rows " + await LedgerOrm.Query(db).CountAsync());
                return lines;
            }
        }

        public static class RootRowRefusalScenario
        {
            private static Guid Id(int n) => new Guid(n, 0, 0, new byte[8]);

            public static async Task<IReadOnlyList<string>> RunAsync(OrmContext db)
            {
                var lines = new List<string>();
                await MemoOrm.InsertAsync(db, new Memo { Id = Id(1), Title = "m", Author = "a" });
                await NoteOrm.InsertAsync(db, new Note { Id = Id(2), Title = "n", Pages = 3 });

                lines.Add("versioned root upsert of a new key: " + await DeltaProbe.RefusedAsync(
                    () => DocOrm.Query(db).UpsertAsync(
                        new Row<Doc>().With(x => x.Id, Id(5)).With(x => x.Title, "r").With(x => x.Rev, 1L),
                        [x => x.Id], OnConflict.DoUpdate, [UpsertSet<Doc>.Inserted(x => x.Title)], [x => x.Title])));
                lines.Add("versioned root upsert of an existing key: " + await DeltaProbe.RefusedAsync(
                    () => DocOrm.Query(db).UpsertAsync(
                        new Row<Doc>().With(x => x.Id, Id(1)).With(x => x.Title, "r").With(x => x.Rev, 1L),
                        [x => x.Id], OnConflict.DoUpdate, [UpsertSet<Doc>.Inserted(x => x.Title)], [x => x.Title])));
                lines.Add("versioned root bulk insert: " + await DeltaProbe.RefusedAsync(
                    () => DocOrm.Query(db).InsertManyAsync(
                        [new Row<Doc>().With(x => x.Id, Id(6)).With(x => x.Title, "r").With(x => x.Rev, 1L)])));
                var memo = await MemoOrm.GetAsync(db, Id(1));
                lines.Add("versioned rows: " + await DocOrm.Query(db).CountAsync() + ", memo " + memo?.Title);

                await RackSmallOrm.InsertAsync(db, new RackSmall { Code = "c1", Title = "s", Slots = 2 });
                lines.Add("generated-key root upsert: " + await DeltaProbe.RefusedAsync(
                    () => RackOrm.Query(db).UpsertAsync(
                        new Row<Rack>().With(x => x.Code, "c2").With(x => x.Title, "r"),
                        [x => x.Code], OnConflict.DoUpdate, [UpsertSet<Rack>.Inserted(x => x.Title)], [x => x.Title])));
                lines.Add("generated-key root bulk insert: " + await DeltaProbe.RefusedAsync(
                    () => RackOrm.Query(db).InsertManyAsync(
                        [new Row<Rack>().With(x => x.Code, "c3").With(x => x.Title, "r")])));
                lines.Add("generated-key rows: " + await RackOrm.Query(db).CountAsync());
                return lines;
            }
        }

        public static class VariantInsertPathScenario
        {
            private static Guid Id(int n) => new Guid(n, 0, 0, new byte[8]);

            public static async Task<IReadOnlyList<string>> RunAsync(OrmContext db)
            {
                var lines = new List<string>();

                await MemoOrm.Query(db).UpsertAsync(
                    new Row<Memo>().With(x => x.Id, Id(3)).With(x => x.Title, "f").With(x => x.Author, "z")
                        .With(x => x.Rev, 5L),
                    [x => x.Id], OnConflict.DoUpdate, [UpsertSet<Memo>.Inserted(x => x.Title)], [x => x.Rev]);
                lines.Add("versioned upsert insert: " + await WhereAsync(db, Id(3)));

                var memos = await MemoOrm.Query(db).InsertManyAsync(
                [
                    new Row<Memo>().With(x => x.Id, Id(4)).With(x => x.Title, "b1").With(x => x.Author, "y")
                        .With(x => x.Rev, 7L),
                    new Row<Memo>().With(x => x.Id, Id(5)).With(x => x.Title, "b2").With(x => x.Author, "x")
                        .With(x => x.Rev, 7L),
                ]);
                var notes = await NoteOrm.Query(db).InsertManyAsync(
                [
                    new Row<Note>().With(x => x.Id, Id(6)).With(x => x.Title, "n1").With(x => x.Pages, 2)
                        .With(x => x.Rev, 7L),
                ]);
                lines.Add("versioned bulk insert: " + memos + " memos and " + notes + " note written");
                lines.Add("versioned bulk rows: " + await WhereAsync(db, Id(4)) + "; " + await WhereAsync(db, Id(5))
                    + "; " + await WhereAsync(db, Id(6)));
                lines.Add("versioned counts: memos " + await MemoOrm.Query(db).CountAsync() + ", notes "
                    + await NoteOrm.Query(db).CountAsync() + ", all " + await DocOrm.Query(db).CountAsync());

                var stored = await DocOrm.GetAsync(db, Id(3));
                var bulk = await DocOrm.GetAsync(db, Id(4));
                lines.Add("obs: the version of an upserted new row is " + stored?.Rev + ", of a bulk inserted one "
                    + bulk?.Rev);

                await RackSmallOrm.Query(db).UpsertAsync(
                    new Row<RackSmall>().With(x => x.Code, "c3").With(x => x.Title, "n").With(x => x.Slots, 4),
                    [x => x.Code], OnConflict.DoUpdate, [UpsertSet<RackSmall>.Inserted(x => x.Title)], [x => x.Id]);
                var racks = await RackLargeOrm.Query(db).InsertManyAsync(
                [
                    new Row<RackLarge>().With(x => x.Code, "c4").With(x => x.Title, "l1").With(x => x.Bays, 2),
                    new Row<RackLarge>().With(x => x.Code, "c5").With(x => x.Title, "l2").With(x => x.Bays, 3),
                ]);
                var kinds = (await RackOrm.Query(db).OrderBy(x => x.Code).ToListAsync()).Select(r => r.GetType().Name);
                lines.Add("generated-key upsert insert and bulk insert: small "
                    + await RackSmallOrm.Query(db).CountAsync() + ", large "
                    + await RackLargeOrm.Query(db).CountAsync() + " (" + racks + " bulk), all "
                    + await RackOrm.Query(db).CountAsync() + ", kinds " + string.Join(",", kinds));
                lines.Add("generated-key upserted row: small "
                    + await RackSmallOrm.Query(db).Where(x => x.Code == "c3").CountAsync() + ", large "
                    + await RackLargeOrm.Query(db).Where(x => x.Code == "c3").CountAsync());
                return lines;
            }

            // The row of one key as the root, the memo's and the note's repository read it.
            private static async Task<string> WhereAsync(OrmContext db, Guid id)
            {
                var root = await DocOrm.GetAsync(db, id);
                var asMemo = await MemoOrm.GetAsync(db, id);
                var asNote = await NoteOrm.GetAsync(db, id);
                var shown = root switch
                {
                    Memo m => "memo " + m.Title + " " + m.Author,
                    Note n => "note " + n.Title + " " + n.Pages,
                    _ => "none",
                };
                return shown + " (as memo " + (asMemo is null ? "none" : "found") + ", as note "
                    + (asNote is null ? "none" : "found") + ")";
            }
        }
        """;
}
