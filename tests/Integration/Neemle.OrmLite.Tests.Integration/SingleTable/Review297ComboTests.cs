using Neemle.OrmLite.Tests.Integration.Mapping;
using Xunit;
using Xunit.Abstractions;

namespace Neemle.OrmLite.Tests.Integration.SingleTable;

// REVIEWER SOURCE (ORML-297, FULL, round 2). Combined root write marks of a single-table family: a generated key with a
// [Version], and a composite key with a [Version], on SQLite and PostgreSQL.
public sealed class Review297ComboTests(ITestOutputHelper output)
{
    private static readonly MappingGenerator Fixture = MappingGenerator.Run(Model());

    [Theory(DisplayName = "R2 a root with a generated key and a version, and a root with a composite key and a version, guard every variant")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task Combined_root_marks(string provider)
    {
        await using var engine = await MappingEngine.OpenAsync(provider);
        var assembly = await Fixture.MigrateAsync(engine.Db);
        var problems = new List<string>();
        foreach (var scenario in new[] { "GenVerScenario", "CompVerScenario" })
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
            public static void Expect(List<string> lines, bool ok, string what, object? seen = null) =>
                lines.Add(ok ? "ok " + what : "PROBLEM " + what + " (saw " + seen + ")");
        }

        [SingleTable("m297c_sheets", "kind")]
        public abstract class Sheet
        {
            [Key, DatabaseGenerated] public long Id { get; set; }
            [Version] public long Rev { get; set; }
            public string Title { get; set; } = "";
        }
        [Variant("tab")] public sealed class Tab : Sheet { public int Cols { get; set; } }
        [Variant("cell")] public sealed class Cell : Sheet { public string Value { get; set; } = ""; }

        public static class GenVerScenario
        {
            public static async Task<IReadOnlyList<string>> RunAsync(OrmContext db)
            {
                var l = new List<string>();
                var tab = new Tab { Title = "t", Cols = 2 };
                var cell = new Cell { Title = "c", Value = "v" };
                await TabOrm.InsertAsync(db, tab);
                await SheetOrm.InsertAsync(db, cell);
                Probe.Expect(l, tab.Id > 0 && cell.Id > tab.Id && tab.Rev == 1 && cell.Rev == 1, "ids numbered, versions 1", tab.Id + "/" + cell.Id + "/" + tab.Rev + "/" + cell.Rev);
                var w = await Probe.Try(() => CellOrm.UpdateAsync(db, new Cell { Id = tab.Id, Rev = tab.Rev, Title = "hijack", Value = "x" }));
                Probe.Expect(l, w == "threw OptimisticConcurrencyException", "wrong-variant update throws", w);
                var d = await Probe.Try(() => CellOrm.DeleteAsync(db, tab.Id, tab.Rev));
                Probe.Expect(l, d == "threw OptimisticConcurrencyException", "wrong-variant delete throws", d);
                Probe.Expect(l, await CellOrm.GetAsync(db, tab.Id) is null, "wrong-variant get is null");
                var stale = await Probe.Try(() => TabOrm.UpdateAsync(db, new Tab { Id = tab.Id, Rev = 9, Title = "stale", Cols = 1 }));
                Probe.Expect(l, stale == "threw OptimisticConcurrencyException", "stale update throws", stale);
                tab.Title = "t2";
                await TabOrm.UpdateAsync(db, tab);
                var again = await TabOrm.GetAsync(db, tab.Id);
                Probe.Expect(l, tab.Rev == 2 && again is { Title: "t2", Rev: 2, Cols: 2 }, "own update advances", again?.Title + "/" + again?.Rev);
                var staleDelete = await Probe.Try(() => TabOrm.DeleteAsync(db, tab.Id, 1));
                Probe.Expect(l, staleDelete == "threw OptimisticConcurrencyException", "stale delete throws", staleDelete);
                var rows = await TabOrm.DeleteAsync(db, tab.Id, 2);
                Probe.Expect(l, rows == 1 && await SheetOrm.Query(db).CountAsync() == 1, "own delete removes one", rows);
                return l;
            }
        }

        [SingleTable("m297c_entries", "kind")]
        public abstract class Entry
        {
            [Key(Order = 1)] public Guid Tenant { get; set; }
            [Key(Order = 2)] public int No { get; set; }
            [Version] public long Rev { get; set; }
            public string Text { get; set; } = "";
        }
        [Variant("debit")] public sealed class Debit : Entry { public int Cents { get; set; } }
        [Variant("credit")] public sealed class Credit : Entry { public string Reason { get; set; } = ""; }

        public static class CompVerScenario
        {
            public static async Task<IReadOnlyList<string>> RunAsync(OrmContext db)
            {
                var l = new List<string>();
                var t = Probe.Id(1);
                var debit = new Debit { Tenant = t, No = 1, Text = "d", Cents = 5 };
                var credit = new Credit { Tenant = t, No = 2, Text = "k", Reason = "r" };
                await DebitOrm.InsertAsync(db, debit);
                await EntryOrm.InsertAsync(db, credit);
                Probe.Expect(l, debit.Rev == 1 && credit.Rev == 1, "versions 1", debit.Rev + "/" + credit.Rev);
                var w = await Probe.Try(async () => { await CreditOrm.UpdateAsync(db, new Credit { Tenant = t, No = 1, Rev = 1, Text = "hijack", Reason = "x" }); });
                Probe.Expect(l, w == "threw OptimisticConcurrencyException", "wrong-variant update throws", w);
                var d = await Probe.Try(async () => { await CreditOrm.DeleteAsync(db, t, 1, 1); });
                Probe.Expect(l, d == "threw OptimisticConcurrencyException", "wrong-variant delete throws", d);
                Probe.Expect(l, await CreditOrm.GetAsync(db, t, 1) is null, "wrong-variant get is null");
                Probe.Expect(l, await DebitOrm.GetAsync(db, t, 2) is null, "one correct part is null");
                var stale = await Probe.Try(async () => { await DebitOrm.UpdateAsync(db, new Debit { Tenant = t, No = 1, Rev = 9, Text = "s", Cents = 1 }); });
                Probe.Expect(l, stale == "threw OptimisticConcurrencyException", "stale update throws", stale);
                debit.Text = "d2";
                var rows = await DebitOrm.UpdateAsync(db, debit);
                Probe.Expect(l, rows == 1 && debit.Rev == 2, "own update advances", rows + "/" + debit.Rev);
                var staleDelete = await Probe.Try(async () => { await DebitOrm.DeleteAsync(db, t, 1, 1); });
                Probe.Expect(l, staleDelete == "threw OptimisticConcurrencyException", "stale delete throws", staleDelete);
                var own = await DebitOrm.DeleteAsync(db, t, 1, 2);
                Probe.Expect(l, own == 1 && await EntryOrm.Query(db).CountAsync() == 1, "own delete removes one", own);
                return l;
            }
        }
""";
}
