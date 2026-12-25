using System.Runtime.CompilerServices;

namespace Neemle.OrmLite.Tests.Unit.EntityShapes;

internal static class FixtureRegistryIsolation
{
    [ModuleInitializer]
    internal static void Install() => GeneratedModel.AlwaysUnlisted = true;
}
