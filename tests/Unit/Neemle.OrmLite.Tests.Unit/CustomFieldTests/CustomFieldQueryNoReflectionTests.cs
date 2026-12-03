using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Neemle.OrmLite.Tests.Unit.Gates;

namespace Neemle.OrmLite.Tests.Unit.CustomFieldTests;

/// <summary>
/// ORML-311 AC7 on the Unit tier (the Native AOT publish of tests/AotSmoke, which runs these queries, is the build proof of
/// the CI job): the sources of the custom-field query markers call no reflection or dynamic-code API. A generic argument is
/// read from the call with GetGenericArguments, which reads metadata the call site already carries, and every type is told
/// apart by typeof comparison (CustomFieldKinds), as in ORML-310; GetType() of a value only names it in a message.
/// </summary>
public sealed class CustomFieldQueryNoReflectionTests
{
    private static readonly string[] Sources =
    [
        "src/Runtime/CustomFieldKind.cs", "src/Runtime/CustomFieldKinds.cs", "src/Runtime/CustomFieldMarkers.cs",
        "src/Runtime/PredicateTranslator.CustomFields.cs",
    ];

    private static readonly HashSet<string> Forbidden = new(StringComparer.Ordinal)
    {
        "MakeGenericMethod", "MakeGenericType", "GetMethod", "GetMethods", "GetProperty", "GetProperties", "GetField", "GetFields",
        "GetMember", "GetMembers", "GetConstructor", "GetConstructors", "GetCustomAttribute", "GetCustomAttributes", "Invoke",
        "DynamicInvoke", "CreateInstance", "Activator", "Compile", "DefineMethod", "Emit", "GetTypeFromHandle",
        "LoadFrom", "Load", "Assembly", "InvokeMember",
    };

    [Fact(DisplayName = "AC7 the custom-field query sources name no reflection or dynamic-code API")]
    public void No_reflection_api_is_called()
    {
        var root = GeneratorRoslynParseCensusTests.Root();
        foreach (var source in Sources)
        {
            var text = File.ReadAllText(Path.Combine(root, source));
            var names = CSharpSyntaxTree.ParseText(text).GetRoot().DescendantNodes().OfType<IdentifierNameSyntax>()
                .Select(n => n.Identifier.ValueText).Where(Forbidden.Contains).Distinct().ToList();

            Assert.True(names.Count == 0, source + " names " + string.Join(", ", names));
        }
    }

    [Fact(DisplayName = "AC7 the guard sees a reflection call: a source that calls one is caught")]
    public void The_guard_sees_a_reflection_call()
    {
        var text = "class C { void M(System.Type t) { t.GetMethod(\"x\"); System.Activator.CreateInstance(t); } }";
        var names = CSharpSyntaxTree.ParseText(text).GetRoot().DescendantNodes().OfType<IdentifierNameSyntax>()
            .Select(n => n.Identifier.ValueText).Where(Forbidden.Contains).Distinct().ToList();

        Assert.Equal(["GetMethod", "Activator", "CreateInstance"], names);
    }
}
