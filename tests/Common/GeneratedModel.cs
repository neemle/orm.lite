using System.Reflection;
using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Neemle.OrmLite.Postgres;
using Xunit;

namespace Neemle.OrmLite.Tests;

internal sealed class GeneratedModel
{
    private const string GeneratedNamespace = "Neemle.OrmLite.Generated.";

    private readonly Assembly _assembly;

    private readonly string _token;

    private readonly Lazy<bool>? _entities;

    private GeneratedModel(Assembly assembly, string token, bool unlisted)
    {
        _assembly = assembly;
        _token = token;
        if (unlisted) _entities = new Lazy<bool>(RegisterEntities);
    }

    // An unlisted model is loaded without the generated module initializers, so loading it registers neither its
    // migrations nor its entities in the process-wide registries. RunModuleInitializer registers the entities alone.
    internal static GeneratedModel Of(Compilation output, bool unlisted = false)
    {
        using var stream = new MemoryStream();
        var emitted = (unlisted ? WithoutRegistration(output) : output).Emit(stream);
        Assert.True(emitted.Success, string.Join("\n", emitted.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)));
        stream.Position = 0;
        var assembly = new AssemblyLoadContext(null, isCollectible: true).LoadFromStream(stream);
        return new GeneratedModel(assembly, output.AssemblyName!, unlisted);
    }

    private static Compilation WithoutRegistration(Compilation output)
    {
        foreach (var tree in output.SyntaxTrees.ToArray())
        {
            var root = tree.GetRoot();
            var initializers = root.DescendantNodes().OfType<ClassDeclarationSyntax>()
                .Where(IsGeneratedInitializer)
                .SelectMany(c => c.Members.OfType<MethodDeclarationSyntax>().Where(m => m.Identifier.Text == "Init"))
                .SelectMany(m => m.AttributeLists)
                .Where(a => a.ToString().Contains("ModuleInitializer", StringComparison.Ordinal))
                .ToArray();
            if (initializers.Length > 0)
                output = output.ReplaceSyntaxTree(tree, tree.WithRootAndOptions(
                    root.RemoveNodes(initializers, SyntaxRemoveOptions.KeepNoTrivia)!, tree.Options));
        }
        return output;
    }

    private static bool IsGeneratedInitializer(ClassDeclarationSyntax type) =>
        type.Identifier.Text is "OrmMetaInit" or "OrmMigrationsInit"
        && type.Parent is BaseNamespaceDeclarationSyntax space && space.Name + "." == GeneratedNamespace;

    private bool RegisterEntities()
    {
        _assembly.GetType(GeneratedNamespace + "OrmMetaInit", throwOnError: false)
            ?.GetMethod("Init", BindingFlags.NonPublic | BindingFlags.Static)?.Invoke(null, null);
        return true;
    }

    internal string Token => _token;

    internal void RunModuleInitializer()
    {
        System.Runtime.CompilerServices.RuntimeHelpers.RunModuleConstructor(_assembly.ManifestModule.ModuleHandle);
        _ = _entities?.Value;
    }

    internal OrmSchema Schema =>
        (OrmSchema)_assembly.GetType(GeneratedNamespace + _token + "Schema", throwOnError: true)!.GetField("Instance")!.GetValue(null)!;

    internal IReadOnlyList<MigrationContribution> Contributions =>
        (MigrationContribution[])_assembly.GetType(GeneratedNamespace + _token + "Migrations", throwOnError: true)!.GetField("Contributions")!.GetValue(null)!;

    internal EntityDescriptor Descriptor(string type) =>
        (EntityDescriptor)_assembly.GetType(GeneratedNamespace + type + "Orm", throwOnError: true)!.GetField("Descriptor")!.GetValue(null)!;

    internal Type Class(string name) => _assembly.GetType(GeneratedNamespace + name, throwOnError: true)!;

    internal bool Has(string name) => _assembly.GetType(GeneratedNamespace + name) is not null;

    internal SoftDeleteMeta? Soft(string type) => Descriptor(type).ToSoftMeta();

    internal static IReadOnlyList<string> Render(IEnumerable<global::Neemle.OrmLite.Nodes.Node> plan) => DdlCompiler.Render(plan, PostgresProvider.Instance);

    internal static string Text(global::Neemle.OrmLite.Nodes.Node statement) =>
        StatementCompiler.Compile(statement, PostgresProvider.Instance, StatementKind.Write).Text;
}
