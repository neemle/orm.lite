using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace Neemle.OrmLite.Tests.Integration.Joins;

internal static class JoinCompiledConsumer
{
    private static readonly Lazy<Assembly> Consumer = new(Load);

    private static Assembly Load()
    {
        var assembly = SdkFixtureCompiler.CompileFixture(JoinConsumerFixture.Source, "JoinConsumer").GetAwaiter().GetResult();
        RuntimeHelpers.RunModuleConstructor(assembly.ManifestModule.ModuleHandle);
        return assembly;
    }

    internal static IReadOnlyDictionary<string, CompiledBinding> Columns(string entity)
    {
        var find = typeof(JoinModel).GetMethod("Find", BindingFlags.NonPublic | BindingFlags.Static)!;
        var registration = find.Invoke(null, [Consumer.Value.GetType(entity, throwOnError: true)!])!;
        var columns = (IEnumerable)Member(registration, "Snapshot")!;
        return columns.Cast<object>().ToDictionary(
            pair => (string)Property(pair, "Key"),
            pair => new CompiledBinding(
                (Delegate)Property(Property(pair, "Value"), "Reader"), (Type)Property(Property(pair, "Value"), "ValueType")),
            StringComparer.Ordinal);
    }

    private static object? Member(object target, string method) =>
        target.GetType().GetMethod(method, BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(target, null);

    private static object Property(object target, string name) =>
        target.GetType().GetProperty(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(target)!;

    internal sealed record CompiledBinding(Delegate Reader, Type ValueType);
}
