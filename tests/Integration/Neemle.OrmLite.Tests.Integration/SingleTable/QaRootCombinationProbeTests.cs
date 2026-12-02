using Neemle.OrmLite.Tests.Integration.Mapping;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.SingleTable;

// QA probe for ORML-297 (QA branch only, not part of the delivery): root write marks COMBINED (version + generated key,
// version + composite key, marks inherited from a base class of the root, version + string key) on every variant, both
// providers. Predictions are written first; a failure prints the observed lines.
public sealed class QaRootCombinationProbeTests
{
    private static readonly MappingGenerator Fixture = MappingGenerator.Run("""
        using System.Collections.Generic;
        using System.Threading.Tasks;
        using Neemle.OrmLite.Generated;

        [SingleTable("qa297_inv", "kind")]
        public abstract class Inv
        {
            [Key, DatabaseGenerated] public long Id { get; set; }
            [Version] public long Rev { get; set; }
            public string Title { get; set; } = "";
        }
        [Variant("pa")] public sealed class Pa : Inv { public int Qty { get; set; } }
        [Variant("pb")] public sealed class Pb : Inv { public string Note { get; set; } = ""; }

        public abstract class Marks
        {
            [Key, DatabaseGenerated] public long Id { get; set; }
            [Version] public long Rev { get; set; }
        }
        [SingleTable("qa297_based", "kind")]
        public abstract class Based : Marks { public string Title { get; set; } = ""; }
        [Variant("ba")] public sealed class Ba : Based { public int Qty { get; set; } }
        [Variant("bb")] public sealed class Bb : Based { public string Note { get; set; } = ""; }

        [SingleTable("qa297_tx", "kind")]
        public abstract class Tx
        {
            [Key(Order = 1)] public Guid Tenant { get; set; }
            [Key(Order = 2)] public int No { get; set; }
            [Version] public long Rev { get; set; }
            public string Title { get; set; } = "";
        }
        [Variant("ca")] public sealed class Ca : Tx { public int Qty { get; set; } }
        [Variant("cb")] public sealed class Cb : Tx { public string Note { get; set; } = ""; }

        [SingleTable("qa297_code", "kind")]
        public abstract class Code
        {
            [Key] public string Slug { get; set; } = "";
            [Version] public long Rev { get; set; }
            public string Title { get; set; } = "";
        }
        [Variant("sa")] public sealed class Sa : Code { public int Qty { get; set; } }
        [Variant("sb")] public sealed class Sb : Code { public string Note { get; set; } = ""; }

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

            public static async Task<IReadOnlyList<string>> RunAsync(OrmContext db)
            {
                var lines = new List<string>();

                var pa = new Pa { Title = "t", Qty = 1, Rev = 77 };
                await PaOrm.InsertAsync(db, pa);
                lines.Add("inv insert: key " + (pa.Id > 0) + " rev " + pa.Rev);
                pa.Title = "t2";
                await PaOrm.UpdateAsync(db, pa);
                lines.Add("inv update rev " + pa.Rev);
                lines.Add("inv wrong update: " + await TryAsync(() => PbOrm.UpdateAsync(db, new Pb { Id = pa.Id, Rev = pa.Rev, Title = "x" })));
                lines.Add("inv wrong delete: " + await TryAsync(() => PbOrm.DeleteAsync(db, pa.Id, pa.Rev)));
                lines.Add("inv stale delete: " + await TryAsync(() => PaOrm.DeleteAsync(db, pa.Id, 1)));
                lines.Add("inv wrong get: " + ((await PbOrm.GetAsync(db, pa.Id)) is null) + ", own get title: " + (await PaOrm.GetAsync(db, pa.Id))!.Title);
                lines.Add("inv own delete: " + await TryAsync(() => PaOrm.DeleteAsync(db, pa.Id, pa.Rev)));
                lines.Add("inv left: " + await InvOrm.Query(db).CountAsync());

                var ba = new Ba { Title = "t", Qty = 1 };
                await BaOrm.InsertAsync(db, ba);
                lines.Add("based insert: key " + (ba.Id > 0) + " rev " + ba.Rev);
                ba.Title = "t2";
                await BaOrm.UpdateAsync(db, ba);
                lines.Add("based update rev " + ba.Rev);
                lines.Add("based wrong update: " + await TryAsync(() => BbOrm.UpdateAsync(db, new Bb { Id = ba.Id, Rev = ba.Rev, Title = "x" })));
                lines.Add("based wrong delete: " + await TryAsync(() => BbOrm.DeleteAsync(db, ba.Id, ba.Rev)));
                lines.Add("based own delete: " + await TryAsync(() => BaOrm.DeleteAsync(db, ba.Id, ba.Rev)));

                var ca = new Ca { Tenant = Id(1), No = 5, Title = "t", Qty = 1 };
                await CaOrm.InsertAsync(db, ca);
                lines.Add("tx insert rev " + ca.Rev);
                ca.Title = "t2";
                lines.Add("tx update: " + await TryAsync(() => CaOrm.UpdateAsync(db, ca)) + " rev " + ca.Rev);
                lines.Add("tx wrong update: " + await TryAsync(() => CbOrm.UpdateAsync(db, new Cb { Tenant = Id(1), No = 5, Rev = ca.Rev, Title = "x" })));
                lines.Add("tx wrong delete: " + await TryAsync(() => CbOrm.DeleteAsync(db, Id(1), 5, ca.Rev)));
                lines.Add("tx one part delete: " + await TryAsync(() => CaOrm.DeleteAsync(db, Id(1), 6, ca.Rev)));
                lines.Add("tx stale delete: " + await TryAsync(() => CaOrm.DeleteAsync(db, Id(1), 5, 1)));
                lines.Add("tx wrong get: " + ((await CbOrm.GetAsync(db, Id(1), 5)) is null) + ", own get title: " + (await CaOrm.GetAsync(db, Id(1), 5))!.Title);
                lines.Add("tx own delete: " + await TryAsync(() => CaOrm.DeleteAsync(db, Id(1), 5, ca.Rev)));

                var sa = new Sa { Slug = "k1", Title = "t", Qty = 1 };
                await SaOrm.InsertAsync(db, sa);
                lines.Add("code insert rev " + sa.Rev);
                sa.Title = "t2";
                await SaOrm.UpdateAsync(db, sa);
                lines.Add("code update rev " + sa.Rev);
                lines.Add("code wrong update: " + await TryAsync(() => SbOrm.UpdateAsync(db, new Sb { Slug = "k1", Rev = sa.Rev, Title = "x" })));
                lines.Add("code wrong delete: " + await TryAsync(() => SbOrm.DeleteAsync(db, "k1", sa.Rev)));
                lines.Add("code wrong get: " + ((await SbOrm.GetAsync(db, "k1")) is null));
                lines.Add("code own delete: " + await TryAsync(() => SaOrm.DeleteAsync(db, "k1", sa.Rev)));
                return lines;
            }
        }
        """);

    [Theory(DisplayName = "QA probe: combined root write marks hold on every variant on both providers")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task Combined_root_marks(string provider)
    {
        await using var engine = await MappingEngine.OpenAsync(provider);

        var lines = await Fixture.ScenarioAsync(engine.Db);

        Assert.Equal(
            [
                "inv insert: key True rev 1",
                "inv update rev 2",
                "inv wrong update: concurrency",
                "inv wrong delete: concurrency",
                "inv stale delete: concurrency",
                "inv wrong get: True, own get title: t2",
                "inv own delete: ok 1",
                "inv left: 0",
                "based insert: key True rev 1",
                "based update rev 2",
                "based wrong update: concurrency",
                "based wrong delete: concurrency",
                "based own delete: ok 1",
                "tx insert rev 1",
                "tx update: ok 1 rev 2",
                "tx wrong update: concurrency",
                "tx wrong delete: concurrency",
                "tx one part delete: concurrency",
                "tx stale delete: concurrency",
                "tx wrong get: True, own get title: t2",
                "tx own delete: ok 1",
                "code insert rev 1",
                "code update rev 2",
                "code wrong update: concurrency",
                "code wrong delete: concurrency",
                "code wrong get: True",
                "code own delete: ok 1",
            ],
            lines);
    }
}
