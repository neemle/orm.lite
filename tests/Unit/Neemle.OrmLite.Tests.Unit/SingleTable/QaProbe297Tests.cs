using System.Text;
using Neemle.OrmLite.Tests.Unit.WriteModel;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.SingleTable;

// QA probe for ORML-297 (throwaway, QA branch only): prints the diagnostic id sets of hostile family shapes.
public sealed class QaProbe297Tests
{
    private const string R = "[SingleTable(\"f\", \"kind\")] public abstract class R { public Guid Id { get; set; } } ";
    private const string RV = "[SingleTable(\"f\", \"kind\")] public abstract class R { public Guid Id { get; set; } [Version] public long Rev { get; set; } } ";

    private static readonly (string Name, string Source)[] Probes =
    [
        ("P01 own [Key,DatabaseGenerated,Version] one prop", R + "[Variant(\"a\")] public sealed class A : R { [Key, DatabaseGenerated, Version] public long X { get; set; } }"),
        ("P02 two variants each own Version (different names)", R + "[Variant(\"a\")] public sealed class A : R { [Version] public long Ra { get; set; } } [Variant(\"b\")] public sealed class B : R { [Version] public long Rb { get; set; } }"),
        ("P03 root Version + variant own Version", RV + "[Variant(\"a\")] public sealed class A : R { [Version] public long Rev2 { get; set; } }"),
        ("P04 root virtual Version, variant plain override", "[SingleTable(\"f\", \"kind\")] public abstract class R { public Guid Id { get; set; } [Version] public virtual long Rev { get; set; } } [Variant(\"a\")] public sealed class A : R { public override long Rev { get; set; } }"),
        ("P05 root virtual Version, variant override re-marked [Version]", "[SingleTable(\"f\", \"kind\")] public abstract class R { public Guid Id { get; set; } [Version] public virtual long Rev { get; set; } } [Variant(\"a\")] public sealed class A : R { [Version] public override long Rev { get; set; } }"),
        ("P06 root virtual plain long, variant override marked [Version]", "[SingleTable(\"f\", \"kind\")] public abstract class R { public Guid Id { get; set; } public virtual long Rev { get; set; } } [Variant(\"a\")] public sealed class A : R { [Version] public override long Rev { get; set; } }"),
        ("P07 root virtual key, variant override marked [DatabaseGenerated]", "[SingleTable(\"f\", \"kind\")] public abstract class R { [Key] public virtual long Id { get; set; } } [Variant(\"a\")] public sealed class A : R { [DatabaseGenerated] public override long Id { get; set; } }"),
        ("P08 root virtual plain, variant override marked [DatabaseGenerated]", "[SingleTable(\"f\", \"kind\")] public abstract class R { public Guid Id { get; set; } public virtual long Seq { get; set; } } [Variant(\"a\")] public sealed class A : R { [DatabaseGenerated] public override long Seq { get; set; } }"),
        ("P09 variant own Version int (wrong type)", R + "[Variant(\"a\")] public sealed class A : R { [Version] public int Rev { get; set; } }"),
        ("P10 variant own Version nullable long", R + "[Variant(\"a\")] public sealed class A : R { [Version] public long? Rev { get; set; } }"),
        ("P11 variant own Version string", R + "[Variant(\"a\")] public sealed class A : R { [Version] public string Rev { get; set; } = \"\"; }"),
        ("P12 two variants own same-named Version Rev", R + "[Variant(\"a\")] public sealed class A : R { [Version] public long Rev { get; set; } } [Variant(\"b\")] public sealed class B : R { [Version] public long Rev { get; set; } }"),
        ("P13 two variants own same-named generated key Num", R + "[Variant(\"a\")] public sealed class A : R { [Key, DatabaseGenerated] public long Num { get; set; } } [Variant(\"b\")] public sealed class B : R { [Key, DatabaseGenerated] public long Num { get; set; } }"),
        ("P14 own non-key generated + own Version separate props", R + "[Variant(\"a\")] public sealed class A : R { [DatabaseGenerated] public long Seq { get; set; } [Version] public long Rev { get; set; } }"),
        ("P15 own [Version, DatabaseGenerated] same prop (non-key)", R + "[Variant(\"a\")] public sealed class A : R { [Version, DatabaseGenerated] public long Rev { get; set; } }"),
        ("P16 variant own generated key by name Id on keyless root", "[SingleTable(\"f\", \"kind\")] public abstract class R { public string Name { get; set; } = \"\"; } [Variant(\"a\")] public sealed class A : R { [DatabaseGenerated] public long Id { get; set; } }"),
        ("P17 variant own composite key parts", "[SingleTable(\"f\", \"kind\")] public abstract class R { [Key(Order = 1)] public Guid T { get; set; } [Key(Order = 2)] public int N { get; set; } } [Variant(\"a\")] public sealed class A : R { [Key(Order = 3)] public int M { get; set; } }"),
        ("P18 intermediate abstract base of root carries Version", "public abstract class Base { public Guid Id { get; set; } [Version] public long Rev { get; set; } } [SingleTable(\"f\", \"kind\")] public abstract class R : Base { public string Name { get; set; } = \"\"; } [Variant(\"a\")] public sealed class A : R { public int N { get; set; } }"),
        ("P19 intermediate abstract base of root carries generated key", "public abstract class Base { [Key, DatabaseGenerated] public long Id { get; set; } } [SingleTable(\"f\", \"kind\")] public abstract class R : Base { public string Name { get; set; } = \"\"; } [Variant(\"a\")] public sealed class A : R { public int N { get; set; } }"),
        ("P20 variant derives from variant (nested) with own Version", R + "[Variant(\"a\")] public class A : R { public int N { get; set; } } [Variant(\"b\")] public sealed class B : A { [Version] public long Rev { get; set; } }"),
        ("P21 partial variant, Version in second part", R + "[Variant(\"a\")] public sealed partial class A : R { public int N { get; set; } } public sealed partial class A { [Version] public long Rev { get; set; } }"),
        ("P22 partial root, Version in second part (supported)", "[SingleTable(\"f\", \"kind\")] public abstract partial class R { public Guid Id { get; set; } } public abstract partial class R { [Version] public long Rev { get; set; } } [Variant(\"a\")] public sealed class A : R { public int N { get; set; } }"),
        ("P23 partial variant, generated key in second part", R + "[Variant(\"a\")] public sealed partial class A : R { public int N { get; set; } } public sealed partial class A { [Key, DatabaseGenerated] public long Num { get; set; } }"),
        ("P24 variant own Version, root keyless", "[SingleTable(\"f\", \"kind\")] public abstract class R { public string Name { get; set; } = \"\"; } [Variant(\"a\")] public sealed class A : R { [Version] public long Rev { get; set; } }"),
        ("P25 root Version + root generated key (supported combo) + variant none", "[SingleTable(\"f\", \"kind\")] public abstract class R { [Key, DatabaseGenerated] public long Id { get; set; } [Version] public long Rev { get; set; } } [Variant(\"a\")] public sealed class A : R { public int N { get; set; } }"),
        ("P26 root composite + Version + variant none", "[SingleTable(\"f\", \"kind\")] public abstract class R { [Key(Order = 1)] public Guid T { get; set; } [Key(Order = 2)] public int N { get; set; } [Version] public long Rev { get; set; } } [Variant(\"a\")] public sealed class A : R { public int M { get; set; } }"),
        ("P27 root composite with a generated part", "[SingleTable(\"f\", \"kind\")] public abstract class R { [Key(Order = 1), DatabaseGenerated] public long T { get; set; } [Key(Order = 2)] public int N { get; set; } } [Variant(\"a\")] public sealed class A : R { public int M { get; set; } }"),
        ("P28 root Version on a non-key? two roots versions", "[SingleTable(\"f\", \"kind\")] public abstract class R { public Guid Id { get; set; } [Version] public long Rev { get; set; } [Version] public long Rev2 { get; set; } } [Variant(\"a\")] public sealed class A : R { }"),
        ("P29 variant own Version, variant has own embedded/collection (noise)", R + "public class V { public string City { get; set; } = \"\"; } [Variant(\"a\")] public sealed class A : R { [Version] public long Rev { get; set; } [Embedded(\"h\")] public V Home { get; set; } = new(); }"),
        ("P30 variant own Version marked also [NotAColumn]", R + "[Variant(\"a\")] public sealed class A : R { [Version, NotAColumn] public long Rev { get; set; } }"),
        ("P31 variant own Version marked [Column(\"v\")]", R + "[Variant(\"a\")] public sealed class A : R { [Version, Column(\"v\")] public long Rev { get; set; } }"),
        ("P32 variant own Version private setter/init", R + "[Variant(\"a\")] public sealed class A : R { [Version] public long Rev { get; init; } }"),
        ("P33 external mapping overriding base [Version]", "public abstract class Base { [Version] public virtual long Rev { get; set; } } public sealed class Model : Base { public Guid Id { get; set; } public override long Rev { get; set; } } [ExternalMapping(typeof(Model), \"models\")] [ExternalColumn(\"Id\", \"id\", Key = true)] [ExternalColumn(\"Rev\", \"rev\")] public static partial class ModelMapping { }"),
        ("P34 external mapping over a family VARIANT type", R + "[Variant(\"a\")] public sealed class A : R { [Version] public long Rev { get; set; } } [ExternalMapping(typeof(A), \"models\")] [ExternalColumn(\"Id\", \"id\", Key = true)] [ExternalColumn(\"Rev\", \"rev\")] public static partial class AMapping { }"),
        ("P35 variant own Version AND variant also Tabled", R + "[Table(\"t\")] [Variant(\"a\")] public sealed class A : R { [Version] public long Rev { get; set; } }"),
        ("E1 root embedded leaf [Version]", "public class V { [Version] public long Rev { get; set; } } [SingleTable(\"f\", \"kind\")] public abstract class R { public Guid Id { get; set; } [Embedded(\"h\")] public V Home { get; set; } = new(); } [Variant(\"a\")] public sealed class A : R { }"),
        ("E2 variant embedded leaf [Version]", R + "public class V { [Version] public long Rev { get; set; } } [Variant(\"a\")] public sealed class A : R { [Embedded(\"h\")] public V Home { get; set; } = new(); }"),
        ("E3 variant own Version + Index + class Index", R + "[Variant(\"a\")] public sealed class A : R { [Version] public long Rev { get; set; } [Index] public string Code { get; set; } = \"\"; }"),
        ("E5 virtual root Version, variant plain override and own extra Version", "[SingleTable(\"f\", \"kind\")] public abstract class R { public Guid Id { get; set; } [Version] public virtual long Rev { get; set; } } [Variant(\"a\")] public sealed class A : R { public override long Rev { get; set; } [Version] public long Other { get; set; } }"),
        ("E6 variant own [Key, Version] long on keyless root", "[SingleTable(\"f\", \"kind\")] public abstract class R { public string Name { get; set; } = \"\"; } [Variant(\"a\")] public sealed class A : R { [Key, Version] public long N { get; set; } }"),
        ("E7 variant own generated key typed Guid", R + "[Variant(\"a\")] public sealed class A : R { [Key, DatabaseGenerated] public Guid G { get; set; } }"),
        ("P36 two families, one with variant Version, one clean", R + "[Variant(\"a\")] public sealed class A : R { [Version] public long Rev { get; set; } } [SingleTable(\"g\", \"kind\")] public abstract class Q { public Guid Id { get; set; } [Version] public long Rev { get; set; } } [Variant(\"q\")] public sealed class QA : Q { }"),
    ];

    [Fact]
    public void Print()
    {
        var sb = new StringBuilder();
        foreach (var (name, source) in Probes)
        {
            var gen = Generate.Run(source);
            var ids = gen.Diagnostics.Select(d => d.Id).Order(StringComparer.Ordinal).ToArray();
            sb.AppendLine($"{name}: [{string.Join(",", ids)}] compileErrors={gen.CompileErrors.Count()}");
            foreach (var d in gen.Diagnostics) sb.AppendLine("    " + d.Id + " " + d.GetMessage());
            foreach (var c in gen.CompileErrors.Take(2)) sb.AppendLine("    CS " + c.Id + " " + c.GetMessage());
        }
        File.WriteAllText("/private/tmp/claude-501/-Users-para-work-tskr-libs-orm-lite/7d912221-254a-4d9b-9335-10933f9e005d/scratchpad/probe297.txt", sb.ToString());
    }
}
