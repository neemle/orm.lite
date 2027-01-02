using Neemle.OrmLite.Generator;

namespace Neemle.OrmLite.Tests.Unit.Gaps.GeneratorAccessToIdentifiers;

// The analyzer reads [RequiresCapability] by its full name, so a fixture without the library declares constructors the
// library does not have and shows which of them states a capability.
public sealed class RequiredCapabilityAttributeTests
{
    private const string Declarations = """
        namespace Neemle.OrmLite
        {
            public enum Capability { Sequence }
            [System.AttributeUsage(System.AttributeTargets.Method)]
            public sealed class RequiresCapabilityAttribute : System.Attribute
            {
                public RequiresCapabilityAttribute() { }
                public RequiresCapabilityAttribute(Capability capability) { }
                public RequiresCapabilityAttribute(string name) { }
                public RequiresCapabilityAttribute(Capability capability, int since) { }
            }
        }

        """;

    [Fact(DisplayName = "one constant member of one argument states a capability; any other form states none")]
    public async Task Only_a_named_member_states_a_capability()
    {
        const string source = Declarations + """
            public static class Lib
            {
                [Neemle.OrmLite.RequiresCapability(Neemle.OrmLite.Capability.Sequence)] public static void Named() { }
                [Neemle.OrmLite.RequiresCapability] public static void Bare() { }
                [Neemle.OrmLite.RequiresCapability(Neemle.OrmLite.Capability.Sequence, 1)] public static void Dated() { }
                [Neemle.OrmLite.RequiresCapability((Neemle.OrmLite.Capability)99)] public static void Undefined() { }
                [Neemle.OrmLite.RequiresCapability("Sequence")] public static void Spelled() { }
            }
            public static class Use
            {
                public static void Run() { Lib.Named(); Lib.Bare(); Lib.Dated(); Lib.Undefined(); Lib.Spelled(); }
            }
            """;

        var found = await Analyze(source);

        Slice.Same(
            [
                Slice.Error(
                    Slice.At(source, "{ ", "Lib.Named()"), "ORMLITE016",
                    "'Lib.Named' needs the Sequence capability; provider 'review' does not support it. Take 'review' "
                    + "out of OrmLiteProviders, or guard the call for that provider and suppress ORMLITE016 around it."),
            ],
            found);
    }

    [Fact(DisplayName = "an argument that does not bind states no capability and does not fail the analyzer")]
    public async Task An_unbound_argument_states_nothing()
    {
        const string source = Declarations + """
            public static class Lib
            {
                [Neemle.OrmLite.RequiresCapability(Nothing)] public static void Broken() { }
            }
            public static class Use { public static void Run() { Lib.Broken(); } }
            """;

        var found = await Analyze(source, "CS0103");

        Slice.Same([], found);
    }

    private static Task<IReadOnlyList<string>> Analyze(string source, params string[] inputErrors) => Slice.Analyze(
        new CapabilityAnalyzer(), Slice.Compilation(source, Slice.WithoutTheLibrary),
        [Slice.Text("ormlite.capabilities.review.txt", "Sequence=None\n")], [("OrmLiteProviders", "review")],
        inputErrors);
}
