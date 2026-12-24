using Neemle.OrmLite.Tests.Integration.Mapping;

namespace Neemle.OrmLite.Tests.Integration.VersionedRows;

public sealed class VersionedSaveTests
{
    [Theory(DisplayName = "AC-37 a graph save of a row-versioned entity is refused as an unsupported mapping, writing nothing")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task A_graph_save_of_a_versioned_entity_is_refused(string provider)
    {
        const string source = """
            using System.Collections.Generic;
            using System.Linq;
            using System.Threading.Tasks;
            using Neemle.OrmLite.Generated;

            [Table("vs_docs")]
            [SoftDelete(Tenant = SoftDeleteAttribute.Platform, History = RowHistoryMode.Orm)]
            public class Doc
            {
                [Key] public Guid Id { get; set; }
                public string Title { get; set; } = "";
                public DateTime? DeletedAt { get; set; }
            }

            public static class Scenario
            {
                private static GraphSaveRequest<Doc> Request(Doc doc, GraphSaveIntent intent) =>
                    new(doc, intent, new(GraphSaveIntents.Empty, GraphSavePermissions.None, new(new(2, 3, 2), new(3, 1, 4))));

                public static async Task<IReadOnlyList<string>> RunAsync(OrmContext db)
                {
                    var o = new List<string>();
                    var id = new Guid(1, 0, 0, new byte[8]);
                    await DocOrm.InsertAsync(db, new Doc { Id = id, Title = "t1" });
                    try
                    {
                        await GraphSave.SaveAsync(db, Request(new Doc { Id = id, Title = "t2" }, GraphSaveIntent.Update));
                        o.Add("save=accepted");
                    }
                    catch (GraphSaveException error)
                    {
                        o.Add("save=" + error.Error);
                    }
                    var all = await DocOrm.Query(db).IncludingVersions().ToListAsync();
                    o.Add("title=" + (await DocOrm.GetAsync(db, id))!.Title + " versions=" + all.Count);
                    return o;
                }
            }
            """;

        await using var engine = await MappingEngine.OpenAsync(provider);
        var actual = await MappingGenerator.Run(source).ScenarioAsync(engine.Db);

        Assert.Equal(["save=UnsupportedMapping", "title=t1 versions=1"], actual);
    }

    [Theory(DisplayName = "AC-37 an orphan replacement of row-versioned children is refused as an unsupported mapping, writing nothing")]
    [InlineData("sqlite", "SoftDelete")]
    [InlineData("postgres", "Delete")]
    public async Task An_orphan_replacement_of_versioned_children_is_refused(string provider, string mode)
    {
        var source = """
            using System.Collections.Generic;
            using System.Linq;
            using System.Threading.Tasks;
            using Neemle.OrmLite.Generated;

            [Table("vo_owners")]
            public class Owner
            {
                [Key] public Guid Id { get; set; }
                [Reference(nameof(Child.OwnerId))] public List<Child> Children { get; set; } = new();
            }

            [Table("vo_children")]
            [SoftDelete(Tenant = SoftDeleteAttribute.Platform, History = RowHistoryMode.Orm)]
            public class Child
            {
                [Key] public Guid Id { get; set; }
                public Guid OwnerId { get; set; }
                public string Title { get; set; } = "";
                public DateTime? DeletedAt { get; set; }
            }

            public static class Scenario
            {
                public static async Task<IReadOnlyList<string>> RunAsync(OrmContext db)
                {
                    var o = new List<string>();
                    var owner = new Guid(1, 0, 0, new byte[8]);
                    var keep = new Guid(2, 0, 0, new byte[8]);
                    var drop = new Guid(3, 0, 0, new byte[8]);
                    await OwnerOrm.InsertAsync(db, new Owner { Id = owner });
                    await ChildOrm.InsertAsync(db, new Child { Id = keep, OwnerId = owner, Title = "keep" });
                    await ChildOrm.InsertAsync(db, new Child { Id = drop, OwnerId = owner, Title = "drop" });
                    try
                    {
                        var relation = OrphanCollections.Relation<Owner, Child, Guid, Guid>("Children");
                        await using var replacement = await OrphanCollections.BeginAsync(db, relation, owner,
                            new OrphanOptions(new OrphanLimits(10, 10, 10, 10, 100), OrphanMode.MODE));
                        await replacement.ApplyAsync(new OrphanReplacementRequest<Child, Guid>([keep], OrphanPresentWrites<Child>.None));
                        o.Add("replace=accepted");
                    }
                    catch (OrphanException error)
                    {
                        o.Add("replace=" + error.Error);
                    }
                    var live = await ChildOrm.Query(db).OrderBy(c => c.Title).ToListAsync();
                    var all = await ChildOrm.Query(db).IncludingDeleted().IncludingVersions().ToListAsync();
                    o.Add("live=" + string.Join(",", live.Select(c => c.Title)) + " versions=" + all.Count);
                    return o;
                }
            }
            """.Replace("MODE", mode, StringComparison.Ordinal);

        await using var engine = await MappingEngine.OpenAsync(provider);
        var actual = await MappingGenerator.Run(source).ScenarioAsync(engine.Db);

        Assert.Equal(["replace=UnsupportedMapping", "live=drop,keep versions=2"], actual);
    }
}
