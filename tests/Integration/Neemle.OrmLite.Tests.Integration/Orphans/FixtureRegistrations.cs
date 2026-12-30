using System.Reflection;

namespace Neemle.OrmLite.Tests.Integration.Orphans;

internal static class FixtureRegistrations
{
    internal static void Forget(Assembly fixture)
    {
        var token = new string(fixture.GetName().Name!.Where(char.IsLetterOrDigit).ToArray());
        if (OrmMigrationRegistry.Tokens.Contains(token)) OrmMigrationRegistry.Register(token, static () => []);
    }
}
