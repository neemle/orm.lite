using System.Collections.Concurrent;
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

    // The unlisted models whose run put entities in the process-wide registries, by their hand-written source. Such a
    // model is the process's one model of that source (I2): a later unlisted load of it returns it, so the same
    // entities are never registered twice, and its own initializers do not run again.
    private static readonly ConcurrentDictionary<string, GeneratedModel> Registered = new(StringComparer.Ordinal);

    private readonly Assembly _assembly;

    private readonly string _token;

    private readonly Lazy<bool>? _entities;

    private GeneratedModel(Assembly assembly, string token, string? source)
    {
        _assembly = assembly;
        _token = token;
        if (source is not null) _entities = new Lazy<bool>(() => RegisterEntities(source));
    }

    // An unlisted model is loaded without the generated module initializers, so loading it registers neither its
    // migrations nor its entities in the process-wide registries. RunModuleInitializer registers the entities alone.
    internal static GeneratedModel Of(Compilation output, bool unlisted = false)
    {
        var source = unlisted ? HandWritten(output) : null;
        if (source is not null && Registered.TryGetValue(source, out var registered)) return registered;
        using var stream = new MemoryStream();
        var emitted = (unlisted ? WithoutRegistration(output) : output).Emit(stream);
        Assert.True(emitted.Success, string.Join("\n", emitted.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)));
        stream.Position = 0;
        var assembly = new AssemblyLoadContext(null, isCollectible: true).LoadFromStream(stream);
        return new GeneratedModel(assembly, output.AssemblyName!, source);
    }

    // Not the generated trees: they carry the assembly name, which differs from one run of the generator to the next.
    private static string HandWritten(Compilation output) => string.Join('\0', output.SyntaxTrees
        .Where(tree => !tree.FilePath.EndsWith(".g.cs", StringComparison.Ordinal))
        .Select(tree => tree.ToString()));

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

    private bool RegisterEntities(string source)
    {
        _assembly.GetType(GeneratedNamespace + "OrmMetaInit", throwOnError: true)!
            .GetMethod("Init", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, null);
        if (_assembly.GetTypes().Any(type => type.GetField("Descriptor") is not null)) Registered.TryAdd(source, this);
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
