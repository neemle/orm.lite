using System.Collections.Concurrent;
using System.Reflection;
using Xunit.Sdk;

namespace Neemle.OrmLite.Tests.Unit.SoftDelete.Fixtures;

[AttributeUsage(AttributeTargets.Class)]
public sealed class DropsFixtureMigrationsAttribute : BeforeAfterTestAttribute
{
    private readonly ConcurrentDictionary<MethodInfo, IReadOnlyList<string>> _registered = new();

    public override void Before(MethodInfo methodUnderTest) => _registered[methodUnderTest] = OrmMigrationRegistry.Tokens;

    public override void After(MethodInfo methodUnderTest)
    {
        if (!_registered.TryRemove(methodUnderTest, out var registered)) return;
        var sources = (ConcurrentDictionary<string, Func<IReadOnlyList<MigrationContribution>>>)
            typeof(OrmMigrationRegistry).GetField("Sources", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
        foreach (var token in OrmMigrationRegistry.Tokens.Except(registered, StringComparer.Ordinal))
            sources.TryRemove(token, out _);
    }
}
