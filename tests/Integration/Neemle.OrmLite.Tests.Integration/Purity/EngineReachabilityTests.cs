using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Neemle.OrmLite.Tests.Integration.Purity;

// ORML-320 (ORML-161 AD4): every test method of the Integration assembly reaches a symbol of tests/engine-apis.txt through
// the call graph of its own IL, and the check refuses an engine-free test (proved on planted tests compiled in memory).
public sealed class EngineReachabilityTests
{
    private static string Free(IEnumerable<(string Method, bool Reaches)> judged) =>
        string.Join("\n", judged.Where(j => !j.Reaches).Select(j => j.Method).Order(StringComparer.Ordinal));

    [Fact(DisplayName = "every test method of the Integration assembly reaches an engine API of tests/engine-apis.txt")]
    public void Every_integration_test_reaches_an_engine_api()
    {
        var judged = EngineReachability.Analyze(typeof(EngineReachabilityTests).Assembly.Location, EngineApis.Ids());
        Assert.True(judged.Count > 100, "the check found " + judged.Count + " test methods, it is not reading this assembly");
        var free = Free(judged);
        Assert.True(free.Length == 0, "these Integration tests reach no engine API (they run on doubles: move them to tests/Unit):\n" + free);
    }

    private const string Source = """
        using System;
        using System.IO;
        using System.Threading.Tasks;
        using Xunit;

        namespace Neemle.OrmLite.Tests.Integration.ConsumerBuild
        {
            internal static class ConsumerBuild { public static int Build(string source) => source.Length; }
        }

        namespace Planted
        {
            public class Fixture { public void Start() { File.WriteAllText("x", "y"); } }
            public class Base { protected void Touch() { File.Delete("x"); } }

            public class Plain
            {
                [Fact] public void Free() { var x = 1 + 1; Assert.Equal(2, x); }
                [Fact] public void Using() { File.WriteAllText("x", "y"); }
                [Fact] public async Task FreeAsync() { await Task.Delay(1); Assert.True(true); }
                [Fact] public async Task UsingAsync() { await Task.Delay(1); File.WriteAllText("x", "y"); }
                [Fact] public void Closure() { Action a = () => File.WriteAllText("x", "y"); a(); }
                [Fact] public void FreeClosure() { Action a = () => Console.Write(""); a(); }
                [Theory, InlineData(1)] public void UsingTheory(int n) { File.WriteAllText("x", n.ToString()); }
                [Theory, InlineData(1)] public void FreeTheory(int n) { Assert.Equal(1, n); }
                [Fact] public void OnlyHarness() { Neemle.OrmLite.Tests.Integration.ConsumerBuild.ConsumerBuild.Build("x"); }
                [Fact] public void ViaHelper() { Helper(); }
                private void Helper() { File.WriteAllText("x", "y"); }
                [Fact] public void FreeHelper() { FreeOne(); }
                private void FreeOne() { }
                public void NotATest() { File.WriteAllText("x", "y"); }
            }

            public class WithFixture : Xunit.IClassFixture<Fixture>
            {
                private readonly Fixture _f;
                public WithFixture(Fixture f) { _f = f; }
                [Fact] public void ViaFixture() { _f.Start(); }
                [Fact] public void FixtureTakenNeverUsed() { Assert.True(true); }
                [Fact] public async Task ViaFixtureAsync() { await Task.Delay(1); _f.Start(); }
            }

            public class WithBase : Base
            {
                [Fact] public void ViaBase() { Touch(); }
            }

            public abstract class Suite<T> where T : Fixture
            {
                protected abstract T Make();
                protected void Helper() { File.Delete("x"); }
                [Fact] public void ViaGenericBase() { Make().Start(); }
            }

            public sealed class SuiteOfFixture : Suite<Fixture>
            {
                protected override Fixture Make() => new Fixture();
                [Fact] public void CallsGenericBaseMember() { Helper(); }
            }

            public class Mixed
            {
                public int Pure => 1;
                [Fact] public void EngineTest() { File.Delete("x"); }
            }
            public class TouchesMixed { [Fact] public void OnlyThePurePart() { Assert.Equal(1, new Mixed().Pure); } }

            public class Http { [Fact] public void UsingHttp() { using var c = new System.Net.Http.HttpClient(); } }

            public class StaticSetup
            {
                static StaticSetup() { File.Delete("x"); }
                [Fact] public void Pure() { Assert.True(true); }
            }

            public interface IRun { void Go(); }
            public sealed class Runner : IRun { public void Go() { File.WriteAllText("x", "y"); } }
            public class ViaInterface
            {
                // the implementation is never named: only the interface call leads to it
                private static IRun Resolve() => (IRun)Activator.CreateInstance(Type.GetType("Planted.Runner")!)!;
                [Fact] public void Dispatch() { Resolve().Go(); }
            }

            public class FixtureInit
            {
                public int Value => 1;
                public Task InitializeAsync() { File.WriteAllText("x", "y"); return Task.CompletedTask; }
            }
            public class WithInitFixture : Xunit.IClassFixture<FixtureInit>
            {
                private readonly FixtureInit _f;
                public WithInitFixture(FixtureInit f) { _f = f; }
                [Fact] public void ViaFixtureMember() { Assert.Equal(1, _f.Value); }
                [Fact] public void NeverTouches() { Assert.True(true); }
            }

            public class BaseInit
            {
                protected BaseInit() { File.Delete("x"); }
                protected int Pure() => 1;
            }
            public class WithBaseInit : BaseInit
            {
                [Fact] public void ViaBaseMember() { Assert.Equal(1, Pure()); }
            }
        }
        """;

    private static byte[] Compile(OptimizationLevel level) => Compile(level, Source, "Planted");

    private static byte[] Compile(OptimizationLevel level, string source, string name)
    {
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Select(p => MetadataReference.CreateFromFile(p));
        var compilation = CSharpCompilation.Create(name, [CSharpSyntaxTree.ParseText(source)], references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: level));
        using var stream = new MemoryStream();
        var emitted = compilation.Emit(stream);
        Assert.True(emitted.Success, string.Join("\n", emitted.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)));
        return stream.ToArray();
    }

    private static Dictionary<string, bool> Planted(OptimizationLevel level) =>
        EngineReachability.Analyze(Compile(level), EngineApis.Ids()).ToDictionary(j => j.Method, j => j.Reaches);

    [Theory(DisplayName = "an engine-free planted test is refused")]
    [InlineData(OptimizationLevel.Release, "Planted.Plain.Free")]
    [InlineData(OptimizationLevel.Release, "Planted.Plain.FreeAsync")]
    [InlineData(OptimizationLevel.Release, "Planted.Plain.FreeClosure")]
    [InlineData(OptimizationLevel.Release, "Planted.Plain.FreeTheory")]
    [InlineData(OptimizationLevel.Release, "Planted.Plain.FreeHelper")]
    [InlineData(OptimizationLevel.Release, "Planted.WithFixture.FixtureTakenNeverUsed")]
    [InlineData(OptimizationLevel.Release, "Planted.WithInitFixture.NeverTouches")]
    [InlineData(OptimizationLevel.Release, "Planted.TouchesMixed.OnlyThePurePart")]
    [InlineData(OptimizationLevel.Debug, "Planted.Plain.Free")]
    [InlineData(OptimizationLevel.Debug, "Planted.Plain.FreeAsync")]
    [InlineData(OptimizationLevel.Debug, "Planted.Plain.FreeClosure")]
    [InlineData(OptimizationLevel.Debug, "Planted.WithFixture.FixtureTakenNeverUsed")]
    public void An_engine_free_test_is_refused(OptimizationLevel level, string method) =>
        Assert.False(Planted(level)[method], method + " reaches no engine API and must be refused");

    [Theory(DisplayName = "an engine-using planted test is accepted, through a state machine, a closure, a fixture, a base class or the harness")]
    [InlineData(OptimizationLevel.Release, "Planted.Plain.Using")]
    [InlineData(OptimizationLevel.Release, "Planted.Plain.UsingAsync")]
    [InlineData(OptimizationLevel.Release, "Planted.Plain.Closure")]
    [InlineData(OptimizationLevel.Release, "Planted.Plain.UsingTheory")]
    [InlineData(OptimizationLevel.Release, "Planted.Plain.OnlyHarness")]
    [InlineData(OptimizationLevel.Release, "Planted.Plain.ViaHelper")]
    [InlineData(OptimizationLevel.Release, "Planted.WithFixture.ViaFixture")]
    [InlineData(OptimizationLevel.Release, "Planted.WithFixture.ViaFixtureAsync")]
    [InlineData(OptimizationLevel.Release, "Planted.WithBase.ViaBase")]
    [InlineData(OptimizationLevel.Release, "Planted.SuiteOfFixture.CallsGenericBaseMember")]
    [InlineData(OptimizationLevel.Release, "Planted.Http.UsingHttp")]
    [InlineData(OptimizationLevel.Release, "Planted.StaticSetup.Pure")]
    [InlineData(OptimizationLevel.Release, "Planted.WithInitFixture.ViaFixtureMember")]
    [InlineData(OptimizationLevel.Release, "Planted.WithBaseInit.ViaBaseMember")]
    [InlineData(OptimizationLevel.Release, "Planted.Suite`1.ViaGenericBase")]
    [InlineData(OptimizationLevel.Release, "Planted.ViaInterface.Dispatch")]
    [InlineData(OptimizationLevel.Debug, "Planted.Plain.Using")]
    [InlineData(OptimizationLevel.Debug, "Planted.Plain.UsingAsync")]
    [InlineData(OptimizationLevel.Debug, "Planted.Plain.Closure")]
    [InlineData(OptimizationLevel.Debug, "Planted.Plain.OnlyHarness")]
    [InlineData(OptimizationLevel.Debug, "Planted.WithFixture.ViaFixtureAsync")]
    public void An_engine_using_test_is_accepted(OptimizationLevel level, string method) =>
        Assert.True(Planted(level)[method], method + " reaches an engine API and must be accepted");

    [Fact(DisplayName = "a method without a Fact or Theory attribute is not judged as a test")]
    public void A_non_test_method_is_not_judged() =>
        Assert.DoesNotContain("Planted.Plain.NotATest", Planted(OptimizationLevel.Release).Keys);

    [Fact(DisplayName = "the check holds no list of its own: with the entry removed, the planted engine-using test is refused")]
    public void The_list_is_the_only_source()
    {
        var ids = EngineApis.Ids().Where(i => i != "M:System.IO.File.WriteAllText(System.String,System.String)").ToList();
        var judged = EngineReachability.Analyze(Compile(OptimizationLevel.Release), ids).ToDictionary(j => j.Method, j => j.Reaches);
        Assert.False(judged["Planted.Plain.Using"]);
    }

    // a test is judged by the calls it makes, not by the members of a type it touched
    private const string LedgerSource = """
        using System.IO;
        using Xunit;

        namespace Planted2
        {
            // Add is the only member this assembly ever calls; Wipe is dead here.
            public class Ledger
            {
                public int Add(int a, int b) => a + b;
                public void Wipe() { File.Delete("x"); }
            }

            public class UsesLedger
            {
                [Fact] public void OnlyAdds() { Assert.Equal(3, new Ledger().Add(1, 2)); }
            }
        }
        """;

    [Theory(DisplayName = "a test that calls only a pure member of a helper type is refused although that type holds an unused engine member")]
    [InlineData(OptimizationLevel.Release)]
    [InlineData(OptimizationLevel.Debug)]
    public void A_pure_call_is_not_credited_with_an_unused_engine_member(OptimizationLevel level)
    {
        var judged = EngineReachability.Analyze(Compile(level, LedgerSource, "Planted2"), EngineApis.Ids()).ToDictionary(j => j.Method, j => j.Reaches);
        Assert.True(judged.ContainsKey("Planted2.UsesLedger.OnlyAdds"), "the planted test was not judged: " + string.Join(", ", judged.Keys));
        Assert.False(judged["Planted2.UsesLedger.OnlyAdds"],
            "OnlyAdds reaches File.Delete only through the class-hierarchy rule, never through a call it makes");
    }
}
