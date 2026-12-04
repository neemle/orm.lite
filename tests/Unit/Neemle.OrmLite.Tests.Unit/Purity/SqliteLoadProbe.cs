using System.Collections.Concurrent;
using System.Reflection;
using Xunit.Sdk;

[assembly: Neemle.OrmLite.Tests.Unit.Purity.SqliteLoadProbe]

namespace Neemle.OrmLite.Tests.Unit.Purity;

/// <summary>
/// The runtime backstop of the Unit tier (ORML-161 AD4 layer c): an assembly-level after-test probe that fails the test
/// during which the SQLite native provider assembly (SQLitePCLRaw.provider.*) is loaded, because that is the SQLite engine
/// starting. It keeps a cheap in-memory SQLite out of the Unit tier even when the engine is reached through a public product
/// overload that names no driver type (the banned-API analyzer cannot see that). The provider loads once per process, so
/// the test that starts it is the one that fails; a later test that only uses the loaded provider is not named, but the run
/// is red all the same and the starter is named. Two tests running at the same moment can see each other's load (the CI step
/// runs one thread, xUnit.MaxParallelThreads=1).
/// </summary>
[AttributeUsage(AttributeTargets.Assembly)]
public sealed class SqliteLoadProbeAttribute : BeforeAfterTestAttribute
{
    internal const string ProviderPrefix = "SQLitePCLRaw.provider.";

    private static readonly ConcurrentDictionary<MethodInfo, HashSet<string>> Before_ = new();

    public override void Before(MethodInfo methodUnderTest) => Before_[methodUnderTest] = Loaded();

    public override void After(MethodInfo methodUnderTest)
    {
        if (!Before_.TryRemove(methodUnderTest, out var before)) return;
        // the probe's own proof test loads the provider on purpose, to see the probe fire (SqliteLoadProbeProofTests)
        if (methodUnderTest.DeclaringType == typeof(SqliteLoadProbeProofTests)) return;
        if (Verdict(before, Loaded()) is { } message) throw new XunitException(message);
    }

    /// <summary>The names of the SQLite native provider assemblies loaded in this process now.</summary>
    internal static HashSet<string> Loaded() => AppDomain.CurrentDomain.GetAssemblies()
        .Select(a => a.GetName().Name ?? "").Where(n => n.StartsWith(ProviderPrefix, StringComparison.Ordinal))
        .ToHashSet(StringComparer.Ordinal);

    /// <summary>The failure message for providers that are loaded now and were not before, or null when none is new.</summary>
    internal static string? Verdict(IReadOnlySet<string> before, IEnumerable<string> now)
    {
        var started = now.Where(n => n.StartsWith(ProviderPrefix, StringComparison.Ordinal) && !before.Contains(n)).ToList();
        return started.Count == 0 ? null
            : "the SQLite native provider " + string.Join(", ", started) + " was loaded during this test, which starts the SQLite engine: "
              + "a Unit test runs on doubles only, so this test belongs to tests/Integration (the engine list is tests/engine-apis.txt).";
    }
}
