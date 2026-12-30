using System.Reflection;
using System.Runtime.CompilerServices;
using Neemle.OrmLite.Tests.Unit.Mapping;

namespace Neemle.OrmLite.Tests.Unit.Joins;

internal static class JoinCompiledConsumer
{
    private static readonly Lazy<Assembly> Consumer = new(Load);

    private static Assembly Load()
    {
        var assembly = MappingGenerator.Run(JoinConsumerFixture.Source).Load();
        RuntimeHelpers.RunModuleConstructor(assembly.ManifestModule.ModuleHandle);
        return assembly;
    }

    internal static IReadOnlyDictionary<string, IJoinColumnBinding> Columns(string entity) =>
        JoinModel.Find(Consumer.Value.GetType("Fixture." + entity, throwOnError: true)!).Snapshot();
}
