using System.Collections.Concurrent;
using System.Reflection;

namespace Neemle.OrmLite.Tests.Unit.Orphans;

internal sealed class OrphanMigrationRegistryCleanup(string token) : IDisposable
{
    private readonly bool _present = OrmMigrationRegistry.Tokens.Contains(token);

    public void Dispose()
    {
        if (_present) return;
        var sources = (ConcurrentDictionary<string, Func<IReadOnlyList<MigrationContribution>>>)
            typeof(OrmMigrationRegistry).GetField("Sources", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
        sources.TryRemove(token, out _);
    }
}
