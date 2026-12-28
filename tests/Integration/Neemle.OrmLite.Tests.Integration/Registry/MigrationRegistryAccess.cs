using System.Collections.Concurrent;
using System.Reflection;

namespace Neemle.OrmLite.Tests.Integration.Registry;

internal static class MigrationRegistryAccess
{
    private static ConcurrentDictionary<string, Func<IReadOnlyList<MigrationContribution>>> Sources =>
        (ConcurrentDictionary<string, Func<IReadOnlyList<MigrationContribution>>>)
            typeof(OrmMigrationRegistry).GetField("Sources", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;

    internal static IDisposable StartEmpty() => new Restore(Sources.ToArray());

    extension(OrmMigrationRegistry)
    {
        internal static void ResetForTests() => Sources.Clear();
    }

    private sealed class Restore : IDisposable
    {
        private readonly KeyValuePair<string, Func<IReadOnlyList<MigrationContribution>>>[] _kept;

        internal Restore(KeyValuePair<string, Func<IReadOnlyList<MigrationContribution>>>[] kept)
        {
            _kept = kept;
            OrmMigrationRegistry.ResetForTests();
        }

        public void Dispose()
        {
            OrmMigrationRegistry.ResetForTests();
            foreach (var (token, contributions) in _kept) OrmMigrationRegistry.Register(token, contributions);
        }
    }
}
