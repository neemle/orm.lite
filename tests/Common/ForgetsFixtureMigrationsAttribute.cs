using System.Collections.Concurrent;
using System.Reflection;
using Xunit.Sdk;

namespace Neemle.OrmLite.Tests;

[AttributeUsage(AttributeTargets.Class)]
public sealed class ForgetsFixtureMigrationsAttribute : BeforeAfterTestAttribute
{
    public override void After(MethodInfo methodUnderTest)
    {
        var sources = (ConcurrentDictionary<string, Func<IReadOnlyList<MigrationContribution>>>)
            typeof(OrmMigrationRegistry).GetField("Sources", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
        foreach (var token in sources.Keys.Where(k => k.StartsWith("MigrationFixture", StringComparison.Ordinal)))
            sources.TryRemove(token, out _);
    }
}
