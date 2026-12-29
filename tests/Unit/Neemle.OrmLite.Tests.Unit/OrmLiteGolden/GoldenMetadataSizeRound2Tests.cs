// §803 FULL, ORML-335, round 2 (fourth pass). Reviewer source, unchanged but for this header.
using System.IO;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Neemle.OrmLite.Tests.MigrationReversibility;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.OrmLiteGolden;

public sealed class GoldenMetadataSizeRound2Tests
{
    [Fact]
    public void Capture_refuses_an_unemittable_metadata_name()
    {
        var name = new string('\u4E00', 400);
        var text = "internal sealed class " + name + " {}";

        var probe = MigrationGeneratorRun.Run("").Output
            .RemoveAllSyntaxTrees()
            .AddSyntaxTrees(CSharpSyntaxTree.ParseText(text));

        Assert.DoesNotContain(probe.GetDiagnostics(),
            d => d.Severity == DiagnosticSeverity.Error);

        using var stream = new MemoryStream();
        var emitted = probe.Emit(stream);

        Assert.False(emitted.Success);
        Assert.Contains(emitted.Diagnostics, d => d.Id == "CS7013");

        var root = RuntimeSources.LibraryRoot();
        var generated = GoldenSources.Generate(root);

        generated.Add(("GoldenMetadataSizeProbe.g.cs", text));

        Assert.NotNull(GoldenSources.CaptureRefusal(root, generated));
    }
}
