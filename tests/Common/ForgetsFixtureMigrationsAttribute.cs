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
    private readonly string[] _present = [.. OrmMigrationRegistry.Tokens];

    internal static IDisposable Track() => new AddedMigrations();

    public void Dispose()
    {
        foreach (var token in OrmMigrationRegistry.Tokens.Except(_present, StringComparer.Ordinal))
            OrmMigrationRegistry.Register(token, static () => []);
    }
}
