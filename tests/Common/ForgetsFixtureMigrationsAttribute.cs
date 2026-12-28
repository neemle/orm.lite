using System.Collections.Concurrent;
using System.Reflection;
using Xunit.Sdk;

namespace Neemle.OrmLite.Tests;

[AttributeUsage(AttributeTargets.Class)]
public sealed class ForgetsFixtureMigrationsAttribute : BeforeAfterTestAttribute
{
    private IDisposable? _added;

    public override void Before(MethodInfo methodUnderTest) => _added = AddedMigrations.Track();

    public override void After(MethodInfo methodUnderTest) => _added?.Dispose();
}

internal sealed class AddedMigrations : IDisposable
{
    private readonly string[] _present = [.. Sources.Keys];

    private static ConcurrentDictionary<string, Func<IReadOnlyList<MigrationContribution>>> Sources =>
        (ConcurrentDictionary<string, Func<IReadOnlyList<MigrationContribution>>>)
            typeof(OrmMigrationRegistry).GetField("Sources", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;

    internal static IDisposable Track() => new AddedMigrations();

    public void Dispose()
    {
        foreach (var token in Sources.Keys.Except(_present, StringComparer.Ordinal))
            Sources.TryRemove(token, out _);
    }
}
