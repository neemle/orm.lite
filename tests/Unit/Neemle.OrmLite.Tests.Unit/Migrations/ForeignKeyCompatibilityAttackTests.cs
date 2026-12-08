// Provenance (ORML-278, FULL, round 1): reviewer-authored test source, placed unchanged except this header, the removal
// of the Skip constant and its two uses (ORML-379 renamed the unreleased overloads, so the published AddForeignKey is
// again the only member of its name).
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

public sealed class ForeignKeyCompatibilityAttackTests
{
    [Fact]
    public void Natural_delegate_inference_remains_source_compatible()
    {
        var control = ErrorsFor(
            "System.Func<string, string, string, string, string, MigrationBuilder>");
        Assert.True(control.Length == 0, string.Join("\n", control.Select(d => d.ToString())));

        var errors = ErrorsFor("var");

        Assert.True(
            errors.Length == 0,
            "Previously valid method-group inference no longer compiles:\n"
            + string.Join("\n", errors.Select(d => d.ToString())));
    }

    [Fact]
    public void Name_only_reflection_remains_unambiguous()
    {
        var method = typeof(MigrationBuilder).GetMethod(nameof(MigrationBuilder.AddForeignKey));

        Assert.NotNull(method);
        Assert.Equal(5, method!.GetParameters().Length);
        Assert.All(method.GetParameters(), p => Assert.Equal(typeof(string), p.ParameterType));
    }

    private static Diagnostic[] ErrorsFor(string delegateType)
    {
        var source =
            "using Neemle.OrmLite;\n"
            + "public static class Consumer\n"
            + "{\n"
            + "    public static void Capture(MigrationBuilder b)\n"
            + "    {\n"
            + "        " + delegateType + " add = b.AddForeignKey;\n"
            + "        add(\"fk\", \"child\", \"a\", \"parent\", \"id\");\n"
            + "    }\n"
            + "}\n";

        var references =
            (AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") as string ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Append(typeof(MigrationBuilder).Assembly.Location)
            .Distinct(StringComparer.Ordinal)
            .Select(path => (MetadataReference)MetadataReference.CreateFromFile(path))
            .ToArray();

        var compilation = CSharpCompilation.Create(
            "ForeignKeyCompatibilityFixture",
            new[]
            {
                CSharpSyntaxTree.ParseText(
                    source,
                    new CSharpParseOptions(LanguageVersion.CSharp12))
            },
            references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        return compilation.GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .ToArray();
    }
}
