using Microsoft.CodeAnalysis;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Mapping;

// The constructor the generated `new T()` binds to (ORML-261, TL ruling f4a7c765 R1-3): the parameterless one, otherwise
// the only one callable without arguments. Two or more of those with no parameterless one are refused with their own
// reason, under the id of each path: ORMLITE024 for a [Table] entity, ORMLITE050 for an embedded class, ORMLITE053 for an
// externally mapped model.
public sealed class ConstructorBindingTests
{
    private const string Reason = "more than one constructor can be called without arguments";

    private static string Table(string constructors) =>
        "[Table(\"t\")] public class M { " + constructors + " public Guid Id { get; set; } }";

    private static string Embedded(string constructors) =>
        "public class M { " + constructors + " public string? City { get; set; } } "
        + "[Table(\"t\")] public class T { public Guid Id { get; set; } [Embedded(\"home\")] public M? Home { get; set; } }";

    private static string External(string constructors) =>
        "public class M { " + constructors + " public Guid Id { get; set; } } "
        + "[ExternalMapping(typeof(M), \"t\")] [ExternalColumn(nameof(M.Id), \"id\", Key = true)] public static partial class MMap { }";

    private static string Shape(string shape, string constructors) => shape switch
    {
        "table" => Table(constructors),
        "embedded" => Embedded(constructors),
        _ => External(constructors),
    };

    [Theory(DisplayName = "two constructors callable without arguments and no parameterless one are refused with their own reason")]
    [InlineData("table", "public M(int a = 0) { } public M(string a = \"\") { }", "ORMLITE024")]
    [InlineData("table", "public M(int a = 0) { } public M(params int[] a) { }", "ORMLITE024")]
    [InlineData("embedded", "public M(int a = 0) { } public M(string a = \"\") { }", "ORMLITE050")]
    [InlineData("external", "public M(int a = 0) { } public M(string a = \"\") { }", "ORMLITE053")]
    public void Ambiguous_construction_is_refused(string shape, string constructors, string id)
    {
        var run = MappingGenerator.Run(Shape(shape, constructors));

        var error = run.Single(id);
        Assert.Equal(DiagnosticSeverity.Error, error.Severity);
        Assert.Contains(Reason + " and none is parameterless", error.GetMessage());
        Assert.DoesNotContain(run.Output.GetDiagnostics(), d => d.Id == "CS0121");
    }

    [Fact(DisplayName = "a [Table] entity with an ambiguous construction keeps a Map that says why it throws")]
    public void Ambiguous_entities_keep_a_throwing_map()
    {
        var run = MappingGenerator.Run(Table("public M(int a = 0) { } public M(string a = \"\") { }"));

        Assert.Contains("M cannot be built from a row because " + Reason + ", so reading it is not supported",
            run.Generated);
    }

    [Fact(DisplayName = "an externally mapped model with an ambiguous construction gets no repository")]
    public void Ambiguous_external_models_are_withheld()
    {
        var run = MappingGenerator.Run(External("public M(int a = 0) { } public M(string a = \"\") { }"));

        Assert.DoesNotContain("class MOrm", run.Generated);
        Assert.DoesNotContain("partial class MMap", run.Generated);
    }

    [Theory(DisplayName = "a parameterless constructor beside one that takes only optional parameters is the one called")]
    [InlineData("table")]
    [InlineData("embedded")]
    [InlineData("external")]
    public void The_parameterless_constructor_wins(string shape)
    {
        var run = MappingGenerator.Run(Shape(shape, "public M() { } public M(int a = 0) { }"));

        Assert.Empty(run.Diagnostics);
        run.Load();
    }
}
