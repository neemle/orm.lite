using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Neemle.OrmLite.Tests.Unit.Mapping;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.RelationLoading;

public sealed class NullableReferenceLoaderTests
{
    private const string Fixture =
        "[Table(\"targets\")] public class Target { public Guid Id { get; set; } } "
        + "[Table(\"mixed\")] public class Mixed { public Guid Id { get; set; } "
        + "public Guid? FirstId { get; set; } [Reference(\"FirstId\")] public Target? First { get; set; } "
        + "public Guid? SecondId { get; set; } [Reference(\"SecondId\")] public Target? Second { get; set; } "
        + "public Guid ThirdId { get; set; } [Reference(\"ThirdId\")] public Target? Third { get; set; } "
        + "public Guid? FourthId { get; set; } [Reference(\"FourthId\")] public Target? Fourth { get; set; } } "
        + "[Table(\"trailing\")] public class Trailing { public Guid Id { get; set; } "
        + "public Guid? LastId { get; set; } [Reference(\"LastId\")] public Target? Last { get; set; } }";

    private static string Compact(SyntaxNode node) => string.Concat(node.ToString().Where(c => !char.IsWhiteSpace(c)));

    private static bool ReadsWithOptions(MethodDeclarationSyntax method) =>
        method.ParameterList.Parameters.Any(
            p => p.Type!.ToString().EndsWith("RelationReadOptions", StringComparison.Ordinal));

    private static MethodDeclarationSyntax[] Methods(MappingGenerator run, string type) =>
        run.Output.SyntaxTrees.SelectMany(t => t.GetRoot().DescendantNodes()).OfType<ClassDeclarationSyntax>()
            .Where(c => c.Identifier.ValueText == type)
            .SelectMany(c => c.Members.OfType<MethodDeclarationSyntax>()).ToArray();

    private static MethodDeclarationSyntax[] PolicyLoaders(MappingGenerator run, string type) =>
        Methods(run, type).Where(m => m.Identifier.ValueText.StartsWith("Load", StringComparison.Ordinal)
            && ReadsWithOptions(m)).ToArray();

    private static void AssertNullableLoader(MethodDeclarationSyntax loader, string entity, string navigation)
    {
        var parameters = loader.ParameterList.Parameters.Select(p => Compact(p)).ToArray();

        string[] expected =
        [
            "global::Neemle.OrmLite.OrmContextdb",
            "global::System.Data.Common.DbConnectionconn",
            "global::Fixture." + entity + "e",
            "global::Neemle.OrmLite.RelationReadOptionsoptions",
            "global::System.Threading.CancellationTokenct=default",
        ];

        Assert.Equal(expected, parameters);
        Assert.Equal("public static async", string.Join(' ', loader.Modifiers.Select(m => m.ValueText)));
        Assert.Equal("global::System.Threading.Tasks.Task", loader.ReturnType.ToString());
        Assert.Equal(
            "{ct.ThrowIfCancellationRequested();if(e." + navigation + "Idisnull)e." + navigation + "=null;elsee."
                + navigation + "=awaitTargetOrm.GetAsync(db,conn,e." + navigation + "Id.Value,options,ct);}",
            Compact(loader.Body!));
    }

    [Fact]
    public void Consecutive_and_interleaved_nullable_loaders_keep_their_order_and_read_with_the_options()
    {
        var run = MappingGenerator.Run(Fixture);

        Assert.Empty(run.Diagnostics);
        Assert.Empty(run.Output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));

        var loaders = PolicyLoaders(run, "MixedOrm");
        string[] names = ["LoadFirstAsync", "LoadSecondAsync", "LoadThirdAsync", "LoadFourthAsync"];
        Assert.Equal(names, loaders.Select(m => m.Identifier.ValueText).ToArray());
        var all = Methods(run, "MixedOrm");
        var start = Array.IndexOf(all, loaders[0]);
        Assert.Equal(loaders, all.Skip(start).Take(loaders.Length));
        AssertNullableLoader(loaders[0], "Mixed", "First");
        AssertNullableLoader(loaders[1], "Mixed", "Second");
        Assert.DoesNotContain("isnull", Compact(loaders[2]));
        AssertNullableLoader(loaders[3], "Mixed", "Fourth");
        AssertNullableLoader(Assert.Single(PolicyLoaders(run, "TrailingOrm")), "Trailing", "Last");
    }
}
