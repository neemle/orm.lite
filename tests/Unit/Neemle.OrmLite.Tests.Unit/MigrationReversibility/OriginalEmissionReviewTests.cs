// §803 FULL, ORML-335, round 1 (fourth pass). Reviewer source, unchanged but for this header.
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Neemle.OrmLite.Tests.MigrationReversibility;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.MigrationReversibility;

public sealed class OriginalEmissionReviewTests
{
    [Fact]
    public void Invalid_initializer_cannot_escape_original_emit_check()
    {
        const string source = """
            namespace Neemle.OrmLite.Generated
            {
                internal static class OrmMigrationsInit
                {
                    [System.Runtime.CompilerServices.ModuleInitializer]
                    internal static int Init() => 1;
                }

                internal static class ProbeMigrations
                {
                    public static global::Neemle.OrmLite.MigrationContribution[]
                        Contributions =
                            new global::Neemle.OrmLite.MigrationContribution[0];
                }
            }
            """;

        var references = MigrationGeneratorRun.Run("").Output.References;
        var output = CSharpCompilation.Create(
            "Probe",
            new[] { CSharpSyntaxTree.ParseText(source) },
            references,
            new CSharpCompilationOptions(
                OutputKind.DynamicallyLinkedLibrary));

        Assert.Contains(output.GetDiagnostics(), d => d.Id == "CS8815");

        Assert.ThrowsAny<Xunit.Sdk.XunitException>(() =>
            MigrationGeneratorRun.GeneratedContributions(
                output, unlisted: true));
    }
}
