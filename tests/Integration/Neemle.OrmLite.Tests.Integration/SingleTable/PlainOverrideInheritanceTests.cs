using System.Threading.Tasks;
using Neemle.OrmLite.Tests.Integration.Mapping;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.SingleTable;

// A plain override (no ORM attribute) of a root [NotAColumn] or calculated property keeps the root's mapping (ORML-257,
// user decision 2026-11-29): the family table has no column for either, and the calculated value reads back through the
// variant's and the root's repositories on a real engine.
public sealed class PlainOverrideInheritanceTests
{
    [Theory]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task A_plain_override_keeps_the_root_mapping(string provider)
    {
        const string source = """
            using System.Collections.Generic;
            using System.Linq;
            using System.Threading.Tasks;
            using Neemle.OrmLite.Generated;

            [SingleTable("plain_override_family", "kind")]
            public abstract class R
            {
                public Guid Id { get; set; }
                public string Text { get; set; } = "";
                [NotAColumn] public virtual string Note { get; set; } = "";
                [CalculatedLower(nameof(Text))] public virtual string Low { get; set; } = "";
            }

            [Variant("a")]
            public sealed class A : R
            {
                public override string Note { get; set; } = "";
                public override string Low { get; set; } = "";
            }

            [Variant("b")] public sealed class B : R { }

            public static class Scenario
            {
                public static async Task<IReadOnlyList<string>> RunAsync(OrmContext db)
                {
                    var id = new Guid(1, 0, 0, new byte[8]);
                    await AOrm.InsertAsync(db, new A { Id = id, Text = "MiXeD", Note = "not stored" });
                    var own = (await AOrm.GetAsync(db, id))!;
                    var root = (A)(await ROrm.GetAsync(db, id))!;
                    var columns = string.Join(",", ROrm.Descriptor.Columns.Select(c => c.Column));
                    var variant = string.Join(",", AOrm.Descriptor.Columns.Select(c => c.Column));
                    return [own.Low, root.Low, own.Note.Length.ToString(), columns, variant];
                }
            }
            """;

        await using var engine = await MappingEngine.OpenAsync(provider);
        var actual = await MappingGenerator.Run(source).ScenarioAsync(engine.Db);

        Assert.Equal(new[] { "mixed", "mixed", "0", "id,text,kind", "id,text,kind" }, actual);
    }
}
