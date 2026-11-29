using Neemle.OrmLite.Tests.Integration.Mapping;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.SingleTable;

// The navigations a single-table family keeps, loaded on a real engine: a reference declared on the root (through the
// root and a variant) or on a variant, a reference from another entity to the root (the right variant comes back) or to
// a variant, a root collection with and without a named key, a variant's own collection of the same child type under
// its own key, and a many-to-many on the root.
public sealed class FamilyRelationTests
{
    private const string Model = """
        using System.Collections.Generic;
        using System.Linq;
        using System.Threading.Tasks;
        using Neemle.OrmLite.Generated;

        [Table("m2_rel_parents")] public class P { public Guid Id { get; set; } public string N { get; set; } = ""; }
        [Table("m2_rel_tags")] public class O { public Guid Id { get; set; } public string L { get; set; } = ""; }
        [Table("m2_rel_kids")] public class Kid { public Guid Id { get; set; } public Guid RId { get; set; } public Guid BeeId { get; set; } }
        [Table("m2_rel_notes")] public class Note { public Guid Id { get; set; } public Guid NoteOwnerId { get; set; } }
        [Table("m2_rel_holders")]
        public class Holder
        {
            public Guid Id { get; set; }
            public Guid RId { get; set; }
            public Guid BId { get; set; }
            [Reference(nameof(RId))] public R? Owner { get; set; }
            [Reference(nameof(BId))] public B? Bee { get; set; }
        }

        [SingleTable("m2_rel_family", "kind")]
        public abstract class R
        {
            public Guid Id { get; set; }
            public string N { get; set; } = "";
            public Guid PId { get; set; }
            [Reference(nameof(PId))] public P? Parent { get; set; }
            public List<Kid> Kids { get; set; } = [];
            [Reference(nameof(global::Fixture.Note.NoteOwnerId))] public List<Note> Notes { get; set; } = [];
            [ManyToMany("m2_rel_family_tags", "family_id", "tag_id")] public List<O> Tags { get; set; } = [];
        }

        [Variant("a")] public sealed class A : R { public Guid QId { get; set; } [Reference(nameof(QId))] public P? Other { get; set; } }
        [Variant("b")]
        public sealed class B : R
        {
            public int Y { get; set; }
            [Reference(nameof(global::Fixture.Kid.BeeId))] public List<Kid> Bees { get; set; } = [];
        }

        public static class Scenario
        {
            private static Guid Id(int n) => new Guid(n, 0, 0, new byte[8]);

            public static async Task<IReadOnlyList<string>> RunAsync(OrmContext db)
            {
                await POrm.InsertAsync(db, new P { Id = Id(1), N = "first" });
                await POrm.InsertAsync(db, new P { Id = Id(2), N = "second" });
                await AOrm.InsertAsync(db, new A { Id = Id(10), N = "ay", PId = Id(1), QId = Id(2) });
                await ROrm.InsertAsync(db, new B { Id = Id(11), N = "bee", PId = Id(2), Y = 7 });
                await KidOrm.InsertAsync(db, new Kid { Id = Id(20), RId = Id(10) });
                await KidOrm.InsertAsync(db, new Kid { Id = Id(21), RId = Id(10) });
                await KidOrm.InsertAsync(db, new Kid { Id = Id(22), RId = Id(99), BeeId = Id(11) });
                await NoteOrm.InsertAsync(db, new Note { Id = Id(30), NoteOwnerId = Id(11) });
                await OOrm.InsertAsync(db, new O { Id = Id(40), L = "tag" });
                await HolderOrm.InsertAsync(db, new Holder { Id = Id(50), RId = Id(11), BId = Id(10) });
                await using var conn = await db.DataSource.OpenConnectionAsync();
                await ROrm.AddTagAsync(db, conn, Id(10), Id(40));

                var a = (await AOrm.GetAsync(db, Id(10)))!;
                await AOrm.LoadParentAsync(db, conn, a);
                await AOrm.LoadOtherAsync(db, conn, a);
                await AOrm.LoadKidsAsync(db, a);
                var b = (await ROrm.GetAsync(db, Id(11)))!;
                await ROrm.LoadParentAsync(db, conn, b);
                await ROrm.LoadNotesAsync(db, b);
                var bee = (await BOrm.GetAsync(db, Id(11)))!;
                await BOrm.LoadBeesAsync(db, bee);
                await BOrm.LoadKidsAsync(db, bee);
                var viaRoot = (await ROrm.GetAsync(db, Id(10)))!;
                await ROrm.LoadKidsAsync(db, viaRoot);
                await ROrm.LoadTagsAsync(db, conn, viaRoot);
                var holder = (await HolderOrm.GetAsync(db, Id(50)))!;
                await HolderOrm.LoadOwnerAsync(db, conn, holder);
                await HolderOrm.LoadBeeAsync(db, conn, holder);
                var existsBee = await HolderOrm.Query(db).WhereExists<B>((h, x) => x.Id == h.BId).CountAsync();
                var existsOwner = await HolderOrm.Query(db).WhereExists<B>((h, x) => x.Id == h.RId).CountAsync();
                await KidOrm.Query(db).InsertManyAsync(
                    [new Row<Kid>().With(k => k.Id, Id(23)).With(k => k.RId, Id(98)).With(k => k.BeeId, Id(98))]);
                await KidOrm.Query(db).UpsertAsync(
                    new Row<Kid>().With(k => k.Id, Id(23)).With(k => k.RId, Id(97)).With(k => k.BeeId, Id(98)),
                    [k => k.Id], OnConflict.DoUpdate, [UpsertSet<Kid>.Inserted(k => k.RId)]);
                await BOrm.Query(db).UpsertAsync(
                    new Row<B>().With(x => x.Id, Id(60)).With(x => x.N, "fresh").With(x => x.PId, Id(1)).With(x => x.Y, 5),
                    [x => x.Id], OnConflict.DoUpdate, [UpsertSet<B>.Inserted(x => x.N)]);
                var fresh = await ROrm.GetAsync(db, Id(60));
                string rootRows;
                try
                {
                    await ROrm.Query(db).InsertManyAsync([new Row<R>().With(r => r.Id, Id(70))]);
                    rootRows = "written";
                }
                catch (InvalidOperationException e) { rootRows = e.Message.Split(',')[0]; }
                string join;
                try
                {
                    _ = AOrm.Query(db).AsJoinSource("a");
                    join = "joined";
                }
                catch (JoinReadException e) { join = e.Error.ToString(); }
                return
                [
                    "a: parent " + a.Parent?.N + ", other " + a.Other?.N + ", kids " + a.Kids.Count,
                    "b via root: " + b.GetType().Name + ", parent " + b.Parent?.N + ", notes " + b.Notes.Count,
                    "b: own bees " + string.Join(",", bee.Bees.Select(k => k.Id == Id(22))) + ", root kids " + bee.Kids.Count,
                    "a via root: kids " + viaRoot.Kids.Count + ", tags " + string.Join(",", viaRoot.Tags.Select(t => t.L)),
                    "holder: owner " + holder.Owner?.GetType().Name + " " + (holder.Owner as B)?.Y + ", bee at an A row "
                        + (holder.Bee is null ? "null" : holder.Bee.GetType().Name),
                    "exists b: by bee " + existsBee + ", by owner " + existsOwner,
                    "plain upsert: " + ((await KidOrm.GetAsync(db, Id(23)))!.RId == Id(97)),
                    "fresh variant upsert: " + fresh?.GetType().Name + " " + fresh?.N + " " + (fresh as B)?.Y,
                    "root rows: " + rootRows + ", join: " + join,
                ];
            }
        }
        """;

    [Theory(DisplayName = "a family's references, collections and many-to-many load on a real engine, the right variant included")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task Family_navigations_load(string provider)
    {
        await using var engine = await MappingEngine.OpenAsync(provider);

        var lines = await MappingGenerator.Run(Model).ScenarioAsync(engine.Db);

        Assert.Equal(
            [
                "a: parent first, other second, kids 2",
                "b via root: B, parent second, notes 1",
                "b: own bees True, root kids 0",
                "a via root: kids 2, tags tag",
                "holder: owner B 7, bee at an A row null",
                "exists b: by bee 0, by owner 1",
                "plain upsert: True",
                "fresh variant upsert: B fresh 5",
                "root rows: m2_rel_family is the table of a single-table family, join: UnsupportedSource",
            ],
            lines);
    }
}
