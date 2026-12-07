using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// ORML-379: what the three family guard classes (ForeignKeyFamilyMatrixTests, DropForeignKeyFamilyTests, DeleteDataFamilyTests) share.
// Members are named by STRING, never by nameof: on a tree where a name was renamed back or never moved the guard then fails at
// assertion level (red for the stated reason) instead of failing the build of the whole project.
internal static class FamilyFixture
{
    internal static MethodInfo[] Public(string name) =>
        typeof(MigrationBuilder).GetMethods().Where(m => m.Name == name).ToArray();

    internal static Type[] ParameterTypes(MethodInfo method) => method.GetParameters().Select(p => p.ParameterType).ToArray();

    internal static string[] ParameterNames(MethodInfo method) => method.GetParameters().Select(p => p.Name!).ToArray();

    internal static bool HasPriority(MethodInfo method) =>
        method.GetCustomAttributes(inherit: false).Any(a => a.GetType().Name == "OverloadResolutionPriorityAttribute");

    // Compiles one static method body over a MigrationBuilder named b, under C# 12, and returns the compile errors.
    internal static Diagnostic[] ErrorsFor(string statements)
    {
        var source =
            "using Neemle.OrmLite;\n"
            + "public static class Consumer\n{\n"
            + "    public static void Capture(MigrationBuilder b)\n    {\n" + statements + "\n    }\n}\n";
        var references =
            (AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") as string ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Append(typeof(MigrationBuilder).Assembly.Location)
            .Distinct(StringComparer.Ordinal)
            .Select(path => (MetadataReference)MetadataReference.CreateFromFile(path))
            .ToArray();
        var compilation = CSharpCompilation.Create(
            "FamilyFixture",
            [CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.CSharp12))],
            references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        return compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
    }

    // The member each invocation of the body binds to, as "Name(type, type, ...)" in source order, under C# 12 (a body that does not
    // compile reports the best candidate the compiler chose, if any). Tells WHICH overload a call shape reaches.
    internal static string[] BoundMembers(string statements)
    {
        var source =
            "using Neemle.OrmLite;\n"
            + "public static class Consumer\n{\n"
            + "    public static void Capture(MigrationBuilder b)\n    {\n" + statements + "\n    }\n}\n";
        var references =
            (AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") as string ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Append(typeof(MigrationBuilder).Assembly.Location)
            .Distinct(StringComparer.Ordinal)
            .Select(path => (MetadataReference)MetadataReference.CreateFromFile(path))
            .ToArray();
        var tree = CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.CSharp12));
        var compilation = CSharpCompilation.Create(
            "FamilyFixtureBinding", [tree], references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var model = compilation.GetSemanticModel(tree);
        return tree.GetRoot().DescendantNodes().OfType<Microsoft.CodeAnalysis.CSharp.Syntax.InvocationExpressionSyntax>()
            .Select(call => model.GetSymbolInfo(call).Symbol as IMethodSymbol)
            .Select(m => m is null ? "(unbound)" : m.Name + "(" + string.Join(", ", m.Parameters.Select(
                p => (p.IsParams ? "params " : "") + p.Type.ToDisplayString())) + ")")
            .ToArray();
    }

    internal static string Joined(Diagnostic[] errors) => string.Join("\n", errors.Select(d => d.ToString()));
}
