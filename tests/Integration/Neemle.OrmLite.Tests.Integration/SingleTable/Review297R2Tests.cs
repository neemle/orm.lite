using Neemle.OrmLite.Tests.Integration.Mapping;
using Xunit;
using Xunit.Abstractions;

namespace Neemle.OrmLite.Tests.Integration.SingleTable;

// REVIEWER SOURCE (ORML-297, FULL, round 2). Abuse cases against the write paths of single-table variants over the three
// root write shapes (a root [Version], a root generated key, a root composite key) and over a discriminator value that is
// an SQL payload, on SQLite and PostgreSQL. Every scenario returns the list of its predictions that did not hold; the test
// asserts that list empty.
public sealed class Review297R2Tests(ITestOutputHelper output)
{
    private static readonly MappingGenerator Fixture = MappingGenerator.Run(Model());

    [Theory(DisplayName = "R2 abuse of variant query writes (update, delete, bulk insert, upsert) through the wrong variant, on a versioned, a generated-key and a composite-key family, and a hostile discriminator value")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task Wrong_variant_writes_and_a_hostile_discriminator(string provider)
    {
        await using var engine = await MappingEngine.OpenAsync(provider);
        var assembly = await Fixture.MigrateAsync(engine.Db);
        var problems = new List<string>();
        foreach (var scenario in new[] { "VersionedScenario", "KeyScenario", "CompositeScenario", "OddScenario" })
        {
            try
            {
                var run = assembly.GetType("Fixture." + scenario, throwOnError: true)!.GetMethod("RunAsync")!;
                var lines = await (Task<IReadOnlyList<string>>)run.Invoke(null, [engine.Db])!;
                foreach (var line in lines) output.WriteLine(scenario + ": " + line);
                problems.AddRange(lines.Where(l => l.StartsWith("PROBLEM", StringComparison.Ordinal)).Select(l => scenario + " " + l));
            }
            catch (Exception e)
            {
                problems.Add(scenario + " PROBLEM threw " + (e.InnerException ?? e));
            }
        }

        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    private static string Model() => """
        using System.Collections.Generic;
        using System.Linq;
        using System.Threading.Tasks;
        using Neemle.OrmLite.Generated;

        public static class Probe
        {
            public static Guid Id(int n) => new Guid(n, 0, 0, new byte[8]);

            public static async Task<string> Try(Func<Task> write)
            {
                try { await write(); return "ok"; }
                catch (Exception e) { return "threw " + e.GetType().Name; }
            }

            public static void Expect(List<string> lines, bool ok, string what, object? seen = null)
            {
                lines.Add(ok ? "ok " + what : "PROBLEM " + what + " (saw " + seen + ")");
            }
        }

        [SingleTable("m297r2_docs", "kind")]
        public abstract class Doc
        {
            [Key] public Guid Id { get; set; }
            [Version] public long Rev { get; set; }
            public string Title { get; set; } = "";
        }

        [Variant("memo")] public sealed class Memo : Doc { public string Author { get; set; } = ""; }

        [Variant("note")] public sealed class Note : Doc { public int Pages { get; set; } }

        public static class VersionedScenario
        {
            public static async Task<IReadOnlyList<string>> RunAsync(OrmContext db)
            {
                var l = new List<string>();
                var k1 = Probe.Id(1);
                var k2 = Probe.Id(2);
                await MemoOrm.InsertAsync(db, new Memo { Id = k1, Title = "m", Author = "a" });
                await NoteOrm.InsertAsync(db, new Note { Id = k2, Title = "n", Pages = 3 });

                var updated = await NoteOrm.Query(db).Where(x => x.Id == k1).Set(x => x.Title, "hijack").UpdateAsync();
                Probe.Expect(l, updated == 0, "wrong-variant query update touches 0 rows", updated);
                var deleted = await NoteOrm.Query(db).Where(x => x.Id == k1).DeleteAsync();
                Probe.Expect(l, deleted == 0, "wrong-variant query delete removes 0 rows", deleted);

                var dup = await Probe.Try(() => NoteOrm.Query(db).InsertManyAsync(
                    [new Row<Note>().With(x => x.Id, k1).With(x => x.Title, "dup").With(x => x.Pages, 1)]));
                Probe.Expect(l, dup.StartsWith("threw", StringComparison.Ordinal), "wrong-variant bulk insert of a taken key throws", dup);

                var up = await Probe.Try(async () => await NoteOrm.Query(db).UpsertAsync(
                    new Row<Note>().With(x => x.Id, k1).With(x => x.Rev, 7L).With(x => x.Title, "hijack").With(x => x.Pages, 9),
                    [x => x.Id], OnConflict.DoUpdate, [UpsertSet<Note>.Inserted(x => x.Title)]));
                Probe.Expect(l, up == "ok", "wrong-variant upsert (DoUpdate) of a taken key does not throw", up);
                var nothing = await Probe.Try(async () => await NoteOrm.Query(db).UpsertAsync(
                    new Row<Note>().With(x => x.Id, k1).With(x => x.Title, "hijack").With(x => x.Pages, 9),
                    [x => x.Id], OnConflict.DoNothing));
                Probe.Expect(l, nothing == "ok", "wrong-variant upsert (DoNothing) of a taken key does not throw", nothing);

                var memo = await MemoOrm.GetAsync(db, k1);
                Probe.Expect(l, memo is { Title: "m", Author: "a", Rev: 1 }, "the memo row is untouched by every wrong-variant write",
                    memo is null ? "null" : memo.Title + "/" + memo.Author + "/v" + memo.Rev);
                Probe.Expect(l, await NoteOrm.GetAsync(db, k1) is null, "the memo key is still not a note");
                Probe.Expect(l, await DocOrm.Query(db).CountAsync() == 2, "two rows remain", await DocOrm.Query(db).CountAsync());

                var own = await NoteOrm.Query(db).Where(x => x.Id == k2).Set(x => x.Title, "n2").UpdateAsync();
                var note = await NoteOrm.GetAsync(db, k2);
                Probe.Expect(l, own == 1 && note is { Title: "n2", Rev: 1 }, "an own-variant query update writes its row and leaves the version alone (documented)",
                    own + "/" + note?.Title + "/v" + note?.Rev);
                var ownUp = await Probe.Try(async () => await NoteOrm.Query(db).UpsertAsync(
                    new Row<Note>().With(x => x.Id, k2).With(x => x.Rev, 5L).With(x => x.Title, "n3").With(x => x.Pages, 4),
                    [x => x.Id], OnConflict.DoUpdate, [UpsertSet<Note>.Inserted(x => x.Title)]));
                note = await NoteOrm.GetAsync(db, k2);
                Probe.Expect(l, ownUp == "ok" && note is { Title: "n3", Rev: 1, Pages: 3 }, "an own-variant upsert updates only what it sets",
                    ownUp + "/" + note?.Title + "/v" + note?.Rev + "/p" + note?.Pages);

                note!.Title = "n4";
                await NoteOrm.UpdateAsync(db, note);
                Probe.Expect(l, note.Rev == 2, "the entity update after the query writes advances the version once", note.Rev);

                var rootDeleted = await DocOrm.Query(db).Where(x => x.Id == k1).DeleteAsync();
                Probe.Expect(l, rootDeleted == 1, "a root query delete reaches a row of any kind (documented)", rootDeleted);
                return l;
            }
        }

        [SingleTable("m297r2_tk", "kind")]
        public abstract class Tk
        {
            [Key, DatabaseGenerated] public long Id { get; set; }
            public string Title { get; set; } = "";
        }

        [Variant("bug")] public sealed class Bug : Tk { public int Severity { get; set; } }

        [Variant("chore")] public sealed class Chore : Tk { public int Points { get; set; } }

        public static class KeyScenario
        {
            public static async Task<IReadOnlyList<string>> RunAsync(OrmContext db)
            {
                var l = new List<string>();
                var bug = new Bug { Title = "b1", Severity = 1 };
                var chore = new Chore { Title = "c1", Points = 1 };
                await BugOrm.InsertAsync(db, bug);
                await ChoreOrm.InsertAsync(db, chore);
                var bugId = bug.Id;

                var updated = await ChoreOrm.Query(db).Where(x => x.Id == bugId).Set(x => x.Title, "hijack").UpdateAsync();
                Probe.Expect(l, updated == 0, "wrong-variant query update touches 0 rows", updated);
                var deleted = await ChoreOrm.Query(db).Where(x => x.Id == bugId).DeleteAsync();
                Probe.Expect(l, deleted == 0, "wrong-variant query delete removes 0 rows", deleted);

                var many = await Probe.Try(() => BugOrm.Query(db).InsertManyAsync(
                    [new Row<Bug>().With(x => x.Title, "b2").With(x => x.Severity, 2), new Row<Bug>().With(x => x.Title, "b3").With(x => x.Severity, 3)]));
                Probe.Expect(l, many == "ok", "a variant bulk insert that leaves the generated key out is numbered by the database", many);
                Probe.Expect(l, await BugOrm.Query(db).CountAsync() == 3, "three bugs", await BugOrm.Query(db).CountAsync());
                Probe.Expect(l, await ChoreOrm.Query(db).CountAsync() == 1, "one chore", await ChoreOrm.Query(db).CountAsync());
                Probe.Expect(l, await TkOrm.Query(db).CountAsync() == 4, "four rows in all", await TkOrm.Query(db).CountAsync());

                var named = await Probe.Try(() => BugOrm.Query(db).InsertManyAsync([new Row<Bug>().With(x => x.Id, 99L).With(x => x.Title, "x")]));
                Probe.Expect(l, named == "threw ArgumentException", "a bulk insert row that names the generated key is refused", named);
                var namedUp = await Probe.Try(async () => await BugOrm.Query(db).UpsertAsync(
                    new Row<Bug>().With(x => x.Id, bugId).With(x => x.Title, "x"), [x => x.Id], OnConflict.DoUpdate));
                Probe.Expect(l, namedUp == "threw ArgumentException", "an upsert row that names the generated key is refused, whatever its kind", namedUp);
                var setKey = await Probe.Try(async () => await ChoreOrm.Query(db).Where(x => x.Title == "c1").Set(x => x.Id, 5L).UpdateAsync());
                Probe.Expect(l, setKey == "threw ArgumentException", "an assignment to the generated key is refused", setKey);

                var still = await BugOrm.GetAsync(db, bugId);
                Probe.Expect(l, still is { Title: "b1", Severity: 1 }, "the bug is untouched", still?.Title);
                Probe.Expect(l, await ChoreOrm.GetAsync(db, bugId) is null, "the bug's key is not a chore");
                return l;
            }
        }

        [SingleTable("m297r2_lines", "kind")]
        public abstract class Line
        {
            [Key(Order = 1)] public Guid Tenant { get; set; }
            [Key(Order = 2)] public int No { get; set; }
            public string Text { get; set; } = "";
        }

        [Variant("charge")] public sealed class Charge : Line { public int Cents { get; set; } }

        [Variant("credit")] public sealed class Credit : Line { public string Reason { get; set; } = ""; }

        public static class CompositeScenario
        {
            public static async Task<IReadOnlyList<string>> RunAsync(OrmContext db)
            {
                var l = new List<string>();
                var t = Probe.Id(1);
                await ChargeOrm.InsertAsync(db, new Charge { Tenant = t, No = 1, Text = "c", Cents = 500 });
                await CreditOrm.InsertAsync(db, new Credit { Tenant = t, No = 2, Text = "k", Reason = "late" });

                var deleted = await CreditOrm.Query(db).Where(x => x.Tenant == t && x.No == 1).DeleteAsync();
                Probe.Expect(l, deleted == 0, "wrong-variant query delete of a composite key removes 0 rows", deleted);
                var updated = await CreditOrm.Query(db).Where(x => x.Tenant == t && x.No == 1).Set(x => x.Text, "hijack").UpdateAsync();
                Probe.Expect(l, updated == 0, "wrong-variant query update of a composite key touches 0 rows", updated);

                var dup = await Probe.Try(() => CreditOrm.Query(db).InsertManyAsync(
                    [new Row<Credit>().With(x => x.Tenant, t).With(x => x.No, 1).With(x => x.Text, "dup").With(x => x.Reason, "r")]));
                Probe.Expect(l, dup.StartsWith("threw", StringComparison.Ordinal), "a wrong-variant bulk insert of a taken composite key throws", dup);
                var up = await Probe.Try(async () => await CreditOrm.Query(db).UpsertAsync(
                    new Row<Credit>().With(x => x.Tenant, t).With(x => x.No, 1).With(x => x.Text, "hijack").With(x => x.Reason, "r"),
                    [x => x.Tenant, x => x.No], OnConflict.DoUpdate, [UpsertSet<Credit>.Inserted(x => x.Text)]));
                Probe.Expect(l, up == "ok", "a wrong-variant upsert of a taken composite key does not throw", up);

                var charge = await ChargeOrm.GetAsync(db, t, 1);
                Probe.Expect(l, charge is { Text: "c", Cents: 500 }, "the charge is untouched", charge?.Text);
                Probe.Expect(l, await CreditOrm.GetAsync(db, t, 1) is null, "the charge's key is not a credit");
                Probe.Expect(l, await LineOrm.Query(db).CountAsync() == 2, "two rows remain", await LineOrm.Query(db).CountAsync());

                var own = await ChargeOrm.Query(db).Where(x => x.Tenant == t && x.No == 1).Set(x => x.Cents, 600).UpdateAsync();
                Probe.Expect(l, own == 1, "an own-variant query update writes its row", own);
                return l;
            }
        }

        [SingleTable("m297r2_odd", "kind")]
        public abstract class Odd
        {
            [Key] public Guid Id { get; set; }
            public string Name { get; set; } = "";
        }

        [Variant("o'brien'; DROP TABLE m297r2_odd; --")] public sealed class Quoted : Odd { public int A { get; set; } }

        [Variant("plain")] public sealed class Plain : Odd { public int B { get; set; } }

        public static class OddScenario
        {
            public static async Task<IReadOnlyList<string>> RunAsync(OrmContext db)
            {
                var l = new List<string>();
                var k1 = Probe.Id(1);
                var k2 = Probe.Id(2);
                await QuotedOrm.InsertAsync(db, new Quoted { Id = k1, Name = "q", A = 1 });
                await PlainOrm.InsertAsync(db, new Plain { Id = k2, Name = "p", B = 2 });

                Probe.Expect(l, await OddOrm.GetAsync(db, k1) is Quoted, "the root reads the payload-valued kind as its variant");
                Probe.Expect(l, await QuotedOrm.GetAsync(db, k1) is { Name: "q" }, "the variant reads its own row");
                Probe.Expect(l, await PlainOrm.GetAsync(db, k1) is null, "the sibling does not");
                Probe.Expect(l, await QuotedOrm.Query(db).CountAsync() == 1, "the variant query counts its row", await QuotedOrm.Query(db).CountAsync());
                Probe.Expect(l, await PlainOrm.Query(db).CountAsync() == 1, "the sibling query counts its row", await PlainOrm.Query(db).CountAsync());

                var updated = await QuotedOrm.Query(db).Where(x => x.Id == k2).Set(x => x.Name, "hijack").UpdateAsync();
                Probe.Expect(l, updated == 0, "the payload-valued variant's query update misses the sibling's row", updated);
                var own = await QuotedOrm.Query(db).Where(x => x.Id == k1).Set(x => x.Name, "q2").UpdateAsync();
                Probe.Expect(l, own == 1, "and writes its own", own);
                var up = await Probe.Try(async () => await QuotedOrm.Query(db).UpsertAsync(
                    new Row<Quoted>().With(x => x.Id, k2).With(x => x.Name, "hijack").With(x => x.A, 9),
                    [x => x.Id], OnConflict.DoUpdate, [UpsertSet<Quoted>.Inserted(x => x.Name)]));
                Probe.Expect(l, up == "ok", "its upsert of the sibling's key does not throw", up);
                var plain = await PlainOrm.GetAsync(db, k2);
                Probe.Expect(l, plain is { Name: "p", B: 2 }, "the sibling is untouched", plain?.Name);
                var deleted = await QuotedOrm.Query(db).Where(x => x.Id == k2).DeleteAsync();
                Probe.Expect(l, deleted == 0, "its query delete misses the sibling's row", deleted);
                await QuotedOrm.DeleteAsync(db, k1);
                Probe.Expect(l, await OddOrm.Query(db).CountAsync() == 1, "the table still exists and holds the sibling", await OddOrm.Query(db).CountAsync());
                return l;
            }
        }
        """;
}
