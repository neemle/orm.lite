using System.Collections.Concurrent;
using System.Reflection;

namespace Neemle.OrmLite.Tests.Unit.Orphans;

public sealed class OrphanMigrationRegistryCleanup : IDisposable
{
    private readonly IReadOnlyList<string> _registered = OrmMigrationRegistry.Tokens;

    public void Dispose()
    {
        var sources = (ConcurrentDictionary<string, Func<IReadOnlyList<MigrationContribution>>>)
            typeof(OrmMigrationRegistry).GetField("Sources", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
        foreach (var token in OrmMigrationRegistry.Tokens.Except(_registered, StringComparer.Ordinal).ToList())
            sources.TryRemove(token, out _);
    }
}
