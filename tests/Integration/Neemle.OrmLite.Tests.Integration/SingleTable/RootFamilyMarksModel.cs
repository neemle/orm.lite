namespace Neemle.OrmLite.Tests.Integration.SingleTable;

// ORML-521: the root write marks of a single-table family COMBINED (the families of RootFamilyFixture carry one
// mark each): [Version] with a generated key, with a composite key, with marks inherited from an abstract base of
// the root, and with a string key. Declarations only, appended to the one fixture compile by
// RootFamilyFixture.Model() so the load count does not grow; the text starts with a newline because the raw string
// it follows ends without one. Each scenario returns the lines the matching test lists by hand from
// docs/entities.md ("A family's [Version], its generated key and its composite key").
internal static class RootFamilyMarksModel
{
    internal const string Text = """

        public static class Attempt
        {
            public static async Task<string> UpdateAsync(Func<Task> write)
            {
                try { await write(); return "ok"; }
                catch (OptimisticConcurrencyException) { return "concurrency"; }
            }

            public static async Task<string> DeleteAsync(Func<Task<int>> write)
            {
                try { return "ok " + await write(); }
                catch (OptimisticConcurrencyException) { return "concurrency"; }
            }
        }

        [SingleTable("m521_parcels", "kind")]
        public abstract class Parcel
        {
            [Key, DatabaseGenerated] public long Id { get; set; }
            [Version] public long Rev { get; set; }
            public string Title { get; set; } = "";
        }

        [Variant("air")] public sealed class ParcelAir : Parcel { public int Legs { get; set; } }

        [Variant("road")] public sealed class ParcelRoad : Parcel { public int Km { get; set; } }

        public static class GeneratedVersionScenario
        {
            private static string Show(Parcel? p) => p switch
            {
                ParcelAir a => "air " + a.Title + " " + a.Legs + " v" + a.Rev,
                ParcelRoad r => "road " + r.Title + " " + r.Km + " v" + r.Rev,
                _ => "none",
            };

            public static async Task<IReadOnlyList<string>> RunAsync(OrmContext db)
            {
                var lines = new List<string>();
                var air = new ParcelAir { Rev = 41, Title = "a", Legs = 3 };
                var road = new ParcelRoad { Title = "r", Km = 5 };
                await ParcelAirOrm.InsertAsync(db, air);
                await ParcelOrm.InsertAsync(db, road);
                lines.Add("insert: air v" + air.Rev + " key " + (air.Id > 0) + ", road v" + road.Rev + " key "
                    + (road.Id > air.Id));

                air.Title = "a2";
                await ParcelAirOrm.UpdateAsync(db, air);
                road.Title = "r2";
                await ParcelOrm.UpdateAsync(db, road);
                lines.Add("update: air v" + air.Rev + ", road v" + road.Rev);

                lines.Add("air get: " + Show(await ParcelAirOrm.GetAsync(db, air.Id)));
                lines.Add("road get of the air key: " + Show(await ParcelRoadOrm.GetAsync(db, air.Id)));
                lines.Add("root get of the air key: " + Show(await ParcelOrm.GetAsync(db, air.Id)));

                var stale = new ParcelAir { Id = air.Id, Rev = 1, Title = "stale", Legs = 0 };
                lines.Add("stale update: " + await Attempt.UpdateAsync(() => ParcelAirOrm.UpdateAsync(db, stale)));
                lines.Add("stale delete: " + await Attempt.DeleteAsync(() => ParcelAirOrm.DeleteAsync(db, air.Id, 1)));
                lines.Add("absent update: "
                    + await Attempt.UpdateAsync(() => ParcelAirOrm.UpdateAsync(db,
                        new ParcelAir { Id = 9999, Rev = 1 })));
                lines.Add("absent delete: " + await Attempt.DeleteAsync(() => ParcelAirOrm.DeleteAsync(db, 9999, 1)));

                var wrong = new ParcelRoad { Id = air.Id, Rev = air.Rev, Title = "hijack", Km = 9 };
                lines.Add("wrong-variant update: "
                    + await Attempt.UpdateAsync(() => ParcelRoadOrm.UpdateAsync(db, wrong)));
                lines.Add("wrong-variant root update: "
                    + await Attempt.UpdateAsync(() => ParcelOrm.UpdateAsync(db, wrong)));
                lines.Add("wrong-variant delete: "
                    + await Attempt.DeleteAsync(() => ParcelRoadOrm.DeleteAsync(db, air.Id, air.Rev)));
                lines.Add("air after the refused writes: " + Show(await ParcelAirOrm.GetAsync(db, air.Id)));
                lines.Add("road after the refused writes: " + Show(await ParcelOrm.GetAsync(db, road.Id)));

                lines.Add("air delete: "
                    + await Attempt.DeleteAsync(() => ParcelAirOrm.DeleteAsync(db, air.Id, air.Rev)));
                lines.Add("left: " + await ParcelOrm.Query(db).CountAsync() + ", "
                    + Show(await ParcelOrm.GetAsync(db, road.Id)));
                lines.Add("root delete of the road: "
                    + await Attempt.DeleteAsync(() => ParcelOrm.DeleteAsync(db, road.Id, road.Rev)));
                lines.Add("left: " + await ParcelOrm.Query(db).CountAsync());
                return lines;
            }
        }

        [SingleTable("m521_ledger", "kind")]
        public abstract class Ledger
        {
            [Key(Order = 1)] public Guid Tenant { get; set; }
            [Key(Order = 2)] public int No { get; set; }
            [Version] public long Rev { get; set; }
            public string Text { get; set; } = "";
        }

        [Variant("debit")] public sealed class LedgerDebit : Ledger { public int Cents { get; set; } }

        [Variant("refund")] public sealed class LedgerRefund : Ledger { public string Reason { get; set; } = ""; }

        public static class CompositeVersionScenario
        {
            private static Guid Id(int n) => new Guid(n, 0, 0, new byte[8]);

            private static string Show(Ledger? l) => l switch
            {
                LedgerDebit d => "debit " + d.No + " " + d.Text + " " + d.Cents + " v" + d.Rev,
                LedgerRefund r => "refund " + r.No + " " + r.Text + " " + r.Reason + " v" + r.Rev,
                _ => "none",
            };

            public static async Task<IReadOnlyList<string>> RunAsync(OrmContext db)
            {
                var lines = new List<string>();
                var debit = new LedgerDebit { Tenant = Id(1), No = 1, Rev = 41, Text = "d", Cents = 500 };
                var refund = new LedgerRefund { Tenant = Id(1), No = 2, Text = "f", Reason = "late" };
                await LedgerDebitOrm.InsertAsync(db, debit);
                await LedgerOrm.InsertAsync(db, refund);
                lines.Add("insert: debit v" + debit.Rev + ", refund v" + refund.Rev);

                debit.Text = "d2";
                await LedgerDebitOrm.UpdateAsync(db, debit);
                refund.Text = "f2";
                await LedgerOrm.UpdateAsync(db, refund);
                lines.Add("update: debit v" + debit.Rev + ", refund v" + refund.Rev);

                lines.Add("root read: " + Show(await LedgerOrm.GetAsync(db, Id(1), 1)) + ", "
                    + Show(await LedgerOrm.GetAsync(db, Id(1), 2)));
                lines.Add("own get: " + Show(await LedgerDebitOrm.GetAsync(db, Id(1), 1)) + ", "
                    + Show(await LedgerRefundOrm.GetAsync(db, Id(1), 2)));
                lines.Add("wrong-variant get: " + Show(await LedgerRefundOrm.GetAsync(db, Id(1), 1))
                    + ", " + Show(await LedgerDebitOrm.GetAsync(db, Id(1), 2)));
                lines.Add("one correct part: " + Show(await LedgerDebitOrm.GetAsync(db, Id(1), 2))
                    + ", " + Show(await LedgerDebitOrm.GetAsync(db, Id(2), 1)));

                var stale = new LedgerDebit { Tenant = Id(1), No = 1, Rev = 1, Text = "stale", Cents = 1 };
                lines.Add("stale update: " + await Attempt.UpdateAsync(() => LedgerDebitOrm.UpdateAsync(db, stale)));
                lines.Add("stale delete: "
                    + await Attempt.DeleteAsync(() => LedgerDebitOrm.DeleteAsync(db, Id(1), 1, 1)));

                var wrong = new LedgerRefund { Tenant = Id(1), No = 1, Rev = debit.Rev, Text = "hijack", Reason = "x" };
                lines.Add("wrong-variant update: "
                    + await Attempt.UpdateAsync(() => LedgerRefundOrm.UpdateAsync(db, wrong))
                    + ", root wrong update: " + await Attempt.UpdateAsync(() => LedgerOrm.UpdateAsync(db, wrong)));
                lines.Add("wrong-variant delete: "
                    + await Attempt.DeleteAsync(() => LedgerRefundOrm.DeleteAsync(db, Id(1), 1, debit.Rev)));
                lines.Add("one-part update: "
                    + await Attempt.UpdateAsync(() => LedgerDebitOrm.UpdateAsync(db,
                        new LedgerDebit { Tenant = Id(2), No = 1, Rev = debit.Rev, Text = "other", Cents = 1 }))
                    + ", "
                    + await Attempt.UpdateAsync(() => LedgerDebitOrm.UpdateAsync(db,
                        new LedgerDebit { Tenant = Id(1), No = 3, Rev = debit.Rev, Text = "other", Cents = 1 })));
                lines.Add("one-part delete: "
                    + await Attempt.DeleteAsync(() => LedgerDebitOrm.DeleteAsync(db, Id(2), 1, debit.Rev))
                    + ", " + await Attempt.DeleteAsync(() => LedgerDebitOrm.DeleteAsync(db, Id(1), 3, debit.Rev)));
                lines.Add("after the refused writes: " + Show(await LedgerOrm.GetAsync(db, Id(1), 1))
                    + ", " + Show(await LedgerOrm.GetAsync(db, Id(1), 2)));

                lines.Add("debit delete: "
                    + await Attempt.DeleteAsync(() => LedgerDebitOrm.DeleteAsync(db, Id(1), 1, debit.Rev))
                    + ", left: " + await LedgerOrm.Query(db).CountAsync() + " "
                        + Show(await LedgerOrm.GetAsync(db, Id(1), 2)));
                lines.Add("root delete of the refund: "
                    + await Attempt.DeleteAsync(() => LedgerOrm.DeleteAsync(db, Id(1), 2, refund.Rev))
                    + ", left: " + await LedgerOrm.Query(db).CountAsync());
                return lines;
            }
        }

        public abstract class Audited
        {
            [Key] public Guid Id { get; set; }
            [Version] public long Rev { get; set; }
        }

        [SingleTable("m521_accounts", "kind")]
        public abstract class Account : Audited
        {
            public string Owner { get; set; } = "";
        }

        [Variant("savings")] public sealed class AccountSavings : Account { public int Rate { get; set; } }

        [Variant("checking")] public sealed class AccountChecking : Account { public int Fee { get; set; } }

        public static class InheritedMarksScenario
        {
            private static Guid Id(int n) => new Guid(n, 0, 0, new byte[8]);

            private static string Show(Account? a) => a switch
            {
                AccountSavings s => "savings " + s.Owner + " " + s.Rate + " v" + s.Rev,
                AccountChecking c => "checking " + c.Owner + " " + c.Fee + " v" + c.Rev,
                _ => "none",
            };

            public static async Task<IReadOnlyList<string>> RunAsync(OrmContext db)
            {
                var lines = new List<string>();
                var savings = new AccountSavings { Id = Id(1), Rev = 41, Owner = "s", Rate = 2 };
                var checking = new AccountChecking { Id = Id(2), Owner = "c", Fee = 7 };
                await AccountSavingsOrm.InsertAsync(db, savings);
                await AccountOrm.InsertAsync(db, checking);
                lines.Add("insert: savings v" + savings.Rev + ", checking v" + checking.Rev);

                savings.Owner = "s2";
                await AccountSavingsOrm.UpdateAsync(db, savings);
                checking.Owner = "c2";
                await AccountOrm.UpdateAsync(db, checking);
                lines.Add("update: savings v" + savings.Rev + ", checking v" + checking.Rev);

                lines.Add("savings get: " + Show(await AccountSavingsOrm.GetAsync(db, Id(1))));
                lines.Add("checking get of the savings key: " + Show(await AccountCheckingOrm.GetAsync(db, Id(1))));
                lines.Add("root get of the savings key: " + Show(await AccountOrm.GetAsync(db, Id(1))));

                var stale = new AccountSavings { Id = Id(1), Rev = 1, Owner = "stale", Rate = 0 };
                lines.Add("stale update: " + await Attempt.UpdateAsync(() => AccountSavingsOrm.UpdateAsync(db, stale)));
                lines.Add("stale delete: "
                    + await Attempt.DeleteAsync(() => AccountSavingsOrm.DeleteAsync(db, Id(1), 1)));
                lines.Add("absent update: "
                    + await Attempt.UpdateAsync(() => AccountSavingsOrm.UpdateAsync(db,
                        new AccountSavings { Id = Id(99), Rev = 1 })));
                lines.Add("absent delete: "
                    + await Attempt.DeleteAsync(() => AccountSavingsOrm.DeleteAsync(db, Id(99), 1)));

                var wrong = new AccountChecking { Id = Id(1), Rev = savings.Rev, Owner = "hijack", Fee = 9 };
                lines.Add("wrong-variant update: "
                    + await Attempt.UpdateAsync(() => AccountCheckingOrm.UpdateAsync(db, wrong)));
                lines.Add("wrong-variant root update: "
                    + await Attempt.UpdateAsync(() => AccountOrm.UpdateAsync(db, wrong)));
                lines.Add("wrong-variant delete: "
                    + await Attempt.DeleteAsync(() => AccountCheckingOrm.DeleteAsync(db, Id(1), savings.Rev)));
                lines.Add("savings after the refused writes: " + Show(await AccountSavingsOrm.GetAsync(db, Id(1))));
                lines.Add("checking after the refused writes: " + Show(await AccountOrm.GetAsync(db, Id(2))));

                lines.Add("savings delete: "
                    + await Attempt.DeleteAsync(() => AccountSavingsOrm.DeleteAsync(db, Id(1), savings.Rev)));
                lines.Add("left: " + await AccountOrm.Query(db).CountAsync() + ", "
                    + Show(await AccountOrm.GetAsync(db, Id(2))));
                lines.Add("root delete of the checking: "
                    + await Attempt.DeleteAsync(() => AccountOrm.DeleteAsync(db, Id(2), checking.Rev)));
                lines.Add("left: " + await AccountOrm.Query(db).CountAsync());
                return lines;
            }
        }

        [SingleTable("m521_badges", "kind")]
        public abstract class Badge
        {
            [Key] public string Code { get; set; } = "";
            [Version] public long Rev { get; set; }
            public string Title { get; set; } = "";
        }

        [Variant("gold")] public sealed class BadgeGold : Badge { public int Stars { get; set; } }

        [Variant("silver")] public sealed class BadgeSilver : Badge { public string Motto { get; set; } = ""; }

        public static class StringKeyVersionScenario
        {
            private static string Show(Badge? b) => b switch
            {
                BadgeGold g => "gold " + g.Title + " " + g.Stars + " v" + g.Rev,
                BadgeSilver s => "silver " + s.Title + " " + s.Motto + " v" + s.Rev,
                _ => "none",
            };

            public static async Task<IReadOnlyList<string>> RunAsync(OrmContext db)
            {
                var lines = new List<string>();
                var gold = new BadgeGold { Code = "g1", Rev = 41, Title = "g", Stars = 3 };
                var silver = new BadgeSilver { Code = "s1", Title = "s", Motto = "m" };
                await BadgeGoldOrm.InsertAsync(db, gold);
                await BadgeOrm.InsertAsync(db, silver);
                lines.Add("insert: gold v" + gold.Rev + ", silver v" + silver.Rev);

                gold.Title = "g2";
                await BadgeGoldOrm.UpdateAsync(db, gold);
                silver.Title = "s2";
                await BadgeOrm.UpdateAsync(db, silver);
                lines.Add("update: gold v" + gold.Rev + ", silver v" + silver.Rev);

                lines.Add("gold get: " + Show(await BadgeGoldOrm.GetAsync(db, "g1")));
                lines.Add("silver get of the gold key: " + Show(await BadgeSilverOrm.GetAsync(db, "g1")));
                lines.Add("root get of the gold key: " + Show(await BadgeOrm.GetAsync(db, "g1")));

                var stale = new BadgeGold { Code = "g1", Rev = 1, Title = "stale", Stars = 0 };
                lines.Add("stale update: " + await Attempt.UpdateAsync(() => BadgeGoldOrm.UpdateAsync(db, stale)));
                lines.Add("stale delete: " + await Attempt.DeleteAsync(() => BadgeGoldOrm.DeleteAsync(db, "g1", 1)));
                lines.Add("absent update: "
                    + await Attempt.UpdateAsync(() => BadgeGoldOrm.UpdateAsync(db,
                        new BadgeGold { Code = "none", Rev = 1 })));
                lines.Add("absent delete: " + await Attempt.DeleteAsync(() => BadgeGoldOrm.DeleteAsync(db, "none", 1)));

                var wrong = new BadgeSilver { Code = "g1", Rev = gold.Rev, Title = "hijack", Motto = "x" };
                lines.Add("wrong-variant update: "
                    + await Attempt.UpdateAsync(() => BadgeSilverOrm.UpdateAsync(db, wrong)));
                lines.Add("wrong-variant root update: "
                    + await Attempt.UpdateAsync(() => BadgeOrm.UpdateAsync(db, wrong)));
                lines.Add("wrong-variant delete: "
                    + await Attempt.DeleteAsync(() => BadgeSilverOrm.DeleteAsync(db, "g1", gold.Rev)));
                lines.Add("gold after the refused writes: " + Show(await BadgeGoldOrm.GetAsync(db, "g1")));
                lines.Add("silver after the refused writes: " + Show(await BadgeOrm.GetAsync(db, "s1")));

                lines.Add("gold delete: "
                    + await Attempt.DeleteAsync(() => BadgeGoldOrm.DeleteAsync(db, "g1", gold.Rev)));
                lines.Add("left: " + await BadgeOrm.Query(db).CountAsync() + ", "
                    + Show(await BadgeOrm.GetAsync(db, "s1")));
                lines.Add("root delete of the silver: "
                    + await Attempt.DeleteAsync(() => BadgeOrm.DeleteAsync(db, "s1", silver.Rev)));
                lines.Add("left: " + await BadgeOrm.Query(db).CountAsync());
                return lines;
            }
        }
        """;
}
