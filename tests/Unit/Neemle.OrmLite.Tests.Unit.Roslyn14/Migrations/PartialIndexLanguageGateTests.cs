using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Neemle.OrmLite.Tests.Unit.Roslyn14.Migrations;

// ORML-356. The residual of ORML-279: [OverloadResolutionPriority(-1)] on the four filtered
// CreateIndex/CreateUniqueIndex overloads restores the binding of two untyped nulls after the table name from C# 13
// (PartialIndexCompilationAttackTests), and a consumer that pins LangVersion 12 or lower still gets CS0121 and casts
// the null (docs/migrations.md and the CHANGELOG say so). This class pins that statement on the compiler that honours
// the attribute: the same four shapes at C# 12 are ambiguous on Roslyn 4.14 too, so the residual is a fact of the
// language version and not an artefact of the older compiler of the Unit project.
public sealed class PartialIndexLanguageGateTests
{
    [Theory]
    [InlineData("CreateIndex", "null, null")]
    [InlineData("CreateUniqueIndex", "null, null")]
    [InlineData("CreateIndex", "null, default")]
    [InlineData("CreateUniqueIndex", "null, default")]
    public void Two_untyped_nulls_stay_ambiguous_at_csharp_12(string methodName, string arguments)
    {
        var compilation = ConsumerCompilation.Compile(
            $"b.{methodName}(\"i\", \"t\", {arguments});", LanguageVersion.CSharp12);

        var errors = compilation.GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .ToArray();

        var error = Assert.Single(errors);
        Assert.Equal("CS0121", error.Id);
        Assert.Contains(methodName, error.GetMessage(), StringComparison.Ordinal);
        // the ambiguity is the one the attribute resolves: a filtered overload (the one with the IndexCondition parameter)
        // is among the candidates, not two unfiltered ones
        Assert.Contains("IndexCondition", error.GetMessage(), StringComparison.Ordinal);
    }
}
