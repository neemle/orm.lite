using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Neemle.OrmLite.Tests.Unit.Gaps.GeneratorAccessToIdentifiers;

// The guard around every emit step, run inside a generator of this test with a real production context.
public sealed class GeneratorGuardTests
{
    private static readonly Action<SourceProductionContext, string, Action> Guard = Slice.Internal("GeneratorGuard")
        .GetMethod("Run", BindingFlags.Static | BindingFlags.NonPublic)!
        .CreateDelegate<Action<SourceProductionContext, string, Action>>();

    [Fact(DisplayName = "a step that succeeds writes its source and reports nothing")]
    public void Success_passes_through()
    {
        var run = Run(spc => Guard(spc, "Probe", () => spc.AddSource("probe.g.cs", "// written")));

        Slice.Same([], run.Diagnostics.Select(Slice.Line));
        Slice.InOrder(["// written"], run.GeneratedTrees.Select(t => t.ToString()));
    }

    [Theory(DisplayName = "a step that throws is reported with the type of the exception and the first line of its message")]
    [InlineData("boom", "boom")]
    [InlineData("first\r\nsecond", "first")]
    [InlineData("first\nsecond", "first")]
    [InlineData("first\rsecond", "first")]
    [InlineData("\nsecond", "")]
    public void A_failure_is_a_diagnostic(string message, string shown)
    {
        var run = Run(spc => Guard(spc, "Probe", () => throw new InvalidOperationException(message)));

        Slice.Same(
            [
                Slice.Error(
                    Slice.Nowhere, "ORMLITE031",
                    "Probe failed on this input and produced no output: InvalidOperationException: " + shown
                    + ". This is a defect of the generator, not of your declarations; report it together with the "
                    + "declaration that triggers it."),
            ],
            run.Diagnostics.Select(Slice.Line));
    }

    [Fact(DisplayName = "the reported type is the type that was thrown")]
    public void Another_type_of_failure_keeps_its_own_name()
    {
        var run = Run(spc => Guard(spc, "Check", () => throw new NotSupportedException("other")));

        Slice.Same(
            [
                Slice.Error(
                    Slice.Nowhere, "ORMLITE031",
                    "Check failed on this input and produced no output: NotSupportedException: other. This is a defect "
                    + "of the generator, not of your declarations; report it together with the declaration that "
                    + "triggers it."),
            ],
            run.Diagnostics.Select(Slice.Line));
    }

    [Theory(DisplayName = "a cancellation leaves the guard and is not reported")]
    [InlineData(false)]
    [InlineData(true)]
    public void A_cancellation_is_not_swallowed(bool task)
    {
        Exception? left = null;

        var run = Run(spc => left = Record.Exception(() => Guard(
            spc, "Probe", () => throw (task ? new TaskCanceledException() : new OperationCanceledException()))));

        Assert.IsAssignableFrom<OperationCanceledException>(left);
        Slice.Same([], run.Diagnostics.Select(Slice.Line));
    }

    private static GeneratorDriverRunResult Run(Action<SourceProductionContext> step) => CSharpGeneratorDriver
        .Create(new Probe(step)).RunGenerators(Slice.Compilation("public class Nothing { }")).GetRunResult();

    private sealed class Probe(Action<SourceProductionContext> step) : IIncrementalGenerator
    {
        public void Initialize(IncrementalGeneratorInitializationContext context) =>
            context.RegisterSourceOutput(context.CompilationProvider, (spc, _) => step(spc));
    }
}
