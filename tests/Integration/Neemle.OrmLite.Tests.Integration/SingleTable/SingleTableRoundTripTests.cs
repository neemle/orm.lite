using Neemle.OrmLite.Tests.Integration.Mapping;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.SingleTable;

public sealed class SingleTableRoundTripTests
{
    private const string Model = """
        using System.Collections.Generic;
        using System.Linq;
        using System.Threading.Tasks;
        using Neemle.OrmLite.Generated;

        [SingleTable("m2_messages", "kind")]
        public abstract class Message
        {
            [Key] public Guid Id { get; set; }
            public string Body { get; set; } = "";
        }

        [Variant("email")]
        public sealed class EmailMessage : Message
        {
            public string Address { get; set; } = "";
        }

        [Variant("sms")]
        public sealed class SmsMessage : Message
        {
            public int Segments { get; set; }
        }

        public static class Scenario
        {
            private static Guid Id(int n) => new Guid(n, 0, 0, new byte[8]);

            public static async Task<IReadOnlyList<string>> RunAsync(OrmContext db)
            {
                var lines = new List<string>();
                await EmailMessageOrm.InsertAsync(db, new EmailMessage { Id = Id(1), Body = "hi", Address = "a@b" });
                await SmsMessageOrm.InsertAsync(db, new SmsMessage { Id = Id(2), Body = "yo", Segments = 2 });
                await MessageOrm.InsertAsync(db, new EmailMessage { Id = Id(3), Body = "hey", Address = "c@d" });
                await MessageOrm.InsertAsync(db, new SmsMessage { Id = Id(4), Body = "sup", Segments = 5 });
                var all = await MessageOrm.Query(db).OrderBy(m => m.Body).ToListAsync();
                lines.Add("all: " + string.Join(",", all.Select(Show)));
                var emails = await EmailMessageOrm.Query(db).OrderBy(m => m.Body).Take(1).ToListAsync();
                lines.Add("first email: " + string.Join(",", emails.Select(Show)));
                var withSms = await MessageOrm.Query(db).Where(m => m.Body != "sup")
                    .WhereIn<SmsMessage>(m => m.Id, q => q.Where(s => s.Segments >= 2), s => s.Id).ToListAsync();
                lines.Add("in sms but not sup: " + string.Join(",", withSms.Select(Show)));
                lines.Add("sms count: " + await SmsMessageOrm.Query(db).CountAsync() + ", long sms: "
                    + await SmsMessageOrm.Query(db).Where(m => m.Segments > 2).CountAsync());
                lines.Add("email get of an sms key: " + (await EmailMessageOrm.GetAsync(db, Id(2)) is null ? "null" : "found"));
                lines.Add("root get: " + Show((await MessageOrm.GetAsync(db, Id(2)))!));
                lines.Add("email delete of an sms key: " + await EmailMessageOrm.DeleteAsync(db, Id(2)));
                await EmailMessageOrm.UpdateAsync(db, new EmailMessage { Id = Id(4), Body = "hijack", Address = "x" });
                lines.Add("after email update of an sms key: " + Show((await MessageOrm.GetAsync(db, Id(4)))!));
                await MessageOrm.UpdateAsync(db, new EmailMessage { Id = Id(4), Body = "root hijack", Address = "x" });
                lines.Add("after root update as email of an sms key: " + Show((await MessageOrm.GetAsync(db, Id(4)))!));
                await EmailMessageOrm.UpdateAsync(db, new EmailMessage { Id = Id(1), Body = "hi!", Address = "z@y" });
                lines.Add("after email update: " + Show((await EmailMessageOrm.GetAsync(db, Id(1)))!));
                lines.Add("sms delete: " + await SmsMessageOrm.DeleteAsync(db, Id(2)) + ", left: " + await MessageOrm.Query(db).CountAsync());
                await OrmExec.InsertAsync(db, MessageOrm.Descriptor, [Id(9), "odd", null, null, "fax"]);
                try
                {
                    await MessageOrm.GetAsync(db, Id(9));
                    lines.Add("unknown kind: read");
                }
                catch (InvalidOperationException e) { lines.Add("unknown kind: " + e.Message); }
                return lines;
            }

            private static string Show(Message m) => m switch
            {
                EmailMessage e => "email " + e.Body + " " + e.Address,
                SmsMessage s => "sms " + s.Body + " " + s.Segments,
                _ => "?",
            };
        }
        """;

    [Theory(DisplayName = "a single-table family round-trips its variants through one table on a real engine")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task Families_round_trip(string provider)
    {
        await using var engine = await MappingEngine.OpenAsync(provider);

        var run = MappingGenerator.Run(Model);
        var lines = await run.ScenarioAsync(engine.Db);

        Assert.Equal(
            [
                "all: email hey c@d,email hi a@b,sms sup 5,sms yo 2",
                "first email: email hey c@d",
                "in sms but not sup: sms yo 2",
                "sms count: 2, long sms: 1",
                "email get of an sms key: null",
                "root get: sms yo 2",
                "email delete of an sms key: 0",
                "after email update of an sms key: sms sup 5",
                "after root update as email of an sms key: sms sup 5",
                "after email update: email hi! z@y",
                "sms delete: 1, left: 3",
                "unknown kind: m2_messages.kind: 'fax' is no declared [Variant] of global::Fixture.Message, so the row "
                    + "cannot be read or written as one of its variants.",
            ],
            lines);
        Assert.Equal((1, 1), (run.Declarations("Message"), run.Declarations("EmailMessage")));
    }

    [Theory(DisplayName = "a family of record classes round-trips: a record variant inserted is read back through the root as that variant")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task Record_families_round_trip(string provider)
    {
        await using var engine = await MappingEngine.OpenAsync(provider);
        var run = MappingGenerator.Run("""
            using System.Collections.Generic;
            using System.Linq;
            using System.Threading.Tasks;
            using Neemle.OrmLite.Generated;

            [SingleTable("m2_record_family", "kind")]
            public abstract record class Entry
            {
                public Guid Id { get; set; }
                public string Text { get; set; } = "";
            }

            [Variant("note")] public sealed record class Note : Entry { public int Amount { get; set; } }
            [Variant("flag")] public sealed record class Flag : Entry { public bool On { get; set; } }

            public static class Scenario
            {
                private static Guid Id(int n) => new Guid(n, 0, 0, new byte[8]);

                public static async Task<IReadOnlyList<string>> RunAsync(OrmContext db)
                {
                    var note = new Note { Id = Id(1), Text = "n", Amount = 7 };
                    await NoteOrm.InsertAsync(db, note);
                    await EntryOrm.InsertAsync(db, new Flag { Id = Id(2), Text = "f", On = true });
                    var read = await EntryOrm.GetAsync(db, Id(1));
                    var all = await EntryOrm.Query(db).OrderBy(e => e.Text).ToListAsync();
                    return [read is Note n ? "note " + n.Amount + " equal " + (n == note) : "not a note",
                        string.Join(",", all.Select(e => e.GetType().Name + " " + e.Text)),
                        "flags " + await FlagOrm.Query(db).CountAsync()];
                }
            }
            """);

        Assert.Equal(["note 7 equal True", "Flag f,Note n", "flags 1"], await run.ScenarioAsync(engine.Db));
    }

    [Fact(DisplayName = "variants with colliding class names round-trip through their disambiguated repositories")]
    public async Task Renamed_variants_round_trip()
    {
        await using var engine = await MappingEngine.OpenAsync("sqlite");
        var run = MappingGenerator.Run("""
            using System.Collections.Generic;
            using System.Threading.Tasks;
            using Neemle.OrmLite.Generated;

            [SingleTable("m2_renamed", "kind")] public abstract class R { public Guid Id { get; set; } }
            public static class A { [Variant("a")] public sealed class V : R { } }
            public static class B { [Variant("b")] public sealed class V : R { } }
            [Variant("c")] public sealed class C : R { }
            [Table("m2_plain")] public class P { public Guid Id { get; set; } }

            public static class Scenario
            {
                public static async Task<IReadOnlyList<string>> RunAsync(OrmContext db)
                {
                    await ROrm.InsertAsync(db, new B.V { Id = Guid.Empty });
                    return [(await ROrm.GetAsync(db, Guid.Empty))!.GetType().FullName!];
                }
            }
            """);

        Assert.Equal(["Fixture.B+V"], await run.ScenarioAsync(engine.Db));
    }

    [Fact(DisplayName = "a family next to a declared foreign key migrates and round-trips: its variants share the root's table")]
    public async Task Families_beside_foreign_keys_migrate()
    {
        await using var engine = await MappingEngine.OpenAsync("postgres");
        var run = MappingGenerator.Run("""
            using System.Collections.Generic;
            using System.Threading.Tasks;
            using Neemle.OrmLite.Generated;

            [SingleTable("m2_fk_family", "kind")] public abstract class R { public Guid Id { get; set; } }
            [Variant("a")] public sealed class A : R { public string Note { get; set; } = ""; }
            [Table("m2_fk_parents")] public class FkParent { [Key] public Guid Id { get; set; } }
            [Table("m2_fk_children")] public class FkChild
            {
                [Key] public Guid Id { get; set; }
                public Guid? ParentId { get; set; }
                [Reference(nameof(ParentId))] [ForeignKey("fk_m2_child_parent", Neemle.OrmLite.Nodes.ReferentialAction.SetNull)] public FkParent? Parent { get; set; }
            }

            public static class Scenario
            {
                public static async Task<IReadOnlyList<string>> RunAsync(OrmContext db)
                {
                    await AOrm.InsertAsync(db, new A { Id = Guid.Empty, Note = "n" });
                    return [((A)(await ROrm.GetAsync(db, Guid.Empty))!).Note];
                }
            }
            """);

        Assert.Equal(["n"], await run.ScenarioAsync(engine.Db));
    }

    [Fact(DisplayName = "the family table exists once in the catalog, with its discriminator NOT NULL and variant columns nullable")]
    public async Task The_catalog_holds_one_table()
    {
        await using var engine = await MappingEngine.OpenAsync("postgres");
        var run = MappingGenerator.Run(Model);
        await run.ScenarioAsync(engine.Db);

        var columns = await Catalog.ColumnsAsync(engine, "m2_messages");

        Assert.Equal(["address:YES", "body:NO", "id:NO", "kind:NO", "segments:YES"], columns);
    }

    [Theory(DisplayName = "a variant's override of a root property is the root's column, read and written from both sides")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task Overrides_keep_the_root_column(string provider)
    {
        await using var engine = await MappingEngine.OpenAsync(provider);
        var run = MappingGenerator.Run("""
            using System.Collections.Generic;
            using System.Linq;
            using System.Threading.Tasks;
            using Neemle.OrmLite.Generated;

            [SingleTable("m2_items", "kind")] [Index("Name")]
            public abstract class Item { public Guid Id { get; set; } [Column("title")] public abstract string Name { get; set; } }
            [Variant("a")] public sealed class A : Item { public override string Name { get; set; } = ""; }

            public static class Scenario
            {
                public static async Task<IReadOnlyList<string>> RunAsync(OrmContext db)
                {
                    await AOrm.InsertAsync(db, new A { Id = new Guid(1, 0, 0, new byte[8]), Name = "via variant" });
                    await ItemOrm.InsertAsync(db, new A { Id = new Guid(2, 0, 0, new byte[8]), Name = "via root" });
                    var viaRoot = (await ItemOrm.Query(db).OrderBy(i => i.Name).ToListAsync()).Select(i => i.Name);
                    var viaVariant = (await AOrm.Query(db).Where(a => a.Name == "via root").ToListAsync()).Select(a => a.Name);
                    return [string.Join(",", viaRoot), string.Join(",", viaVariant), AOrm.Column("Name")];
                }
            }
            """);

        Assert.Equal(["via root,via variant", "via root", "title"], await run.ScenarioAsync(engine.Db));
        if (provider == "postgres")
            Assert.Equal(["CREATE INDEX ix_m2_items_title ON public.m2_items USING btree (title)"], await Catalog.IndexesAsync(engine, "m2_items"));
    }
}
