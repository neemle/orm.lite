using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Neemle.OrmLite.Tests.Unit.Roslyn14;

// The consumer compile of this harness: a body is placed in Consumer.Run(MigrationBuilder b) of a library that
// references the runtime assembly, and parsed at the language version the test names. The version is a parameter
// because the point of this project is to compile at two of them (C# 13 honours OverloadResolutionPriority, C# 12
// does not). Not shared with the Unit project, whose admitted tests keep their own copies.
internal static class ConsumerCompilation
{
    internal static CSharpCompilation Compile(string body, LanguageVersion language)
    {
        var platform =
            (AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") as string ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);

        var references = platform
            .Append(typeof(MigrationBuilder).Assembly.Location)
            .Distinct(StringComparer.Ordinal)
            .Select(p => (MetadataReference)MetadataReference.CreateFromFile(p))
            .ToArray();

        var source =
            "using Neemle.OrmLite;\n" +
            "public static class Consumer {\n" +
            "  public static void Run(MigrationBuilder b) {\n" +
            body + "\n  }\n}\n";

        return CSharpCompilation.Create(
            "PartialIndexConsumer",
            [CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(language))],
            references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
    }
}
