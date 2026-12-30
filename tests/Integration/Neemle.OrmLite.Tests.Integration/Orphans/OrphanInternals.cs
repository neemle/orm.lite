using System.Reflection;

namespace Neemle.OrmLite.Tests.Integration.Orphans;

internal static class OrphanInternals
{
    private const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance
        | BindingFlags.Static | BindingFlags.DoNotWrapExceptions;

    internal static EntityDescriptor? ReadDescriptor(Type type) =>
        (EntityDescriptor?)typeof(OrmMeta).GetMethod("ReadDescriptor", Any)!.Invoke(null, Any, null, [type], null);

    internal static bool CurrentForRead(Type type) =>
        (bool)typeof(OrphanModel).GetMethod("CurrentForRead", Any)!.Invoke(null, Any, null, [type], null)!;

    internal static Collection Resolve(Type parent, Type child, string navigation)
    {
        var binding = typeof(OrphanModel).GetMethod("Resolve", Any)!
            .Invoke(null, Any, null, [parent, child, navigation], null)!;
        var contract = typeof(OrphanModel).Assembly.GetType("Neemle.OrmLite.IOrphanCollection", throwOnError: true)!;
        return new Collection(new Entity(contract.GetProperty("Child", Any)!.GetValue(binding)!));
    }

    internal sealed record Collection(Entity Child);

    internal sealed record Entity(object Binding)
    {
        internal object Key(object entity) => Call("Key", entity)!;

        internal object?[] Values(object entity) => (object?[])Call("Values", entity)!;

        private object? Call(string method, object entity) => typeof(OrphanModel).Assembly
            .GetType("Neemle.OrmLite.IOrphanEntity", throwOnError: true)!
            .GetMethod(method, Any)!.Invoke(Binding, Any, null, [entity], null);
    }
}
