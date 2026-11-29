using Xunit;

namespace Neemle.OrmLite.Tests.Integration.Mapping;

// Each refused declaration next to the remedy its diagnostic names: the refusal stops the build, and the remedied
// declaration builds a real table on PostgreSQL. The exact messages are the Unit tier's; this tier proves that the
// advice leads to a schema an engine accepts.
public sealed class RefusalRemedyTests
{
    private const string Plain = "public class V { public int A { get; set; } } ";

    private const string Fine = "[Embedded(\"p\")] public V P { get; set; } = new();";

    private const string Root = "[SingleTable(\"t\", \"kind\")] public abstract class R { public Guid Id { get; set; } } ";

    private const string Model = "public class M { public Guid Id { get; set; } public string N { get; set; } = \"\"; } ";

    private const string Columns = "[ExternalColumn(nameof(M.Id), \"id\", Key = true)] [ExternalColumn(nameof(M.N), \"n\")] ";

    private const string Marker = "[ExternalMapping(typeof(M), \"t\")] " + Columns + "public static partial class MMap { }";

    private const string Other = "[Table(\"o\")] public class O { public Guid Id { get; set; } public Guid RId { get; set; } } ";

    private const string Family = "[SingleTable(\"t\", \"kind\")] public abstract class R { public Guid Id { get; set; } public DateTime? DeletedAt { get; set; } } ";

    [Theory(DisplayName = "a refused declaration stops the build, and the remedy its diagnostic names builds a real table")]
    // ORMLITE050: the embedded shape
    [InlineData("ORMLITE050", Plain + "[Table(\"t\")] public class T { public Guid Id { get; set; } [Embedded(\"\")] public V P { get; set; } = new(); }", Plain + "[Table(\"t\")] public class T { public Guid Id { get; set; } " + Fine + " }")]
    [InlineData("ORMLITE050", Plain + "[Table(\"t\")] public class T { public Guid Id { get; set; } [Embedded(null!)] public V P { get; set; } = new(); }", Plain + "[Table(\"t\")] public class T { public Guid Id { get; set; } " + Fine + " }")]
    [InlineData("ORMLITE050", "public struct V { public int A { get; set; } } [Table(\"t\")] public class T { public Guid Id { get; set; } [Embedded(\"p\")] public V P { get; set; } }", Plain + "[Table(\"t\")] public class T { public Guid Id { get; set; } " + Fine + " }")]
    [InlineData("ORMLITE050", "public abstract class V { public int A { get; set; } } [Table(\"t\")] public class T { public Guid Id { get; set; } [Embedded(\"p\")] public V? P { get; set; } }", Plain + "[Table(\"t\")] public class T { public Guid Id { get; set; } " + Fine + " }")]
    [InlineData("ORMLITE050", "public class V<X> { public int A { get; set; } } [Table(\"t\")] public class T { public Guid Id { get; set; } [Embedded(\"p\")] public V<string> P { get; set; } = new(); }", Plain + "[Table(\"t\")] public class T { public Guid Id { get; set; } " + Fine + " }")]
    [InlineData("ORMLITE050", "[Table(\"t\")] public class T { public Guid Id { get; set; } [Embedded(\"p\")] public int[] P { get; set; } = []; }", Plain + "[Table(\"t\")] public class T { public Guid Id { get; set; } " + Fine + " }")]
    [InlineData("ORMLITE050", "public class V { public int[] A { get; set; } = []; } [Table(\"t\")] public class T { public Guid Id { get; set; } " + Fine + " }", Plain + "[Table(\"t\")] public class T { public Guid Id { get; set; } " + Fine + " }")]
    [InlineData("ORMLITE050", Plain + "[Table(\"t\")] public class T { public Guid Id { get; set; } [Embedded(\"p\")] public V P { get; private set; } = new(); }", Plain + "[Table(\"t\")] public class T { public Guid Id { get; set; } " + Fine + " }")]
    [InlineData("ORMLITE050", "public class V { public int A { get; set; } public string B { get; private set; } = \"\"; } [Table(\"t\")] public class T { public Guid Id { get; set; } " + Fine + " }", "public class V { public int A { get; set; } public string B { get; set; } = \"\"; } [Table(\"t\")] public class T { public Guid Id { get; set; } " + Fine + " }")]
    // ORMLITE051: two columns of one name
    [InlineData("ORMLITE051", Plain + "[Table(\"t\")] public class T { public Guid Id { get; set; } [Embedded(\"p\")] public V Home { get; set; } = new(); [Embedded(\"P\")] public V Work { get; set; } = new(); }", Plain + "[Table(\"t\")] public class T { public Guid Id { get; set; } [Embedded(\"p\")] public V Home { get; set; } = new(); [Embedded(\"w\")] public V Work { get; set; } = new(); }")]
    // ORMLITE054: an [Index] the generator would not read
    [InlineData("ORMLITE054", "public class V { [Index] public int A { get; set; } } [Table(\"t\")] public class T { public Guid Id { get; set; } " + Fine + " }", Plain + "[Table(\"t\")] [Index(\"P.A\")] public class T { public Guid Id { get; set; } " + Fine + " }")]
    [InlineData("ORMLITE054", Plain + "[Table(\"t\")] public class T { public Guid Id { get; set; } [Index] " + Fine + " }", Plain + "[Table(\"t\")] [Index(\"P.A\")] public class T { public Guid Id { get; set; } " + Fine + " }")]
    // ORMLITE020: an index term that only differs in case from a leaf column names the leaf
    [InlineData("ORMLITE020", Plain + "[Table(\"t\")] [Index(\"p_A\")] public class T { public Guid Id { get; set; } " + Fine + " }", Plain + "[Table(\"t\")] [Index(\"P.A\")] public class T { public Guid Id { get; set; } " + Fine + " }")]
    [InlineData("ORMLITE020", Plain + "[Table(\"t\")] [Index(\"Nothing\")] public class T { public Guid Id { get; set; } " + Fine + " }", Plain + "[Table(\"t\")] [Index(\"p_a\")] public class T { public Guid Id { get; set; } " + Fine + " }")]
    // ORMLITE052: a family that is not closed and unambiguous
    [InlineData("ORMLITE052", "[SingleTable(\"t\", \"kind\")] public class R { public Guid Id { get; set; } } [Variant(\"a\")] public sealed class A : R { }", Root + "[Variant(\"a\")] public sealed class A : R { }")]
    [InlineData("ORMLITE052", Root + "[Variant(\"a\")] public class A : R { }", Root + "[Variant(\"a\")] public sealed class A : R { }")]
    [InlineData("ORMLITE052", Root + "[Variant(\"a\")] public sealed class A : R { } [Variant(\"a\")] public sealed class B : R { }", Root + "[Variant(\"a\")] public sealed class A : R { } [Variant(\"b\")] public sealed class B : R { }")]
    [InlineData("ORMLITE052", Root + "[Variant(\"a\")] public sealed class A : R { public int X { get; set; } } [Variant(\"b\")] public sealed class B : R { public int X { get; set; } }", Root + "[Variant(\"a\")] public sealed class A : R { public int X { get; set; } } [Variant(\"b\")] public sealed class B : R { public int Y { get; set; } }")]
    [InlineData("ORMLITE052", Root + "[Variant(\"a\")] public sealed class A : R { [Column(\"a_x\")] public int X { get; set; } } [Variant(\"b\")] public sealed class B : R { [Column(\"b_x\")] public int X { get; set; } }", Root + "[Variant(\"a\")] public sealed class A : R { [Column(\"a_x\")] public int X { get; set; } } [Variant(\"b\")] public sealed class B : R { [Column(\"b_x\")] public int Y { get; set; } }")]
    [InlineData("ORMLITE052", "[SingleTable(\"t\", \"id\")] public abstract class R { public Guid Id { get; set; } } [Variant(\"a\")] public sealed class A : R { }", Root + "[Variant(\"a\")] public sealed class A : R { }")]
    [InlineData("ORMLITE052", "public abstract class R { public Guid Id { get; set; } } [Variant(\"a\")] public sealed class A : R { }", Root + "[Variant(\"a\")] public sealed class A : R { }")]
    [InlineData("ORMLITE052", "[SingleTable(null!, null!)] public abstract class R { public Guid Id { get; set; } } [Variant(null!)] public sealed class A : R { }", Root + "[Variant(\"a\")] public sealed class A : R { }")]
    [InlineData("ORMLITE052", "[SingleTable(\"t\", \"\")] public abstract class R { public Guid Id { get; set; } } [Variant(\"a\")] public sealed class A : R { }", Root + "[Variant(\"a\")] public sealed class A : R { }")]
    [InlineData("ORMLITE052", Root + "[Variant(\"a\")] [Table(\"x\")] public sealed class A : R { }", Root + "[Variant(\"a\")] public sealed class A : R { }")]
    [InlineData("ORMLITE052", "[SingleTable(\"t\", \"kind\")] [View(\"v\")] public abstract class R { public Guid Id { get; set; } } [Variant(\"a\")] public sealed class A : R { }", Root + "[Variant(\"a\")] public sealed class A : R { }")]
    // ORMLITE055: what a family does not take part in
    [InlineData("ORMLITE055", "[SoftDelete] " + Family + "[Variant(\"a\")] public sealed class A : R { }", Family + "[Variant(\"a\")] public sealed class A : R { }")]
    [InlineData("ORMLITE055", Family + "[Variant(\"a\")] [SoftDelete] public sealed class A : R { }", Family + "[Variant(\"a\")] public sealed class A : R { }")]
    [InlineData("ORMLITE055", Family + Other + "[Variant(\"a\")] public sealed class A : R { public Guid OId { get; set; } [Reference(nameof(OId))] public O? O { get; set; } }", Family + Other + "[Variant(\"a\")] public sealed class A : R { public Guid OId { get; set; } }")]
    [InlineData("ORMLITE055", Family + Other + "[Variant(\"a\")] public sealed class A : R { public System.Collections.Generic.List<O> Os { get; set; } = []; }", Family + Other + "[Variant(\"a\")] public sealed class A : R { }")]
    [InlineData("ORMLITE055", Family + Other + "[Variant(\"a\")] public sealed class A : R { [ManyToMany(\"a_o\", \"a_id\", \"o_id\")] public System.Collections.Generic.List<O> Os { get; set; } = []; }", Family + Other + "[Variant(\"a\")] public sealed class A : R { }")]
    [InlineData("ORMLITE055", Family + Other + "[Variant(\"a\")] public sealed class A : R { [InverseOneToOne(nameof(global::Fixture.O.RId))] public O? O { get; set; } }", Family + Other + "[Variant(\"a\")] public sealed class A : R { }")]
    [InlineData("ORMLITE055", Family + "[Variant(\"a\")] public sealed class A : R { [ForeignKey(\"fk\", Neemle.OrmLite.Nodes.ReferentialAction.Cascade)] public Guid OId { get; set; } }", Family + "[Variant(\"a\")] public sealed class A : R { public Guid OId { get; set; } }")]
    [InlineData("ORMLITE055", Family + "[Variant(\"a\")] [Index(\"Code\")] public sealed class A : R { public string Code { get; set; } = \"\"; }", "[SingleTable(\"t\", \"kind\")] [Index(\"Code\")] public abstract class R { public Guid Id { get; set; } public string Code { get; set; } = \"\"; } [Variant(\"a\")] public sealed class A : R { }")]
    [InlineData("ORMLITE055", Family + "[Variant(\"a\")] public sealed class A : R { } [Table(\"o\")] public class O { public Guid Id { get; set; } public Guid RId { get; set; } [Reference(nameof(RId))] public R? R { get; set; } }", Family + "[Variant(\"a\")] public sealed class A : R { } [Table(\"o\")] public class O { public Guid Id { get; set; } public Guid RId { get; set; } }")]
    // ORMLITE053: an external mapping the generated code cannot honour
    [InlineData("ORMLITE053", Model + "[ExternalMapping(typeof(M), \"t\")] [ExternalColumn(\"Missing\", \"x\")] " + Columns + "public static partial class MMap { }", Model + Marker)]
    [InlineData("ORMLITE053", "public class M { public Guid Id { get; } } [ExternalMapping(typeof(M), \"t\")] [ExternalColumn(nameof(M.Id), \"id\", Key = true)] public static partial class MMap { }", "public class M { public Guid Id { get; set; } } [ExternalMapping(typeof(M), \"t\")] [ExternalColumn(nameof(M.Id), \"id\", Key = true)] public static partial class MMap { }")]
    [InlineData("ORMLITE053", Model + "[ExternalMapping(typeof(M), \"t\")] [ExternalColumn(nameof(M.N), \"m\")] " + Columns + "public static partial class MMap { }", Model + Marker)]
    [InlineData("ORMLITE053", "public static class Outer { private class M { public Guid Id { get; set; } } [ExternalMapping(typeof(M), \"t\")] [ExternalColumn(\"Id\", \"id\", Key = true)] public static partial class MMap { } }", Model + Marker)]
    [InlineData("ORMLITE053", "[ExternalMapping(typeof(int[]), \"t\")] public static partial class MMap { }", Model + Marker)]
    [InlineData("ORMLITE053", Model + "[ExternalMapping(typeof(M), \"t\")] [ExternalColumn(null!, \"x\")] " + Columns + "public static partial class MMap { }", Model + Marker)]
    [InlineData("ORMLITE053", Model + "[ExternalMapping(typeof(M), \"t\")] [ExternalColumn(nameof(M.Id), null!, Key = true)] [ExternalColumn(nameof(M.N), \"n\")] public static partial class MMap { }", Model + Marker)]
    [InlineData("ORMLITE053", Model + "[ExternalMapping(typeof(M), null!)] " + Columns + "public static partial class MMap { }", Model + Marker)]
    [InlineData("ORMLITE053", Model + Marker + " [ExternalMapping(typeof(M), \"u\")] " + Columns + "public static partial class Other { }", Model + Marker)]
    [InlineData("ORMLITE053", "[Table(\"x\")] " + Model + Marker, Model + Marker)]
    [InlineData("ORMLITE053", Model + "[ExternalMapping(typeof(M), \"t\")] " + Columns + "public partial class MMap { }", Model + Marker)]
    [InlineData("ORMLITE053", Model + "public static class Outer { [ExternalMapping(typeof(M), \"t\")] " + Columns + "public static partial class MMap { } }", Model + Marker)]
    [InlineData("ORMLITE053", Model + "[ExternalMapping(typeof(M), \"t\")] " + Columns + "public static partial class MMap<X> { }", Model + Marker)]
    [InlineData("ORMLITE053", Model + "[ExternalMapping(typeof(M), \"t\")] " + Columns + "public static class MMap { }", Model + Marker)]
    public async Task Refusals_name_a_remedy_that_builds(string id, string refused, string remedy)
    {
        Assert.Contains(id, MappingGenerator.Run(refused).Ids);

        await using var engine = await Engine.OpenAsync("postgres");
        await MappingGenerator.Run(remedy).MigrateAsync(engine.Db);

        Assert.NotEmpty(await Catalog.ColumnsAsync(engine, "t"));
    }

    [Theory(DisplayName = "a model in another assembly is judged from the mapping's assembly; the public remedy builds a real table")]
    [InlineData("ORMLITE023", "public class M { public Guid Id { get; protected internal set; } }")]
    [InlineData("ORMLITE053", "public class M { protected internal M() { } public Guid Id { get; set; } }")]
    [InlineData("ORMLITE024", "public class M { internal M() { } public Guid Id { get; set; } }")]
    [InlineData("ORMLITE024", "public class M { public M(int a) { } public Guid Id { get; set; } }")]
    public async Task Referenced_models_name_a_remedy_that_builds(string id, string library)
    {
        const string mapping = "[ExternalMapping(typeof(Library.M), \"t\")] [ExternalColumn(nameof(Library.M.Id), \"id\", Key = true)] public static partial class MMap { }";

        Assert.Contains(id, MappingGenerator.Run(mapping, library).Ids);

        await using var engine = await Engine.OpenAsync("postgres");
        await MappingGenerator.Run(mapping, "public class M { public Guid Id { get; set; } }").MigrateAsync(engine.Db);

        Assert.Equal(["id:NO"], await Catalog.ColumnsAsync(engine, "t"));
    }
}
