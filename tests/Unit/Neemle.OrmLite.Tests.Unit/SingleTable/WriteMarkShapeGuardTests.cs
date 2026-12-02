using Neemle.OrmLite.Tests.Unit.Mapping;
using Neemle.OrmLite.Tests.Unit.WriteModel;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.SingleTable;

// ORML-297 (reviewer source of the section 803 FULL pass, admitted as guards): the refused write-mark shapes of a single-table
// family keep to exactly their one finding and still generate code that compiles (the rows with an own [Version] also kill the
// removal of the Version flag in SingleTableReader.Stripped), and the marks a root inherits reach every descriptor.
public sealed class WriteMarkShapeGuardTests
{
    private const string R = "[SingleTable(\"f\", \"kind\")] public abstract class R { public Guid Id { get; set; } } ";

    private const string RV = "[SingleTable(\"f\", \"kind\")] public abstract class R { public Guid Id { get; set; } [Version] public long Rev { get; set; } } ";

    private const string RG = "[SingleTable(\"f\", \"kind\")] public abstract class R { [Key, DatabaseGenerated] public long Id { get; set; } } ";

    private static string[] Ids(string source) => Generate.Run(source).Ids.Order(StringComparer.Ordinal).ToArray();

    public static TheoryData<string, string, string> Shapes => new()
    {
        { "own nullable version", R + "[Variant(\"a\")] public sealed class A : R { [Version] public long? Rev { get; set; } }", "ORMLITE055" },
        { "own int version", R + "[Variant(\"a\")] public sealed class A : R { [Version] public int Rev { get; set; } }", "ORMLITE055" },
        { "own init-only version", R + "[Variant(\"a\")] public sealed class A : R { [Version] public long Rev { get; init; } }", "ORMLITE055" },
        { "own version beside the root's", RV + "[Variant(\"a\")] public sealed class A : R { [Version] public long Other { get; set; } }", "ORMLITE055" },
        { "own version hiding the root's", RV + "[Variant(\"a\")] public sealed class A : R { [Version] public new long Rev { get; set; } }", "ORMLITE055" },
        { "own version on a root with a generated key", RG + "[Variant(\"a\")] public sealed class A : R { [Version] public long Rev { get; set; } }", "ORMLITE055" },
        { "own version on an override of an unversioned root property", "[SingleTable(\"f\", \"kind\")] public abstract class R { public Guid Id { get; set; } public virtual long Rev { get; set; } } [Variant(\"a\")] public sealed class A : R { [Version] public override long Rev { get; set; } }", "ORMLITE055" },
        { "version repeated on an override of the root's version", "[SingleTable(\"f\", \"kind\")] public abstract class R { public Guid Id { get; set; } [Version] public virtual long Rev { get; set; } } [Variant(\"a\")] public sealed class A : R { [Version] public override long Rev { get; set; } }", "" },
        { "plain override of the root's version", "[SingleTable(\"f\", \"kind\")] public abstract class R { public Guid Id { get; set; } [Version] public virtual long Rev { get; set; } } [Variant(\"a\")] public sealed class A : R { public override long Rev { get; set; } }", "" },
        { "own non-key generated beside the root's generated key", RG + "[Variant(\"a\")] public sealed class A : R { [DatabaseGenerated] public long Seq { get; set; } }", "ORMLITE041" },
        { "own generated key on a keyless root", "[SingleTable(\"f\", \"kind\")] public abstract class R { public string Name { get; set; } = \"\"; } [Variant(\"a\")] public sealed class A : R { [Key, DatabaseGenerated] public long Serial { get; set; } }", "ORMLITE055" },
    };

    [Theory(DisplayName = "refused write-mark shapes report the predicted id set and the generated code still compiles")]
    [MemberData(nameof(Shapes))]
    public void Refused_shapes(string label, string source, string expected)
    {
        var run = Generate.Run(source);

        var ids = string.Join(",", run.Ids.Order(StringComparer.Ordinal));
        Assert.True(expected == ids, label + ": expected [" + expected + "] observed [" + ids + "]");
        Assert.Empty(run.CompileErrors);
    }

    [Theory(DisplayName = "write marks the root inherits (base class, abstract override) reach every descriptor with no finding")]
    [InlineData("public abstract class Audited { [Version] public long Rev { get; set; } } [SingleTable(\"f\", \"kind\")] public abstract class R : Audited { public Guid Id { get; set; } } [Variant(\"a\")] public sealed class A : R { public string Text { get; set; } = \"\"; } [Variant(\"b\")] public sealed class B : R { public int N { get; set; } }", "version")]
    [InlineData("[SingleTable(\"f\", \"kind\")] public abstract class R { public Guid Id { get; set; } [Version] public abstract long Rev { get; set; } } [Variant(\"a\")] public sealed class A : R { public override long Rev { get; set; } public string Text { get; set; } = \"\"; } [Variant(\"b\")] public sealed class B : R { public override long Rev { get; set; } public int N { get; set; } }", "version")]
    [InlineData("public abstract class Keyed { [Key, DatabaseGenerated] public long Id { get; set; } } [SingleTable(\"f\", \"kind\")] public abstract class R : Keyed { } [Variant(\"a\")] public sealed class A : R { public string Text { get; set; } = \"\"; } [Variant(\"b\")] public sealed class B : R { public int N { get; set; } }", "generated")]
    [InlineData("[SingleTable(\"f\", \"kind\")] public abstract class R { [Key, DatabaseGenerated] public abstract long Id { get; set; } } [Variant(\"a\")] public sealed class A : R { public override long Id { get; set; } public string Text { get; set; } = \"\"; } [Variant(\"b\")] public sealed class B : R { public override long Id { get; set; } public int N { get; set; } }", "generated")]
    [InlineData("public abstract class Keyed { [Key(Order = 1)] public Guid T { get; set; } [Key(Order = 2)] public int No { get; set; } } [SingleTable(\"f\", \"kind\")] public abstract class R : Keyed { } [Variant(\"a\")] public sealed class A : R { public string Text { get; set; } = \"\"; } [Variant(\"b\")] public sealed class B : R { public int N { get; set; } }", "composite")]
    public void Inherited_marks_reach_every_descriptor(string source, string shape)
    {
        var family = FamilyDescriptors.Of(source);

        foreach (var d in family.All)
        {
            Assert.Equal(shape == "version", d.Version is not null);
            Assert.Equal(shape == "generated", d.KeyGenerated);
            Assert.Equal(shape == "composite", d.IsCompositeKey);
        }
    }
}
