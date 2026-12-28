using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Neemle.OrmLite.Generator;
using Neemle.OrmLite;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Neemle.OrmLite.Tests;

internal static class JsonbGeneratorRun
{
    private const string EntityHeader = @"
using System;
using Neemle.OrmLite;
namespace Fixture;
";

    internal static (ImmutableArray<Diagnostic> Diagnostics, string Generated, Compilation Output) Run(string source)
    {
        var tree = CSharpSyntaxTree.ParseText(EntityHeader + source);

        var compilation = CSharpCompilation.Create(
            "JsonbGeneratorFixture",
            new[] { tree },
            GeneratorReferences.All,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary,
                nullableContextOptions: NullableContextOptions.Enable));

        var driver = CSharpGeneratorDriver.Create([new OrmGenerator().AsSourceGenerator()], null, null, GeneratorOptions.Pinned());
        var run = driver.RunGeneratorsAndUpdateCompilation(compilation, out var output, out _).GetRunResult();

        var generated = string.Join("\n", run.Results
            .SelectMany(r => r.GeneratedSources)
            .Select(s => s.SourceText.ToString()));

        return (run.Diagnostics, generated, output);
    }
}
