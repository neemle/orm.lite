using Neemle.OrmLite.Tests.Unit.Mapping;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.SingleTable;

// ORML-516 and ORML-517 (Architecture Decision 0e5edb0e v1, D4, invariant I1): the two items are not one cause (a
// family member the generated code cannot name, and a depth that grows with a count) but one class: a declaration that
// ended in the ORMLITE031 net, which is reserved for a defect of the generator, instead of in generated source or in a
// diagnosis of the declaration. For every shape below the generator ends in what the row says, and never in
// ORMLITE031. A shape that still reached ORMLITE031 would be a cause of its own and is fixed in the same change.
public sealed class GeneratorFailureNetTests
{
    private const string Net = "ORMLITE031";

    private const string Root =
        "[SingleTable(\"f\", \"kind\")] public abstract class R { public Guid Id { get; set; } } ";

    private const string GenericRoot =
        "[SingleTable(\"f\", \"kind\")] public abstract class G<T> { public Guid Id { get; set; } } ";

    private static string Families(int count) => string.Concat(Enumerable.Range(0, count).Select(i =>
        "[SingleTable(\"f" + i + "\", \"kind\")] public abstract class R" + i + " { public Guid Id { get; set; } } "
        + "[Variant(\"a\")] public sealed class A" + i + " : R" + i + " { } "));

    private static string Own(int columns) => string.Concat(Enumerable.Range(0, columns)
        .Select(i => "public string C" + i + " { get; set; } = \"\"; "));

    public static TheoryData<string, string, string> Shapes => new()
    {
        { "a generic variant", Root + "[Variant(\"a\")] public sealed class A<T> : R { }", "ORMLITE025" },
        { "a generic root with a variant", GenericRoot + "[Variant(\"a\")] public sealed class A : G<int> { }",
            "ORMLITE025" },
        { "a variant nested in a generic type",
            Root + "public class Outer<T> { [Variant(\"a\")] public sealed class A : R { } }", "ORMLITE025" },
        { "a file-local variant", Root + "[Variant(\"a\")] file sealed class A : R { }", "ORMLITE025" },
        { "a private nested variant",
            Root + "public class Outer { [Variant(\"a\")] private sealed class A : R { } }", "ORMLITE025" },
        { "a generic variant with columns of its own",
            Root + "[Variant(\"a\")] public sealed class A<T> : R { public string X { get; set; } = \"\"; }",
            "ORMLITE025" },
        { "150 variants", GeneratedSourceGoldenTests.Family(150, false), "" },
        { "150 families of one variant", Families(150), "" },
        { "150 variants with a column each", GeneratedSourceGoldenTests.Family(150, true), "" },
        { "a variant of 150 columns", Root + "[Variant(\"a\")] public sealed class A : R { " + Own(150) + "}", "" },
        { "150 plain entities", GeneratedSourceGoldenTests.Entities(150), "" },
        { "an entity of 150 columns", GeneratedSourceGoldenTests.Columns(150), "" },
    };

    [Theory(DisplayName = "a declaration of each shape ends in generated source or a diagnosis, never in ORMLITE031")]
    [MemberData(nameof(Shapes))]
    public void No_shape_ends_in_the_net(string shape, string source, string expected)
    {
        var ids = MappingGenerator.Run(source).Diagnostics.Select(d => d.Id).Order(StringComparer.Ordinal).ToArray();

        Assert.DoesNotContain(Net, ids);
        Assert.True(string.Join(",", ids) == expected, shape + " gave " + string.Join(",", ids));
    }
}
