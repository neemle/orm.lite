using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using Neemle.OrmLite.Tests.Unit.Mapping;

namespace Neemle.OrmLite.Tests.Unit.Joins;

// ORMLITE_JOIN_CONSUMER may name an assembly compiled elsewhere (an external proof harness) instead.
internal static class JoinCompiledConsumer
{
    private static readonly Lazy<Assembly> Consumer = new(Load);

    private static Assembly Load()
    {
        var path = Environment.GetEnvironmentVariable("ORMLITE_JOIN_CONSUMER");
        var assembly = path is null
            ? MappingGenerator.Run(JoinConsumerFixture.Source).Load()
            : AssemblyLoadContext.Default.LoadFromAssemblyPath(path);
        RuntimeHelpers.RunModuleConstructor(assembly.ManifestModule.ModuleHandle);
        return assembly;
    }

    internal static IReadOnlyDictionary<string, IJoinColumnBinding> Columns(string entity) =>
        JoinModel.Find(Consumer.Value.GetType(entity)
            ?? Consumer.Value.GetType("Fixture." + entity, throwOnError: true)!).Snapshot();
}
